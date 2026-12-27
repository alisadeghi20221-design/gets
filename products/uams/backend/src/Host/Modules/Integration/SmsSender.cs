using Uams.Host.Data;

namespace Uams.Host.Modules.Integration;

public interface ISmsSender
{
    Task SendAsync(string phoneNumber, string body, CancellationToken ct = default);
}

/// <summary>
/// Stores outbound messages in the durable SMS outbox. A real SMS provider adapter is an external deployment dependency.
/// </summary>
public sealed class OutboxSmsSender(UamsDbContext db, ILogger<OutboxSmsSender> logger) : ISmsSender
{
    public async Task SendAsync(string phoneNumber, string body, CancellationToken ct = default)
    {
        db.SmsMessages.Add(new SmsMessage { PhoneNumber = phoneNumber, Body = body, Status = "Queued" });
        await db.SaveChangesAsync(ct);
        logger.LogInformation("SMS queued to {Phone} ({Length} chars)", phoneNumber, body.Length);
    }
}
