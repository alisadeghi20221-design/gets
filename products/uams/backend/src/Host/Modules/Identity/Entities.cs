using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.AspNetCore.Identity;
using Uams.Host.Modules.Applications;

namespace Uams.Host.Modules.Identity;

public enum AccountType
{
    Internal,
    Organizational
}

[Table("users", Schema = "identity")]
public sealed class User : IdentityUser<Guid>
{
    public string DisplayName { get; set; } = "";
    public AccountType AccountType { get; set; } = AccountType.Internal;
    public Guid SubsystemId { get; set; }
    public Subsystem? Subsystem { get; set; }
    public bool IsEditor { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime? ExpiresAtUtc { get; set; }
    public bool IsSuperAdmin { get; set; }
    public bool IsSystemAccount { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public Guid? UpdatedByUserId { get; set; }
}
