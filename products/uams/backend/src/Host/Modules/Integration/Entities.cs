using System.ComponentModel.DataAnnotations.Schema;

namespace Uams.Host.Modules.Integration;

[Table("outbox_events", Schema = "integration")]
public sealed class OutboxEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid EventId { get; set; } = Guid.NewGuid();
    public string Type { get; set; } = "";
    public int SchemaVersion { get; set; } = 1;
    public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;
    public string CorrelationId { get; set; } = "";
    public string AggregateId { get; set; } = "";
    public long Sequence { get; set; }
    public string PayloadJson { get; set; } = "{}";
    public int Attempts { get; set; }
    public DateTime? ProcessedAtUtc { get; set; }
    public DateTime NextAttemptAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? DeadLetteredAtUtc { get; set; }
    public string? LastError { get; set; }
}

[Table("inbox_messages", Schema = "integration")]
public sealed class InboxMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid EventId { get; set; }
    public string Type { get; set; } = "";
    public DateTime ReceivedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ProcessedAtUtc { get; set; }
    public string PayloadJson { get; set; } = "{}";
}

[Table("sms_messages", Schema = "integration")]
public sealed class SmsMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string? SenderNumber { get; set; }
    public string PhoneNumber { get; set; } = "";
    public string Body { get; set; } = "";
    public string Status { get; set; } = "Queued";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public string? ProviderMessageId { get; set; }
}

[Table("outbox_sequences", Schema = "integration")]
public sealed class OutboxSequence
{
    public string AggregateType { get; set; } = "";
    public long LastSequence { get; set; }
}
