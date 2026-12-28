using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using OpenIddict.EntityFrameworkCore;
using Uams.Host.Modules.Applications;
using Uams.Host.Modules.Audit;
using Uams.Host.Modules.Authorization;
using Uams.Host.Modules.Configuration;
using Uams.Host.Modules.Delegation;
using Uams.Host.Modules.Identity;
using Uams.Host.Modules.Integration;
using Uams.Host.Modules.Security;
using Uams.Host.Modules.Sessions;
using Group = Uams.Host.Modules.Authorization.Group;

namespace Uams.Host.Data;

public sealed class UamsDbContext(DbContextOptions<UamsDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Subsystem> Subsystems => Set<Subsystem>();
    public DbSet<Activity> Activities => Set<Activity>();
    public DbSet<Group> Groups => Set<Group>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<UserGroup> UserGroups => Set<UserGroup>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<GroupRole> GroupRoles => Set<GroupRole>();
    public DbSet<UserPermission> UserPermissions => Set<UserPermission>();
    public DbSet<GroupPermission> GroupPermissions => Set<GroupPermission>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<EffectiveAccess> EffectiveAccess => Set<EffectiveAccess>();
    public DbSet<EffectivePermission> EffectivePermissions => Set<EffectivePermission>();
    public DbSet<AccessDirty> AccessDirty => Set<AccessDirty>();
    public DbSet<SubsystemManager> SubsystemManagers => Set<SubsystemManager>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<LoginFailure> LoginFailures => Set<LoginFailure>();
    public DbSet<OriginFailure> OriginFailures => Set<OriginFailure>();
    public DbSet<CaptchaChallenge> CaptchaChallenges => Set<CaptchaChallenge>();
    public DbSet<OtpChallenge> OtpChallenges => Set<OtpChallenge>();
    public DbSet<AllowedIpRange> AllowedIpRanges => Set<AllowedIpRange>();
    public DbSet<OrganizationSettings> OrganizationSettings => Set<OrganizationSettings>();
    public DbSet<LoginLog> LoginLogs => Set<LoginLog>();
    public DbSet<ActivityLog> ActivityLogs => Set<ActivityLog>();
    public DbSet<ChangeLog> ChangeLogs => Set<ChangeLog>();
    public DbSet<SystemError> SystemErrors => Set<SystemError>();
    public DbSet<ActivityAlert> ActivityAlerts => Set<ActivityAlert>();
    public DbSet<OutboxEvent> OutboxEvents => Set<OutboxEvent>();
    public DbSet<InboxMessage> InboxMessages => Set<InboxMessage>();
    public DbSet<SmsMessage> SmsMessages => Set<SmsMessage>();
    public DbSet<OutboxSequence> OutboxSequences => Set<OutboxSequence>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasPostgresExtension("ltree");
        modelBuilder.UseOpenIddict();

        ConfigureIdentity(modelBuilder);
        ConfigureApplications(modelBuilder);
        ConfigureAuthorization(modelBuilder);
        ConfigurePlatform(modelBuilder);
        ConfigureAudit(modelBuilder);
        ConfigureIntegration(modelBuilder);

        ConfigureOpenIddictTables(modelBuilder);

        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            foreach (var property in entityType.GetProperties())
            {
                property.SetColumnName(ToSnakeCase(property.Name));
            }
        }
    }

    private static void ConfigureIdentity(ModelBuilder b)
    {
        b.Entity<User>(e =>
        {
            e.ToTable("users", "identity");
            e.Property(x => x.UserName).HasMaxLength(100);
            e.Property(x => x.NormalizedUserName).HasMaxLength(100);
            e.Property(x => x.DisplayName).HasMaxLength(200);
            e.Property(x => x.Email).HasMaxLength(256);
            e.Property(x => x.NormalizedEmail).HasMaxLength(256);
            e.Property(x => x.PhoneNumber).HasMaxLength(32);
            e.Property(x => x.AccountType).HasConversion<string>().HasMaxLength(24);
            e.HasIndex(x => x.NormalizedUserName).IsUnique().HasDatabaseName("ux_users_normalized_username");
            e.HasOne(x => x.Subsystem).WithMany().HasForeignKey(x => x.SubsystemId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<IdentityUserLogin<Guid>>(e =>
        {
            e.ToTable("external_identities", "identity");
            e.HasKey(x => new { x.LoginProvider, x.ProviderKey });
        });
        b.Entity<IdentityUserClaim<Guid>>().ToTable("user_claims", "identity");
        b.Entity<IdentityUserToken<Guid>>(e =>
        {
            e.ToTable("user_tokens", "identity");
            e.HasKey(x => new { x.UserId, x.LoginProvider, x.Name });
        });
    }

    private static void ConfigureApplications(ModelBuilder b)
    {
        b.Entity<Subsystem>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Code).HasMaxLength(100).IsRequired();
            e.Property(x => x.NormalizedCode).HasMaxLength(100).IsRequired();
            e.Property(x => x.Title).HasMaxLength(250).IsRequired();
            e.HasIndex(x => x.NormalizedCode).IsUnique().HasDatabaseName("ux_subsystems_normalized_code");
        });

        b.Entity<Activity>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Code).HasMaxLength(100).IsRequired();
            e.Property(x => x.NormalizedCode).HasMaxLength(100).IsRequired();
            e.Property(x => x.Title).HasMaxLength(250).IsRequired();
            e.Property(x => x.Category).HasMaxLength(150);
            e.Property(x => x.Path).HasColumnType("ltree").IsRequired();
            e.Property(x => x.MetadataJson).HasColumnType("jsonb");
            e.HasOne(x => x.Subsystem).WithMany().HasForeignKey(x => x.SubsystemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Parent).WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.Path).HasMethod("gist").HasDatabaseName("ix_activities_path_gist");
            e.HasIndex(x => new { x.SubsystemId, x.NormalizedCode })
                .IsUnique()
                .HasFilter("parent_id IS NULL")
                .HasDatabaseName("ux_activities_root_code");
            e.HasIndex(x => new { x.ParentId, x.NormalizedCode })
                .IsUnique()
                .HasFilter("parent_id IS NOT NULL")
                .HasDatabaseName("ux_activities_child_code");
            e.HasIndex(x => new { x.ParentId, x.SortOrder });
            e.ToTable(t => t.HasCheckConstraint("ck_activities_not_self_parent", "parent_id IS NULL OR parent_id <> id"));
        });
    }

    private static void ConfigureAuthorization(ModelBuilder b)
    {
        b.Entity<Group>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.NameFa).HasMaxLength(50).IsRequired();
            e.Property(x => x.NameEn).HasMaxLength(50).IsRequired();
            e.Property(x => x.NormalizedNameFa).HasMaxLength(100).IsRequired();
            e.Property(x => x.NormalizedNameEn).HasMaxLength(50).IsRequired();
            e.HasIndex(x => x.NormalizedNameFa).IsUnique().HasDatabaseName("ux_groups_name_fa");
            e.HasIndex(x => x.NormalizedNameEn).IsUnique().HasDatabaseName("ux_groups_name_en");
            e.HasOne(x => x.Subsystem).WithMany().HasForeignKey(x => x.SubsystemId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Role>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.NameFa).HasMaxLength(50).IsRequired();
            e.Property(x => x.NameEn).HasMaxLength(50).IsRequired();
            e.Property(x => x.NormalizedNameFa).HasMaxLength(100).IsRequired();
            e.Property(x => x.NormalizedNameEn).HasMaxLength(50).IsRequired();
            e.HasIndex(x => x.NormalizedNameFa).IsUnique().HasDatabaseName("ux_roles_name_fa");
            e.HasIndex(x => x.NormalizedNameEn).IsUnique().HasDatabaseName("ux_roles_name_en");
            e.HasOne(x => x.Subsystem).WithMany().HasForeignKey(x => x.SubsystemId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<UserGroup>(e =>
        {
            e.HasKey(x => new { x.UserId, x.GroupId });
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Group).WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<UserRole>(e =>
        {
            e.HasKey(x => new { x.UserId, x.RoleId });
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Role).WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<GroupRole>(e =>
        {
            e.HasKey(x => new { x.GroupId, x.RoleId });
            e.HasOne(x => x.Group).WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Role).WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<UserPermission>(e =>
        {
            e.HasKey(x => new { x.UserId, x.ActivityId });
            e.Property(x => x.Effect).HasConversion<string>().HasMaxLength(16);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Activity).WithMany().HasForeignKey(x => x.ActivityId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<GroupPermission>(e =>
        {
            e.HasKey(x => new { x.GroupId, x.ActivityId });
            e.Property(x => x.Effect).HasConversion<string>().HasMaxLength(16);
            e.HasOne(x => x.Group).WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Activity).WithMany().HasForeignKey(x => x.ActivityId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<RolePermission>(e =>
        {
            e.HasKey(x => new { x.RoleId, x.ActivityId });
            e.HasOne(x => x.Role).WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Activity).WithMany().HasForeignKey(x => x.ActivityId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<EffectiveAccess>(e =>
        {
            e.HasKey(x => new { x.UserId, x.SubsystemId });
            e.Property(x => x.AccessVersion).IsConcurrencyToken();
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<EffectivePermission>(e =>
        {
            e.HasKey(x => new { x.UserId, x.SubsystemId, x.ActivityId });
            e.HasOne<EffectiveAccess>().WithMany().HasForeignKey(x => new { x.UserId, x.SubsystemId }).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<AccessDirty>(e =>
        {
            e.HasKey(x => new { x.UserId, x.SubsystemId });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    private static void ConfigurePlatform(ModelBuilder b)
    {
        b.Entity<SubsystemManager>(e =>
        {
            e.HasKey(x => new { x.SubsystemId, x.UserId });
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<Session>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.TerminationReason).HasMaxLength(64);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Subsystem).WithMany().HasForeignKey(x => x.SubsystemId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.UserId, x.SubsystemId })
                .IsUnique()
                .HasFilter("terminated_at_utc IS NULL")
                .HasDatabaseName("ux_sessions_one_active");
            e.HasIndex(x => x.LastHeartbeatAtUtc);
            e.HasIndex(x => x.TerminatedAtUtc);
        });
        b.Entity<LoginFailure>(e =>
        {
            e.HasKey(x => new { x.UserId, x.SubsystemId });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<OriginFailure>(e => e.HasKey(x => x.Origin));
        b.Entity<CaptchaChallenge>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.ExpiresAtUtc);
            e.HasOne(x => x.Subsystem).WithMany().HasForeignKey(x => x.SubsystemId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<OtpChallenge>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.UserId, x.SubsystemId });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<AllowedIpRange>(e => e.HasKey(x => x.Id));
        b.Entity<OrganizationSettings>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.OrganizationName).HasMaxLength(200).IsRequired();
            e.Property(x => x.AdminMobile).HasMaxLength(32);
            e.Property(x => x.SmsSenderNumber).HasMaxLength(32);
            e.Property(x => x.LoginSmsTemplate).HasMaxLength(500);
            e.Property(x => x.AlertSmsTemplate).HasMaxLength(500);
            e.Property(x => x.VersionNotes).HasMaxLength(2000);
            e.ToTable(t => t.HasCheckConstraint("ck_settings_singleton", "id = 1"));
        });
    }

    private static void ConfigureAudit(ModelBuilder b)
    {
        b.Entity<LoginLog>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).UseIdentityByDefaultColumn();
            e.Property(x => x.PrevHash).HasMaxLength(64).IsRequired();
            e.Property(x => x.Hash).HasMaxLength(64).IsRequired();
            e.HasIndex(x => x.OccurredAtUtc);
            e.HasIndex(x => x.SessionId);
            e.HasIndex(x => x.UserId);
        });
        b.Entity<ActivityLog>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).UseIdentityByDefaultColumn();
            e.Property(x => x.PrevHash).HasMaxLength(64).IsRequired();
            e.Property(x => x.Hash).HasMaxLength(64).IsRequired();
            e.HasIndex(x => x.OccurredAtUtc);
            e.HasIndex(x => x.UserId);
        });
        b.Entity<ChangeLog>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).UseIdentityByDefaultColumn();
            e.Property(x => x.PrevHash).HasMaxLength(64).IsRequired();
            e.Property(x => x.Hash).HasMaxLength(64).IsRequired();
            e.HasIndex(x => x.OccurredAtUtc);
            e.HasIndex(x => x.ActorUserId);
        });
        b.Entity<SystemError>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).UseIdentityByDefaultColumn();
            e.HasIndex(x => x.OccurredAtUtc);
        });
        b.Entity<ActivityAlert>(e => e.HasKey(x => x.ThresholdCount));
    }

    private static void ConfigureIntegration(ModelBuilder b)
    {
        b.Entity<OutboxEvent>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.EventId).IsUnique().HasDatabaseName("ux_outbox_event_id");
            e.HasIndex(x => new { x.ProcessedAtUtc, x.DeadLetteredAtUtc, x.NextAttemptAtUtc });
            e.Property(x => x.PayloadJson).HasColumnType("jsonb");
        });
        b.Entity<InboxMessage>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.EventId).IsUnique().HasDatabaseName("ux_inbox_event_id");
            e.Property(x => x.PayloadJson).HasColumnType("jsonb");
        });
        b.Entity<SmsMessage>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.CreatedAtUtc);
        });
        b.Entity<OutboxSequence>(e => e.HasKey(x => x.AggregateType));
    }

    private static void ConfigureOpenIddictTables(ModelBuilder b)
    {
        var names = new Dictionary<string, string>
        {
            ["Application"] = "applications",
            ["Authorization"] = "authorizations",
            ["Scope"] = "scopes",
            ["Token"] = "tokens"
        };
        foreach (var entity in b.Model.GetEntityTypes())
        {
            var ns = entity.ClrType.Namespace ?? "";
            if (!ns.StartsWith("OpenIddict.EntityFrameworkCore.Models", StringComparison.Ordinal)) continue;
            foreach (var (suffix, table) in names)
            {
                if (entity.ClrType.Name.EndsWith(suffix, StringComparison.Ordinal))
                {
                    entity.SetSchema("oauth");
                    entity.SetTableName(table);
                }
            }
        }
    }

    public static string ToSnakeCase(string value) =>
        Regex.Replace(value, "(?<!^)(?=[A-Z])", "_").ToLowerInvariant();
}
