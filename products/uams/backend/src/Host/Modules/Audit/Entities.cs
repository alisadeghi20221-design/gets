using System.ComponentModel.DataAnnotations.Schema;

namespace Uams.Host.Modules.Audit;

[Table("login_log", Schema = "audit")]
public sealed class LoginLog
{
    public long Id { get; set; }
    public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;
    public Guid? UserId { get; set; }
    public string Username { get; set; } = "";
    public Guid? SubsystemId { get; set; }
    public string SubsystemTitle { get; set; } = "";
    public Guid? SessionId { get; set; }
    public string EntryType { get; set; } = "Login";
    public string Result { get; set; } = "Failed";
    public string? FailureReason { get; set; }
    public string? ExitType { get; set; }
    public string? ExitReason { get; set; }
    public string? ComputerName { get; set; }
    public string? ComputerUser { get; set; }
    public string? IpAddress { get; set; }
    public string? OsType { get; set; }
    public string? OsVersion { get; set; }
    public string? UserAgent { get; set; }
    public string PrevHash { get; set; } = "";
    public string Hash { get; set; } = "";
}

[Table("activity_log", Schema = "audit")]
public sealed class ActivityLog
{
    public long Id { get; set; }
    public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;
    public Guid? UserId { get; set; }
    public string Username { get; set; } = "";
    public Guid? SubsystemId { get; set; }
    public string SubsystemTitle { get; set; } = "";
    public string ActionType { get; set; } = "";
    public string Form { get; set; } = "";
    public string? SelectedOption { get; set; }
    public string Description { get; set; } = "";
    public string? ComputerName { get; set; }
    public string? ComputerUser { get; set; }
    public string? IpAddress { get; set; }
    public string? OsType { get; set; }
    public string? OsVersion { get; set; }
    public string? TraceId { get; set; }
    public string PrevHash { get; set; } = "";
    public string Hash { get; set; } = "";
}

[Table("change_log", Schema = "audit")]
public sealed class ChangeLog
{
    public long Id { get; set; }
    public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;
    public string ChangeType { get; set; } = "";
    public Guid? ActorUserId { get; set; }
    public string ActorUsername { get; set; } = "";
    public string SubjectType { get; set; } = "";
    public string? SubjectId { get; set; }
    public string SubjectTitle { get; set; } = "";
    public string Description { get; set; } = "";
    public string? DetailsJson { get; set; }
    public string? TraceId { get; set; }
    public string PrevHash { get; set; } = "";
    public string Hash { get; set; } = "";
}

[Table("system_errors", Schema = "audit")]
public sealed class SystemError
{
    public long Id { get; set; }
    public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;
    public string TraceId { get; set; } = "";
    public string? ComputerName { get; set; }
    public string? ComputerUser { get; set; }
    public Guid? UserId { get; set; }
    public string? Username { get; set; }
    public Guid? SubsystemId { get; set; }
    public string? SubsystemTitle { get; set; }
    public string Section { get; set; } = "";
    public string ErrorDescription { get; set; } = "";
}

[Table("activity_alerts", Schema = "audit")]
public sealed class ActivityAlert
{
    public long ThresholdCount { get; set; }
    public DateTime SentAtUtc { get; set; } = DateTime.UtcNow;
}
