using System.ComponentModel.DataAnnotations.Schema;
using Uams.Host.Modules.Applications;
using Uams.Host.Modules.Identity;

namespace Uams.Host.Modules.Authorization;

public enum PermissionEffect
{
    Grant,
    Deny
}

[Table("groups", Schema = "authorization")]
public sealed class Group
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SubsystemId { get; set; }
    public Subsystem? Subsystem { get; set; }
    public string NameFa { get; set; } = "";
    public string NameEn { get; set; } = "";
    public string NormalizedNameFa { get; set; } = "";
    public string NormalizedNameEn { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("roles", Schema = "authorization")]
public sealed class Role
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SubsystemId { get; set; }
    public Subsystem? Subsystem { get; set; }
    public string NameFa { get; set; } = "";
    public string NameEn { get; set; } = "";
    public string NormalizedNameFa { get; set; } = "";
    public string NormalizedNameEn { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("user_groups", Schema = "authorization")]
public sealed class UserGroup
{
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public Guid GroupId { get; set; }
    public Group? Group { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public Guid? CreatedByUserId { get; set; }
}

[Table("user_roles", Schema = "authorization")]
public sealed class UserRole
{
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public Guid RoleId { get; set; }
    public Role? Role { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public Guid? CreatedByUserId { get; set; }
}

[Table("group_roles", Schema = "authorization")]
public sealed class GroupRole
{
    public Guid GroupId { get; set; }
    public Group? Group { get; set; }
    public Guid RoleId { get; set; }
    public Role? Role { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public Guid? CreatedByUserId { get; set; }
}

[Table("user_permissions", Schema = "authorization")]
public sealed class UserPermission
{
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public Guid ActivityId { get; set; }
    public Activity? Activity { get; set; }
    public PermissionEffect Effect { get; set; }
    public bool IncludeDescendants { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
}

[Table("group_permissions", Schema = "authorization")]
public sealed class GroupPermission
{
    public Guid GroupId { get; set; }
    public Group? Group { get; set; }
    public Guid ActivityId { get; set; }
    public Activity? Activity { get; set; }
    public PermissionEffect Effect { get; set; }
    public bool IncludeDescendants { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
}

[Table("role_permissions", Schema = "authorization")]
public sealed class RolePermission
{
    public Guid RoleId { get; set; }
    public Role? Role { get; set; }
    public Guid ActivityId { get; set; }
    public Activity? Activity { get; set; }
    public DateTime GrantedAtUtc { get; set; } = DateTime.UtcNow;
    public Guid? GrantedByUserId { get; set; }
}

[Table("effective_access", Schema = "authorization")]
public sealed class EffectiveAccess
{
    public Guid UserId { get; set; }
    public Guid SubsystemId { get; set; }
    public long AccessVersion { get; set; }
    public DateTime ComputedAtUtc { get; set; } = DateTime.UtcNow;
    public string ComputedMode { get; set; } = "Auto";
}

[Table("effective_permissions", Schema = "authorization")]
public sealed class EffectivePermission
{
    public Guid UserId { get; set; }
    public Guid SubsystemId { get; set; }
    public Guid ActivityId { get; set; }
    public long Version { get; set; }
    public bool HasPermission { get; set; }
    public bool IsActivityEnabled { get; set; }
    public bool IsMenuVisible { get; set; }
    public bool CanExecute { get; set; }
    public bool IsDenied { get; set; }
}

[Table("access_dirty", Schema = "authorization")]
public sealed class AccessDirty
{
    public Guid UserId { get; set; }
    public Guid SubsystemId { get; set; }
    public DateTime MarkedAtUtc { get; set; } = DateTime.UtcNow;
    public string Reason { get; set; } = "";
    public bool SecurityCritical { get; set; }
}
