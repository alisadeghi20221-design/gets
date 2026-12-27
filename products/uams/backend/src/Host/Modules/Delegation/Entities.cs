using System.ComponentModel.DataAnnotations.Schema;
using Uams.Host.Modules.Identity;

namespace Uams.Host.Modules.Delegation;

[Table("subsystem_managers", Schema = "delegation")]
public sealed class SubsystemManager
{
    public Guid SubsystemId { get; set; }
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public DateTime AppointedAtUtc { get; set; } = DateTime.UtcNow;
    public Guid? AppointedByUserId { get; set; }
}
