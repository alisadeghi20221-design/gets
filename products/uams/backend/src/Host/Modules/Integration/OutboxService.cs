using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Uams.Host.Data;

namespace Uams.Host.Modules.Integration;

public sealed class OutboxService(UamsDbContext db)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<OutboxEvent> EnqueueAsync(string type, string aggregateId, object payload, string? correlationId = null, CancellationToken ct = default)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Outbox writes require an active database transaction.");
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({("integration:outbox:" + type)}))", ct);
        var sequenceRow = await db.OutboxSequences.FirstOrDefaultAsync(x => x.AggregateType == type, ct);
        if (sequenceRow is null)
        {
            sequenceRow = new OutboxSequence { AggregateType = type };
            db.OutboxSequences.Add(sequenceRow);
        }
        sequenceRow.LastSequence++;
        var now = DateTime.UtcNow;
        var evt = new OutboxEvent
        {
            EventId = Guid.NewGuid(),
            Type = type,
            SchemaVersion = 1,
            OccurredAtUtc = now,
            CorrelationId = correlationId ?? Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N"),
            AggregateId = aggregateId,
            Sequence = sequenceRow.LastSequence,
            PayloadJson = JsonSerializer.Serialize(payload, JsonOptions),
            NextAttemptAtUtc = now
        };
        db.OutboxEvents.Add(evt);
        await db.SaveChangesAsync(ct);
        return evt;
    }
}

public sealed class OutboxPublisherService(
    IServiceScopeFactory scopeFactory,
    NatsBus bus,
    ILogger<OutboxPublisherService> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions EnvelopeJsonOptions = new(JsonSerializerDefaults.Web);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        while (!stoppingToken.IsCancellationRequested)
        {
            if (!bus.Enabled)
            {
                try { await timer.WaitForNextTickAsync(stoppingToken); }
                catch (OperationCanceledException) { break; }
                continue;
            }
            try
            {
                await PublishDueAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Outbox publisher iteration failed");
            }
            try { await timer.WaitForNextTickAsync(stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task PublishDueAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<UamsDbContext>();
        var now = DateTime.UtcNow;
        var events = await db.OutboxEvents
            .Where(x => x.ProcessedAtUtc == null && x.DeadLetteredAtUtc == null && x.NextAttemptAtUtc <= now)
            .OrderBy(x => x.Sequence).Take(20).ToListAsync(ct);
        if (events.Count == 0) return;

        foreach (var evt in events)
        {
            try
            {
                var envelope = new
                {
                    evt.EventId, evt.Type, evt.SchemaVersion, evt.OccurredAtUtc, evt.CorrelationId,
                    evt.AggregateId, evt.Sequence, payload = JsonDocument.Parse(evt.PayloadJson).RootElement
                };
                var body = JsonSerializer.Serialize(envelope, EnvelopeJsonOptions);
                await bus.PublishAsync(bus.SubjectForEvent(evt.Type), body, ct);
                evt.ProcessedAtUtc = DateTime.UtcNow;
                evt.LastError = null;
            }
            catch (Exception ex)
            {
                evt.Attempts++;
                evt.LastError = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
                if (evt.Attempts >= 8)
                {
                    evt.DeadLetteredAtUtc = DateTime.UtcNow;
                }
                else
                {
                    var delaySeconds = Math.Min(3600, 5 * Math.Pow(2, evt.Attempts));
                    evt.NextAttemptAtUtc = DateTime.UtcNow.AddSeconds(delaySeconds);
                }
            }
            await db.SaveChangesAsync(ct);
        }
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>Serves the user-groups RPC over the message bus. Request: { userId } or { username }; reply is delivered on NATS reply subject.</summary>
public sealed class UserGroupsRpcService(
    IServiceScopeFactory scopeFactory,
    NatsBus bus,
    IConfiguration configuration,
    ILogger<UserGroupsRpcService> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions EnvelopeJsonOptions = new(JsonSerializerDefaults.Web);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!bus.Enabled) return;
        var subject = (configuration["MessageBus:UserGroupsRpcSubject"] ?? "").Trim();
        if (subject.Length == 0) subject = bus.Prefix + ".rpc.user-groups";
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await bus.SubscribeAsync(subject, HandleAsync, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "User-groups RPC subscriber disconnected; retrying");
            }
            try { await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task HandleAsync(NatsMessage message, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(message.ReplyTo)) return;
        RpcResult result;
        try
        {
            using var doc = JsonDocument.Parse(message.Data);
            var root = doc.RootElement;
            Guid? userId = root.TryGetProperty("userId", out var uid) && Guid.TryParse(uid.GetString(), out var parsed) ? parsed : null;
            var username = root.TryGetProperty("username", out var un) ? un.GetString() : null;
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<UamsDbContext>();
            var user = userId is not null
                ? await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId, ct)
                : !string.IsNullOrWhiteSpace(username)
                    ? await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.NormalizedUserName == username!.Trim().ToUpperInvariant(), ct)
                    : null;
            if (user is null)
            {
                result = new RpcResult(false, userId, username, null, "user_not_found");
            }
            else
            {
                var groups = await (from ug in db.UserGroups.AsNoTracking()
                                    join g in db.Groups.AsNoTracking() on ug.GroupId equals g.Id
                                    where ug.UserId == user.Id
                                    orderby g.NameFa
                                    select new RpcGroup(g.Id, g.NameFa, g.NameEn, g.SubsystemId)).ToListAsync(ct);
                result = new RpcResult(true, user.Id, user.UserName, groups, null);
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            result = new RpcResult(false, null, null, null, "invalid_request");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "User-groups RPC failed");
            result = new RpcResult(false, null, null, null, "internal_error");
        }
        await bus.PublishAsync(message.ReplyTo, JsonSerializer.Serialize(result, EnvelopeJsonOptions), ct);
    }

}

public sealed record RpcGroup(Guid Id, string NameFa, string NameEn, Guid SubsystemId);
public sealed record RpcResult(bool Success, Guid? UserId, string? Username, List<RpcGroup>? Groups, string? Error);
