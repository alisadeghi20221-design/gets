using System.Diagnostics;
using System.Text;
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
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    ILogger<OutboxPublisherService> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions EnvelopeJsonOptions = new(JsonSerializerDefaults.Web);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        while (!stoppingToken.IsCancellationRequested)
        {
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

        var target = configuration["Integration:WebGISOutboxUrl"];
        foreach (var evt in events)
        {
            if (string.IsNullOrWhiteSpace(target))
            {
                evt.LastError = "مقصد تحویل رویدادهای یکپارچه‌سازی پیکربندی نشده است";
                evt.NextAttemptAtUtc = DateTime.UtcNow.AddMinutes(5);
                continue;
            }
            try
            {
                var envelope = new
                {
                    evt.EventId, evt.Type, evt.SchemaVersion, evt.OccurredAtUtc, evt.CorrelationId,
                    evt.AggregateId, evt.Sequence, payload = JsonDocument.Parse(evt.PayloadJson).RootElement
                };
                var body = JsonSerializer.Serialize(envelope, EnvelopeJsonOptions);
                using var request = new HttpRequestMessage(HttpMethod.Post, target)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json")
                };
                var secret = configuration["Integration:OutboxHmacSecret"];
                if (!string.IsNullOrWhiteSpace(secret))
                {
                    request.Headers.Add("X-Uams-Signature", Common.SecurityHashing.Hmac(body, secret));
                }
                using var response = await httpClientFactory.CreateClient("outbox").SendAsync(request, ct);
                if (!response.IsSuccessStatusCode)
                    throw new HttpRequestException($"HTTP {(int)response.StatusCode}");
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
