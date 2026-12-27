using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace Uams.Host.Modules.Applications;

[Table("subsystems", Schema = "applications")]
public sealed class Subsystem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Code { get; set; } = "";
    public string NormalizedCode { get; set; } = "";
    public string Title { get; set; } = "";
    public bool RequiresEditor { get; set; }
    public Guid? RootActivityId { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("activities", Schema = "applications")]
public sealed class Activity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SubsystemId { get; set; }
    public Subsystem? Subsystem { get; set; }
    public Guid? ParentId { get; set; }
    public Activity? Parent { get; set; }
    public string Code { get; set; } = "";
    public string NormalizedCode { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Category { get; set; }
    public bool IsEnabled { get; set; } = true;
    public bool IsLoginActivity { get; set; }
    public int SortOrder { get; set; }
    public LTree Path { get; set; } = new("root");
    public bool IsRegional { get; set; }
    public string? MetadataJson { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
