using System.ComponentModel.DataAnnotations.Schema;
using Uams.Host.Modules.Applications;
using Uams.Host.Modules.Identity;

namespace Uams.Host.Modules.Security;

[Table("login_failures", Schema = "security")]
public sealed class LoginFailure
{
    public Guid UserId { get; set; }
    public Guid SubsystemId { get; set; }
    public int FailedCount { get; set; }
    public bool IsLocked { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("origin_failures", Schema = "security")]
public sealed class OriginFailure
{
    public string Origin { get; set; } = "";
    public int FailedCount { get; set; }
    public DateTime? BlockedUntilUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("captcha_challenges", Schema = "security")]
public sealed class CaptchaChallenge
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SubsystemId { get; set; }
    public Subsystem? Subsystem { get; set; }
    public string CodeHash { get; set; } = "";
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? UsedAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("otp_challenges", Schema = "security")]
public sealed class OtpChallenge
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public Guid SubsystemId { get; set; }
    public string CodeHash { get; set; } = "";
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? ConsumedAtUtc { get; set; }
    public DateTime? InvalidatedAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("allowed_ip_ranges", Schema = "security")]
public sealed class AllowedIpRange
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string StartIp { get; set; } = "";
    public string EndIp { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
