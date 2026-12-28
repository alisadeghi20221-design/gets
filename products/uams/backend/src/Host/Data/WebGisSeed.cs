using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Uams.Host.Modules.Applications;
using Uams.Host.Modules.Authorization;
using Uams.Host.Modules.Identity;

namespace Uams.Host.Data;

/// <summary>
/// Seeds the WebGIS subsystem, its permission tree, default WebGIS roles/groups and optional development demo users.
/// This is metadata owned by UAMS; the WebGIS product keeps its own database and only consumes these permissions via OIDC/API.
/// </summary>
public static class WebGisSeed
{
    private const string SubsystemCode = "WEBGIS";

    private sealed record Node(string Code, string? Parent, string Title, string Category, bool Login = false, int Order = 0);

    public static async Task SeedAsync(IServiceProvider services, IConfiguration configuration, IHostEnvironment environment)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<UamsDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("WebGisSeed");

        var subsystem = await db.Subsystems.FirstOrDefaultAsync(x => x.NormalizedCode == "webgis");
        if (subsystem is null)
        {
            subsystem = new Subsystem
            {
                Id = Guid.NewGuid(), Code = SubsystemCode, NormalizedCode = "webgis",
                Title = "سامانه عملیات مکانی شبکه انتقال برق (WebGIS)", RequiresEditor = true
            };
            db.Subsystems.Add(subsystem);
            await db.SaveChangesAsync();
        }
        else if (!subsystem.RequiresEditor)
        {
            subsystem.RequiresEditor = true;
        }

        var root = await db.Activities.FirstOrDefaultAsync(x => x.SubsystemId == subsystem.Id && x.ParentId == null);
        if (root is null)
        {
            root = new Activity
            {
                Id = Guid.NewGuid(), SubsystemId = subsystem.Id, Code = SubsystemCode, NormalizedCode = "webgis",
                Title = subsystem.Title, Category = "زیرسامانه", IsEnabled = true, SortOrder = 0,
                Path = new LTree(DbSeeder.Label(Guid.NewGuid()))
            };
            root.Path = new LTree(DbSeeder.Label(root.Id));
            db.Activities.Add(root);
            subsystem.RootActivityId = root.Id;
            await db.SaveChangesAsync();
        }
        else if (subsystem.RootActivityId != root.Id)
        {
            subsystem.RootActivityId = root.Id;
            await db.SaveChangesAsync();
        }

        // The WebGIS network-analysis feature was removed. Retire any activities seeded for it by earlier versions.
        var retiredNetworkActivities = await db.Activities
            .Where(x => x.SubsystemId == subsystem.Id && (x.NormalizedCode == "webgis.network" || x.NormalizedCode.StartsWith("webgis.network.")))
            .ToListAsync();
        if (retiredNetworkActivities.Count > 0)
        {
            var retiredIds = retiredNetworkActivities.Select(x => x.Id).ToList();
            await db.EffectivePermissions.Where(x => x.SubsystemId == subsystem.Id && retiredIds.Contains(x.ActivityId)).ExecuteDeleteAsync();
            await db.Activities.Where(x => retiredIds.Contains(x.Id) && x.ParentId != null).ExecuteDeleteAsync();
            await db.Activities.Where(x => retiredIds.Contains(x.Id)).ExecuteDeleteAsync();
        }

        // Tree is ordered parent-first. Codes are stable identifiers used by WebGIS authorization checks.
        var nodes = new List<Node>
        {
            new("Login", SubsystemCode, "ورود به WebGIS", "عمومی", true, 0),
            new("WebGIS.Map", SubsystemCode, "نقشه و نمایش", "نقشه", false, 1),
            new("WebGIS.Map.View", "WebGIS.Map", "مشاهده نقشه", "نقشه", false, 1),
            new("WebGIS.Map.Profiles", "WebGIS.Map", "پروفایل‌های نمایش نقشه", "نقشه", false, 2),
            new("WebGIS.Map.Basemaps", "WebGIS.Map", "مدیریت نقشه‌های پایه", "نقشه", false, 3),
            new("WebGIS.Map.Print", "WebGIS.Map", "چاپ و خروجی نقشه", "نقشه", false, 4),
            new("WebGIS.Equipment", SubsystemCode, "تجهیزات شبکه", "داده مکانی", false, 2),
            new("WebGIS.Equipment.View", "WebGIS.Equipment", "مشاهده تجهیزات", "داده مکانی", false, 1),
            new("WebGIS.Equipment.Create", "WebGIS.Equipment", "ایجاد تجهیز", "داده مکانی", false, 2),
            new("WebGIS.Equipment.Update", "WebGIS.Equipment", "ویرایش تجهیز", "داده مکانی", false, 3),
            new("WebGIS.Equipment.Delete", "WebGIS.Equipment", "حذف تجهیز", "داده مکانی", false, 4),
            new("WebGIS.Templates", SubsystemCode, "قالب‌های مکانی", "قالب", false, 3),
            new("WebGIS.Templates.Execute", "WebGIS.Templates", "اجرای قالب مکانی", "قالب", false, 1),
            new("WebGIS.Templates.Manage", "WebGIS.Templates", "مدیریت قالب‌ها", "قالب", false, 2),
            new("WebGIS.Versioning", SubsystemCode, "نسخه‌بندی و انتشار", "نسخه‌بندی", false, 4),
            new("WebGIS.Versioning.EditPrivate", "WebGIS.Versioning", "ویرایش در نسخه خصوصی", "نسخه‌بندی", false, 1),
            new("WebGIS.Versioning.Reconcile", "WebGIS.Versioning", "رفع تعارض نسخه", "نسخه‌بندی", false, 2),
            new("WebGIS.Versioning.Post", "WebGIS.Versioning", "انتشار در نقشه مرجع", "نسخه‌بندی", false, 3),
            new("WebGIS.Reports", SubsystemCode, "گزارش‌های عملیاتی", "گزارش‌ها", false, 6),
            new("WebGIS.Reports.Run", "WebGIS.Reports", "اجرای گزارش‌های عملیاتی", "گزارش‌ها", false, 1),
            new("WebGIS.Reports.Manage", "WebGIS.Reports", "مدیریت تعاریف گزارش", "گزارش‌ها", false, 2),
            new("WebGIS.Dashboards", SubsystemCode, "داشبوردهای تحلیلی", "داشبورد", false, 7),
            new("WebGIS.Dashboards.View", "WebGIS.Dashboards", "مشاهده داشبوردهای تحلیلی", "داشبورد", false, 1),
            new("WebGIS.Dashboards.Manage", "WebGIS.Dashboards", "مدیریت کاتالوگ داشبورد", "داشبورد", false, 2),
            new("WebGIS.Field", SubsystemCode, "تغییرات میدان", "میدان", false, 8),
            new("WebGIS.Field.Import", "WebGIS.Field", "ورود بسته تغییرات میدان", "میدان", false, 1),
            new("WebGIS.Field.Review", "WebGIS.Field", "بررسی صف تغییرات میدان", "میدان", false, 2),
            new("WebGIS.Overlays", SubsystemCode, "هم‌پوشانی مکانی", "هم‌پوشانی", false, 9),
            new("WebGIS.Overlays.Manage", "WebGIS.Overlays", "مدیریت هم‌پوشانی‌های مکانی", "هم‌پوشانی", false, 1),
            new("WebGIS.Devices", SubsystemCode, "دستگاه‌های سیار", "دستگاه", false, 10),
            new("WebGIS.Devices.Manage", "WebGIS.Devices", "مدیریت دستگاه‌های سیار", "دستگاه", false, 1),
            new("WebGIS.Administration", SubsystemCode, "مدیریت WebGIS", "مدیریت", false, 11),
            new("WebGIS.Administration.Layers", "WebGIS.Administration", "مدیریت لایه‌ها و کاتالوگ", "مدیریت", false, 1),
            new("WebGIS.Administration.SystemProfile", "WebGIS.Administration", "ویرایش پروفایل پیش‌فرض سیستم", "مدیریت", false, 2),
            new("WebGIS.Administration.Settings", "WebGIS.Administration", "تنظیمات WebGIS", "مدیریت", false, 3),
            new("WebGIS.Areas", SubsystemCode, "امور و محدوده‌های سازمانی", "محدوده", false, 12),
            new("WebGIS.Areas.AM-01", "WebGIS.Areas", "امور مرکزی تهران", "امور", false, 1),
            new("WebGIS.Areas.AM-02", "WebGIS.Areas", "امور شرق تهران", "امور", false, 2),
            new("WebGIS.Areas.AM-03", "WebGIS.Areas", "امور غرب تهران", "امور", false, 3)
        };

        var changed = false;
        var byCode = await db.Activities.Where(x => x.SubsystemId == subsystem.Id).ToDictionaryAsync(x => x.NormalizedCode);
        foreach (var node in nodes)
        {
            var normalized = node.Code.ToLowerInvariant();
            if (byCode.TryGetValue(normalized, out var existing))
            {
                if (node.Login && !existing.IsLoginActivity) { existing.IsLoginActivity = true; changed = true; }
                if (node.Parent == SubsystemCode && !existing.IsEnabled && node.Login)
                {
                    existing.IsEnabled = true; changed = true;
                }
                continue;
            }
            if (!byCode.TryGetValue(node.Parent!.ToLowerInvariant(), out var parent)) continue;
            var activity = new Activity
            {
                Id = Guid.NewGuid(), SubsystemId = subsystem.Id, ParentId = parent.Id, Parent = parent,
                Code = node.Code, NormalizedCode = normalized, Title = node.Title, Category = node.Category,
                IsEnabled = true, IsLoginActivity = node.Login, SortOrder = node.Order,
                Path = new LTree(parent.Path.ToString() + "." + DbSeeder.Label(Guid.NewGuid()))
            };
            activity.Path = new LTree(parent.Path.ToString() + "." + DbSeeder.Label(activity.Id));
            db.Activities.Add(activity);
            byCode[normalized] = activity;
            changed = true;
        }
        if (changed) await db.SaveChangesAsync();

        var activities = byCode.Values.ToList();
        Guid ActivityId(string code) => activities.First(a => a.NormalizedCode == code.ToLowerInvariant()).Id;

        // Role permission sets. These are role grants to activity nodes (role always covers descendants as well).
        var viewer = new[]
        {
            "Login", "WebGIS.Map.View", "WebGIS.Map.Profiles", "WebGIS.Map.Print",
            "WebGIS.Equipment.View", "WebGIS.Reports.Run",
            "WebGIS.Dashboards.View", "WebGIS.Areas.AM-01"
        };
        var editor = viewer.Concat(new[]
        {
            "WebGIS.Versioning.EditPrivate", "WebGIS.Versioning.Reconcile",
            "WebGIS.Equipment.Create", "WebGIS.Equipment.Update", "WebGIS.Equipment.Delete",
            "WebGIS.Templates.Execute", "WebGIS.Areas.AM-02"
        }).Distinct().ToArray();
        var manager = editor.Concat(new[]
        {
            "WebGIS.Versioning.Post", "WebGIS.Map.Basemaps",
            "WebGIS.Templates.Manage", "WebGIS.Reports.Manage", "WebGIS.Dashboards.Manage",
            "WebGIS.Field.Import", "WebGIS.Field.Review",
            "WebGIS.Overlays.Manage", "WebGIS.Devices.Manage",
            "WebGIS.Administration.Layers", "WebGIS.Administration.SystemProfile",
            "WebGIS.Administration.Settings", "WebGIS.Areas.AM-03"
        }).Distinct().ToArray();

        var viewerRole = await EnsureRoleAsync(db, subsystem.Id, "کاربر WebGIS", "WebGIS Viewer");
        var editorRole = await EnsureRoleAsync(db, subsystem.Id, "ویرایشگر WebGIS", "WebGIS Editor");
        var managerRole = await EnsureRoleAsync(db, subsystem.Id, "مدیر WebGIS", "WebGIS Manager");
        await EnsurePermissionsAsync(db, viewerRole.Id, viewer.Select(ActivityId));
        await EnsurePermissionsAsync(db, editorRole.Id, editor.Select(ActivityId));
        await EnsurePermissionsAsync(db, managerRole.Id, manager.Select(ActivityId));
        var viewerGroup = await EnsureGroupAsync(db, subsystem.Id, "کاربران WebGIS", "WebGIS Viewers");
        var editorGroup = await EnsureGroupAsync(db, subsystem.Id, "ویرایشگران WebGIS", "WebGIS Editors");
        var managerGroup = await EnsureGroupAsync(db, subsystem.Id, "مدیران WebGIS", "WebGIS Managers");
        await EnsureGroupRoleAsync(db, viewerGroup.Id, viewerRole.Id);
        await EnsureGroupRoleAsync(db, editorGroup.Id, editorRole.Id);
        await EnsureGroupRoleAsync(db, managerGroup.Id, managerRole.Id);
        await db.SaveChangesAsync();

        if (!environment.IsDevelopment() || !configuration.GetValue("Seed:DemoWebGisUsers", true)) return;
        var demoPassword = configuration["Seed:WebGisDemoPassword"] ?? "WebGis@12345";
        await EnsureDemoUserAsync(userManager, db, subsystem.Id, "webgisuser", "کاربر نمونه WebGIS", false, viewerGroup.Id, demoPassword, logger);
        await EnsureDemoUserAsync(userManager, db, subsystem.Id, "webgiseditor", "ویرایشگر نمونه WebGIS", true, editorGroup.Id, demoPassword, logger);
        await EnsureDemoUserAsync(userManager, db, subsystem.Id, "webgismanager", "مدیر نمونه WebGIS", true, managerGroup.Id, demoPassword, logger);
    }

    private static async Task<Role> EnsureRoleAsync(UamsDbContext db, Guid subsystemId, string nameFa, string nameEn)
    {
        var normFa = Common.PersianText.NormalizeName(nameFa);
        var normEn = nameEn.ToLowerInvariant();
        var role = await db.Roles.FirstOrDefaultAsync(x => x.NormalizedNameFa == normFa || x.NormalizedNameEn == normEn);
        if (role is not null) return role;
        role = new Role { Id = Guid.NewGuid(), SubsystemId = subsystemId, NameFa = nameFa, NameEn = nameEn, NormalizedNameFa = normFa, NormalizedNameEn = normEn };
        db.Roles.Add(role);
        await db.SaveChangesAsync();
        return role;
    }

    private static async Task<Group> EnsureGroupAsync(UamsDbContext db, Guid subsystemId, string nameFa, string nameEn)
    {
        var normFa = Common.PersianText.NormalizeName(nameFa);
        var normEn = nameEn.ToLowerInvariant();
        var group = await db.Groups.FirstOrDefaultAsync(x => x.NormalizedNameFa == normFa || x.NormalizedNameEn == normEn);
        if (group is not null) return group;
        group = new Group { Id = Guid.NewGuid(), SubsystemId = subsystemId, NameFa = nameFa, NameEn = nameEn, NormalizedNameFa = normFa, NormalizedNameEn = normEn };
        db.Groups.Add(group);
        await db.SaveChangesAsync();
        return group;
    }

    private static async Task EnsurePermissionsAsync(UamsDbContext db, Guid roleId, IEnumerable<Guid> activityIds)
    {
        var existing = await db.RolePermissions.Where(x => x.RoleId == roleId).Select(x => x.ActivityId).ToListAsync();
        foreach (var activityId in activityIds.Distinct())
            if (!existing.Contains(activityId))
                db.RolePermissions.Add(new RolePermission { RoleId = roleId, ActivityId = activityId, GrantedAtUtc = DateTime.UtcNow });
    }

    private static async Task EnsureGroupRoleAsync(UamsDbContext db, Guid groupId, Guid roleId)
    {
        if (!await db.GroupRoles.AnyAsync(x => x.GroupId == groupId && x.RoleId == roleId))
            db.GroupRoles.Add(new GroupRole { GroupId = groupId, RoleId = roleId, CreatedAtUtc = DateTime.UtcNow });
    }

    private static async Task EnsureDemoUserAsync(UserManager<User> userManager, UamsDbContext db, Guid subsystemId, string username, string displayName,
        bool isEditor, Guid groupId, string password, ILogger logger)
    {
        var user = await db.Users.FirstOrDefaultAsync(x => x.NormalizedUserName == username.ToUpperInvariant());
        if (user is null)
        {
            user = new User
            {
                Id = Guid.NewGuid(), UserName = username, DisplayName = displayName, AccountType = AccountType.Internal,
                SubsystemId = subsystemId, IsEditor = isEditor, IsActive = true, IsSuperAdmin = false, IsSystemAccount = false,
                LockoutEnabled = false, CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow, EmailConfirmed = true
            };
            var created = await userManager.CreateAsync(user, password);
            if (!created.Succeeded)
            {
                logger.LogWarning("Could not seed WebGIS demo user {Username}: {Errors}", username, string.Join("; ", created.Errors.Select(e => e.Description)));
                return;
            }
            logger.LogInformation("Seeded WebGIS demo user {Username}", username);
        }
        if (!await db.UserGroups.AnyAsync(x => x.UserId == user.Id && x.GroupId == groupId))
        {
            db.UserGroups.Add(new UserGroup { UserId = user.Id, GroupId = groupId, CreatedAtUtc = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
    }
}
