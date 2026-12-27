using System.ComponentModel.DataAnnotations.Schema;
using Uams.Host.Modules.Applications;
using Uams.Host.Modules.Identity;

namespace Uams.Host.Modules.Sessions;

[Table("sessions", Schema = "sessions")]
public sealed class Session
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public Guid SubsystemId { get; set; }
    public Subsystem? Subsystem { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime LastActivityAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime LastHeartbeatAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? TerminatedAtUtc { get; set; }
    public string? TerminationReason { get; set; }
    public string? ClientIp { get; set; }
    public string? UserAgent { get; set; }
    public string ComputerName { get; set; } = "نامشخص";
    public string ComputerUser { get; set; } = "نامشخص";
    public string OsType { get; set; } = "نامشخص";
    public string OsVersion { get; set; } = "نامشخص";
    public bool ReplacedPrevious { get; set; }
}
