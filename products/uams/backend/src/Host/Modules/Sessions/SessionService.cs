using System.Diagnostics;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Uams.Host.Common;
using Uams.Host.Data;
using Uams.Host.Modules.Applications;
using Uams.Host.Modules.Audit;
using Uams.Host.Modules.Configuration;
using Uams.Host.Modules.Identity;
using Uams.Host.Modules.Integration;

namespace Uams.Host.Modules.Sessions;

public sealed record SessionValidation(bool Valid, Session? Session, string? InvalidReason);
public sealed record RevokedNotice(Guid SessionId, Guid EventId, string Reason, DateTime OccurredAtUtc);

public sealed class SessionService(
    UamsDbContext db,
    SettingsService settings,
    AuditLedgerService audit,
    OutboxService outbox,
    IHubContext<SessionHub> hub,
    ILogger<SessionService> logger)
{
    public static string GroupName(Guid sid) => $"session:{sid}";

    public async Task<(Session Session, List<RevokedNotice> Revoked)> CreateAsync(User user, Subsystem subsystem, ClientInfo client, CancellationToken ct = default)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Session creation requires an active transaction.");
        var currentSettings = await settings.GetAsync(ct);
        var now = DateTime.UtcNow;
        var existing = await db.Sessions.Where(s => s.UserId == user.Id && s.SubsystemId == subsystem.Id && s.TerminatedAtUtc == null).ToListAsync(ct);
        var notices = new List<RevokedNotice>();
        foreach (var old in existing)
        {
            var reason = SessionReasons.ConcurrentLogin;
            old.TerminatedAtUtc = now;
            old.TerminationReason = reason;
            var evt = await outbox.EnqueueAsync("SessionRevoked", old.Id.ToString(), new
            {
                sessionId = old.Id, userId = old.UserId, subsystemId = old.SubsystemId, reason, occurredAtUtc = now
            }, ct: ct);
            notices.Add(new RevokedNotice(old.Id, evt.EventId, reason, now));
            await audit.AppendLoginAsync(new LoginLog
            {
                UserId = old.UserId, Username = user.UserName ?? "", SubsystemId = old.SubsystemId, SubsystemTitle = subsystem.Title,
                SessionId = old.Id, EntryType = "Logout", Result = "Success", ExitType = SessionReasons.ExitType(reason), ExitReason = reason,
                ComputerName = old.ComputerName, ComputerUser = old.ComputerUser, IpAddress = old.ClientIp, OsType = old.OsType, OsVersion = old.OsVersion,
                UserAgent = old.UserAgent
            }, ct);
        }

        var session = new Session
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            SubsystemId = subsystem.Id,
            CreatedAtUtc = now,
            LastActivityAtUtc = now,
            LastHeartbeatAtUtc = now,
            ExpiresAtUtc = now.AddHours(currentSettings.SessionValidityHours),
            ClientIp = client.IpAddress,
            UserAgent = client.UserAgent,
            ComputerName = client.ComputerName,
            ComputerUser = client.ComputerUser,
            OsType = client.OsType,
            OsVersion = client.OsVersion,
            ReplacedPrevious = existing.Count > 0
        };
        db.Sessions.Add(session);
        await audit.AppendLoginAsync(new LoginLog
        {
            UserId = user.Id, Username = user.UserName ?? "", SubsystemId = subsystem.Id, SubsystemTitle = subsystem.Title,
            SessionId = session.Id, EntryType = "Login", Result = existing.Count > 0 ? "Relogin" : "Success",
            ComputerName = client.ComputerName, ComputerUser = client.ComputerUser, IpAddress = client.IpAddress,
            OsType = client.OsType, OsVersion = client.OsVersion, UserAgent = client.UserAgent
        }, ct);
        return (session, notices);
    }

    public async Task<RevokedNotice?> TerminateAsync(Session session, string reason, CancellationToken ct = default)
    {
        if (session.TerminatedAtUtc is not null) return null;
        var now = DateTime.UtcNow;
        session.TerminatedAtUtc = now;
        session.TerminationReason = reason;
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == session.UserId, ct);
        var subsystem = await db.Subsystems.AsNoTracking().FirstOrDefaultAsync(x => x.Id == session.SubsystemId, ct);
        var evt = await outbox.EnqueueAsync("SessionRevoked", session.Id.ToString(), new
        {
            sessionId = session.Id, userId = session.UserId, subsystemId = session.SubsystemId, reason, occurredAtUtc = now
        }, ct: ct);
        await audit.AppendLoginAsync(new LoginLog
        {
            UserId = session.UserId, Username = user?.UserName ?? "", SubsystemId = session.SubsystemId, SubsystemTitle = subsystem?.Title ?? "",
            SessionId = session.Id, EntryType = "Logout", Result = "Success", ExitType = SessionReasons.ExitType(reason), ExitReason = reason,
            ComputerName = session.ComputerName, ComputerUser = session.ComputerUser, IpAddress = session.ClientIp, OsType = session.OsType, OsVersion = session.OsVersion,
            UserAgent = session.UserAgent
        }, ct);
        return new RevokedNotice(session.Id, evt.EventId, reason, now);
    }

    public async Task<List<RevokedNotice>> TerminateAllForUserAsync(Guid userId, string reason, CancellationToken ct = default)
    {
        var sessions = await db.Sessions.Where(s => s.UserId == userId && s.TerminatedAtUtc == null).ToListAsync(ct);
        var notices = new List<RevokedNotice>();
        foreach (var session in sessions)
        {
            var notice = await TerminateAsync(session, reason, ct);
            if (notice is not null) notices.Add(notice);
        }
        return notices;
    }

    public async Task<SessionValidation> ValidateAsync(Guid sid, bool touchActivity = false, CancellationToken ct = default)
    {
        var session = await db.Sessions.AsNoTracking().Include(x => x.User).FirstOrDefaultAsync(x => x.Id == sid, ct);
        if (session?.User is null || session.TerminatedAtUtc is not null)
            return new SessionValidation(false, null, session?.TerminationReason ?? "NotFound");
        var currentSettings = await settings.GetAsync(ct);
        var now = DateTime.UtcNow;
        var user = session.User;
        string? invalidReason = null;
        if (!user.IsActive && !user.IsSuperAdmin) invalidReason = SessionReasons.SecurityRevoked;
        else if (user.ExpiresAtUtc is not null && user.ExpiresAtUtc <= now && !user.IsSuperAdmin) invalidReason = SessionReasons.Expired;
        else if (session.ExpiresAtUtc <= now) invalidReason = SessionReasons.Expired;
        else if (session.LastActivityAtUtc.AddMinutes(currentSettings.IdleTimeoutMinutes) <= now) invalidReason = SessionReasons.Inactivity;

        if (invalidReason is null)
        {
            if (touchActivity)
            {
                var tracked = await db.Sessions.FirstOrDefaultAsync(x => x.Id == sid && x.TerminatedAtUtc == null, ct);
                if (tracked is null) return new SessionValidation(false, null, "Terminated");
                tracked.LastActivityAtUtc = now;
                tracked.LastHeartbeatAtUtc = now;
                await db.SaveChangesAsync(ct);
                session.LastActivityAtUtc = now;
                session.LastHeartbeatAtUtc = now;
            }
            return new SessionValidation(true, session, null);
        }

        await ExpireIfActiveAsync(sid, invalidReason, ct);
        return new SessionValidation(false, null, invalidReason);
    }

    public async Task<bool> TouchPresenceAsync(Guid sid, CancellationToken ct = default)
    {
        var validation = await ValidateAsync(sid, touchActivity: false, ct);
        if (!validation.Valid) return false;
        var tracked = await db.Sessions.FirstOrDefaultAsync(x => x.Id == sid && x.TerminatedAtUtc == null, ct);
        if (tracked is null) return false;
        tracked.LastHeartbeatAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> TouchActivityAsync(Guid sid, CancellationToken ct = default)
    {
        var validation = await ValidateAsync(sid, touchActivity: true, ct);
        return validation.Valid;
    }

    public async Task ExpireIfActiveAsync(Guid sid, string reason, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var session = await db.Sessions.FirstOrDefaultAsync(x => x.Id == sid && x.TerminatedAtUtc == null, ct);
        if (session is null) { await tx.RollbackAsync(ct); return; }
        var notice = await TerminateAsync(session, reason, ct);
        await tx.CommitAsync(ct);
        try { await audit.FlushCheckpointsAsync(ct); } catch (Exception ex) { logger.LogWarning(ex, "Checkpoint flush failed"); }
        if (notice is not null) await NotifyAsync([notice]);
    }

    public async Task NotifyAsync(IEnumerable<RevokedNotice> notices)
    {
        foreach (var notice in notices)
        {
            try
            {
                await hub.Clients.Group(GroupName(notice.SessionId)).SendAsync("SessionRevoked", new
                {
                    eventId = notice.EventId,
                    reason = notice.Reason,
                    reasonText = SessionReasons.Persian(notice.Reason),
                    occurredAtUtc = notice.OccurredAtUtc
                });
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not push revocation for session {SessionId}; online validation remains authoritative", notice.SessionId);
            }
        }
    }

    public async Task<List<Session>> GetActiveSessionsAsync(CancellationToken ct = default)
    {
        var currentSettings = await settings.GetAsync(ct);
        var now = DateTime.UtcNow;
        var idleCutoff = now.AddMinutes(-currentSettings.IdleTimeoutMinutes);
        return await db.Sessions.AsNoTracking().Include(x => x.User).Include(x => x.Subsystem)
            .Where(x => x.TerminatedAtUtc == null && x.ExpiresAtUtc > now && x.LastActivityAtUtc > idleCutoff)
            .OrderByDescending(x => x.LastActivityAtUtc)
            .ToListAsync(ct);
    }
}
