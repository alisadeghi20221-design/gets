using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Uams.Host.Common;
using Uams.Host.Data;
using Uams.Host.Modules.Configuration;
using Uams.Host.Modules.Integration;

namespace Uams.Host.Modules.Audit;

public sealed record IntegrityResult(string Ledger, bool Valid, long? FirstInvalidId, string Message, long CheckedCount, long? CheckpointLastId, DateTime CheckedAtUtc);

public sealed class AuditLedgerService(UamsDbContext db, AuditCheckpointStore checkpoints, SettingsService settings)
{
    public const string Genesis = "GENESIS";
    private const string LoginLedger = "login";
    private const string ActivityLedger = "activity";
    private const string ChangeLedger = "change";

    private async Task LockAsync(string ledger, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Audit ledger appends require an active database transaction.");
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({("audit:" + ledger)}))", ct);
    }

    private static string ComputeHash(string prevHash, string payloadJson) =>
        SecurityHashing.Sha256Hex(prevHash + "\n" + payloadJson);

    private static DateTime LedgerNow()
    {
        var now = DateTime.UtcNow;
        return new DateTime(now.Ticks - (now.Ticks % 10), DateTimeKind.Utc);
    }

    private static string LoginPayload(LoginLog e) => JsonSerializer.Serialize(new
    {
        e.OccurredAtUtc, e.UserId, e.Username, e.SubsystemId, e.SubsystemTitle, e.SessionId, e.EntryType, e.Result,
        e.FailureReason, e.ExitType, e.ExitReason, e.ComputerName, e.ComputerUser, e.IpAddress, e.OsType, e.OsVersion, e.UserAgent
    });

    private static string ActivityPayload(ActivityLog e) => JsonSerializer.Serialize(new
    {
        e.OccurredAtUtc, e.UserId, e.Username, e.SubsystemId, e.SubsystemTitle, e.ActionType, e.Form, e.SelectedOption,
        e.Description, e.ComputerName, e.ComputerUser, e.IpAddress, e.OsType, e.OsVersion, e.TraceId
    });

    private static string ChangePayload(ChangeLog e) => JsonSerializer.Serialize(new
    {
        e.OccurredAtUtc, e.ChangeType, e.ActorUserId, e.ActorUsername, e.SubjectType, e.SubjectId, e.SubjectTitle,
        e.Description, e.DetailsJson, e.TraceId
    });

    public async Task<LoginLog> AppendLoginAsync(LoginLog entry, CancellationToken ct = default)
    {
        await LockAsync(LoginLedger, ct);
        entry.OccurredAtUtc = LedgerNow();
        entry.PrevHash = await db.LoginLogs.OrderByDescending(x => x.Id).Select(x => x.Hash).FirstOrDefaultAsync(ct) ?? Genesis;
        entry.Hash = ComputeHash(entry.PrevHash, LoginPayload(entry));
        db.LoginLogs.Add(entry);
        await db.SaveChangesAsync(ct);
        return entry;
    }

    public async Task<ActivityLog> AppendActivityAsync(ActivityLog entry, CancellationToken ct = default)
    {
        await LockAsync(ActivityLedger, ct);
        entry.OccurredAtUtc = LedgerNow();
        entry.PrevHash = await db.ActivityLogs.OrderByDescending(x => x.Id).Select(x => x.Hash).FirstOrDefaultAsync(ct) ?? Genesis;
        entry.Hash = ComputeHash(entry.PrevHash, ActivityPayload(entry));
        db.ActivityLogs.Add(entry);
        await db.SaveChangesAsync(ct);

        var count = await db.ActivityLogs.LongCountAsync(ct);
        if (count > 5000 && (count - 5000) % 100 == 0)
        {
            var threshold = count;
            if (!await db.ActivityAlerts.AnyAsync(x => x.ThresholdCount == threshold, ct))
            {
                var currentSettings = await settings.GetAsync(ct);
                if (MobileNumber.TryNormalize(currentSettings.AdminMobile, out var phone))
                {
                    var body = currentSettings.AlertSmsTemplate.Replace("{count}", count.ToString(), StringComparison.Ordinal);
                    db.SmsMessages.Add(new SmsMessage { SenderNumber = currentSettings.SmsSenderNumber, PhoneNumber = phone, Body = body });
                }
                db.ActivityAlerts.Add(new ActivityAlert { ThresholdCount = threshold });
                await db.SaveChangesAsync(ct);
            }
        }
        return entry;
    }

    public async Task<ChangeLog> AppendChangeAsync(ChangeLog entry, CancellationToken ct = default)
    {
        await LockAsync(ChangeLedger, ct);
        entry.OccurredAtUtc = LedgerNow();
        entry.PrevHash = await db.ChangeLogs.OrderByDescending(x => x.Id).Select(x => x.Hash).FirstOrDefaultAsync(ct) ?? Genesis;
        entry.Hash = ComputeHash(entry.PrevHash, ChangePayload(entry));
        db.ChangeLogs.Add(entry);
        await db.SaveChangesAsync(ct);
        return entry;
    }

    /// <summary>Must be invoked only after the enclosing database transaction has committed.</summary>
    public async Task FlushCheckpointsAsync(CancellationToken ct = default)
    {
        if (db.Database.CurrentTransaction is not null)
            throw new InvalidOperationException("Checkpoints can only be written after commit.");
        var login = await db.LoginLogs.AsNoTracking().OrderByDescending(x => x.Id).Select(x => new { x.Id, x.Hash, x.OccurredAtUtc }).FirstOrDefaultAsync(ct);
        WriteIfAhead(LoginLedger, login?.Id ?? 0, login?.Hash, login?.OccurredAtUtc ?? default);
        var activity = await db.ActivityLogs.AsNoTracking().OrderByDescending(x => x.Id).Select(x => new { x.Id, x.Hash, x.OccurredAtUtc }).FirstOrDefaultAsync(ct);
        WriteIfAhead(ActivityLedger, activity?.Id ?? 0, activity?.Hash, activity?.OccurredAtUtc ?? default);
        var change = await db.ChangeLogs.AsNoTracking().OrderByDescending(x => x.Id).Select(x => new { x.Id, x.Hash, x.OccurredAtUtc }).FirstOrDefaultAsync(ct);
        WriteIfAhead(ChangeLedger, change?.Id ?? 0, change?.Hash, change?.OccurredAtUtc ?? default);
    }

    private void WriteIfAhead(string ledger, long id, string? hash, DateTime occurredAt)
    {
        if (id <= 0 || hash is null) return;
        var existing = checkpoints.Read(ledger);
        if (existing.Checkpoint is null || existing.Checkpoint.LastId < id || existing.Checkpoint.LastHash != hash)
            checkpoints.Write(ledger, id, hash, occurredAt);
    }

    public async Task<IntegrityResult> VerifyAsync(string ledger, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        AuditCheckpoint? checkpoint;
        bool checkpointOk;
        long? firstInvalid = null;
        string? failure = null;
        long checkedCount = 0;
        string? lastHash = null;
        long? lastId = null;

        if (ledger == LoginLedger)
        {
            var rows = await db.LoginLogs.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct);
            var previous = Genesis;
            foreach (var row in rows)
            {
                checkedCount++;
                if (row.PrevHash != previous || ComputeHash(previous, LoginPayload(row)) != row.Hash)
                {
                    firstInvalid = row.Id; failure = "مغایرت در زنجیره صحت سوابق ورود و خروج"; break;
                }
                previous = row.Hash; lastHash = row.Hash; lastId = row.Id;
            }
        }
        else if (ledger == ActivityLedger)
        {
            var rows = await db.ActivityLogs.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct);
            var previous = Genesis;
            foreach (var row in rows)
            {
                checkedCount++;
                if (row.PrevHash != previous || ComputeHash(previous, ActivityPayload(row)) != row.Hash)
                {
                    firstInvalid = row.Id; failure = "مغایرت در زنجیره صحت سوابق فعالیت کاربران"; break;
                }
                previous = row.Hash; lastHash = row.Hash; lastId = row.Id;
            }
        }
        else if (ledger == ChangeLedger)
        {
            var rows = await db.ChangeLogs.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct);
            var previous = Genesis;
            foreach (var row in rows)
            {
                checkedCount++;
                if (row.PrevHash != previous || ComputeHash(previous, ChangePayload(row)) != row.Hash)
                {
                    firstInvalid = row.Id; failure = "مغایرت در زنجیره صحت سوابق تغییرات"; break;
                }
                previous = row.Hash; lastHash = row.Hash; lastId = row.Id;
            }
        }
        else
        {
            throw DomainException.BadRequest("نوع گزارش برای بررسی صحت معتبر نیست");
        }

        var stored = checkpoints.Read(ledger);
        checkpoint = stored.Checkpoint;
        checkpointOk = stored.IntegrityOk;
        if (firstInvalid is null)
        {
            if (checkedCount == 0 && checkpoint is null)
            {
                // An empty ledger has no checkpoint yet and is trivially intact.
            }
            else if (!checkpointOk)
            {
                failure = "نقطه بازرسی محافظت‌شده سوابق در دسترس یا معتبر نیست";
                firstInvalid = lastId;
            }
            else if (checkpoint is not null)
            {
                // Re-walk is unnecessary for normal operation; fetch checkpoint row hash via a fresh query.
                var rowHash = ledger switch
                {
                    LoginLedger => await db.LoginLogs.Where(x => x.Id == checkpoint.LastId).Select(x => x.Hash).FirstOrDefaultAsync(ct),
                    ActivityLedger => await db.ActivityLogs.Where(x => x.Id == checkpoint.LastId).Select(x => x.Hash).FirstOrDefaultAsync(ct),
                    _ => await db.ChangeLogs.Where(x => x.Id == checkpoint.LastId).Select(x => x.Hash).FirstOrDefaultAsync(ct)
                };
                if (rowHash is null || rowHash != checkpoint.LastHash)
                {
                    failure = "سوابق با نقطه بازرسی محافظت‌شده مغایرت دارد";
                    firstInvalid = checkpoint.LastId;
                }
            }
        }

        var valid = failure is null;
        return new IntegrityResult(ledger, valid, firstInvalid, failure ?? "مغایرتی در سوابق یافت نشد", checkedCount, checkpoint?.LastId, now);
    }
}
