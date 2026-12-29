using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Uams.Host.Modules.Applications;
using Uams.Host.Modules.Configuration;
using Uams.Host.Modules.Identity;

namespace Uams.Host.Data;

public static class DbSeeder
{
    public static string Label(Guid id) => "n" + id.ToString("N");

    public static async Task SeedAsync(IServiceProvider services, IConfiguration configuration, IHostEnvironment environment)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<UamsDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("DbSeeder");

        var settings = await db.OrganizationSettings.FirstOrDefaultAsync(x => x.Id == 1);
        if (settings is null)
        {
            settings = new OrganizationSettings
            {
                Id = 1,
                OrganizationName = configuration["Seed:OrganizationName"] ?? "شرکت نمونه انتقال برق",
                VersionNotes = configuration["App:VersionNotes"] ?? "نسخه ۱٫۰ — سامانه مدیریت دسترسی سازمانی (UAMS)"
            };
            db.OrganizationSettings.Add(settings);
            await db.SaveChangesAsync();
        }

        var subsystem = await db.Subsystems.FirstOrDefaultAsync(x => x.NormalizedCode == "uams");
        if (subsystem is null)
        {
            subsystem = new Subsystem { Id = Guid.NewGuid(), Code = "UAMS", NormalizedCode = "uams", Title = "سامانه مدیریت دسترسی کاربران", RequiresEditor = false };
            db.Subsystems.Add(subsystem);
            await db.SaveChangesAsync();
        }

        var root = await db.Activities.FirstOrDefaultAsync(x => x.SubsystemId == subsystem.Id && x.ParentId == null);
        if (root is null)
        {
            root = new Activity
            {
                Id = Guid.NewGuid(), SubsystemId = subsystem.Id, Code = "UAMS", NormalizedCode = "uams",
                Title = subsystem.Title, IsEnabled = true, SortOrder = 0, Path = new LTree(Label(Guid.NewGuid()))
            };
            root.Path = new LTree(Label(root.Id));
            db.Activities.Add(root);
            subsystem.RootActivityId = root.Id;
            await db.SaveChangesAsync();
        }
        else if (subsystem.RootActivityId != root.Id)
        {
            subsystem.RootActivityId = root.Id;
            await db.SaveChangesAsync();
        }

        var seeds = new (string Code, string Title, string Category, bool Login, int Order)[]
        {
            ("Login", "ورود به پنل مدیریت", "عمومی", true, 0),
            ("Activities", "مدیریت فعالیت‌ها و مجوزها", "مدیریت دسترسی", false, 1),
            ("Users", "مدیریت کاربران", "مدیریت کاربران", false, 2),
            ("Groups", "مدیریت گروه‌ها", "مدیریت دسترسی", false, 3),
            ("Roles", "مدیریت نقش‌ها", "مدیریت دسترسی", false, 4),
            ("Managers", "مدیریت مدیران زیرسامانه‌ها", "مدیریت دسترسی", false, 5),
            ("ActiveSessions", "نشست‌های فعال", "نظارت", false, 6),
            ("AdvancedReports", "گزارش‌های پیشرفته", "گزارش‌ها", false, 7),
            ("Settings", "تنظیمات سازمان", "مدیریت سامانه", false, 8)
        };
        var changed = false;
        foreach (var seed in seeds)
        {
            var normalized = seed.Code.ToLowerInvariant();
            var existing = await db.Activities.FirstOrDefaultAsync(x => x.ParentId == root.Id && x.NormalizedCode == normalized);
            if (existing is null)
            {
                var activity = new Activity
                {
                    Id = Guid.NewGuid(), SubsystemId = subsystem.Id, ParentId = root.Id, Parent = root,
                    Code = seed.Code, NormalizedCode = normalized, Title = seed.Title, Category = seed.Category,
                    IsEnabled = true, IsLoginActivity = seed.Login, SortOrder = seed.Order,
                    Path = new LTree(root.Path.ToString() + "." + Label(Guid.NewGuid()))
                };
                activity.Path = new LTree(root.Path.ToString() + "." + Label(activity.Id));
                db.Activities.Add(activity);
                changed = true;
            }
            else if (seed.Login && !existing.IsLoginActivity)
            {
                existing.IsLoginActivity = true;
                changed = true;
            }
        }
        if (changed) await db.SaveChangesAsync();

        var adminUsername = configuration["Seed:AdminUsername"] ?? "admin";
        if (!await db.Users.AnyAsync(x => x.NormalizedUserName == adminUsername.ToUpperInvariant()))
        {
            var adminPassword = configuration["Seed:AdminPassword"];
            if (string.IsNullOrWhiteSpace(adminPassword))
            {
                if (!environment.IsDevelopment())
                    throw new InvalidOperationException("Seed admin password must be supplied via configuration in non-development environments.");
                adminPassword = "Admin@12345";
            }
            var admin = new User
            {
                Id = Guid.NewGuid(), UserName = adminUsername, DisplayName = "مدیر ارشد",
                AccountType = AccountType.Internal, SubsystemId = subsystem.Id, IsSuperAdmin = true,
                IsSystemAccount = true, IsActive = true, IsEditor = false, LockoutEnabled = false,
                CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow, EmailConfirmed = true
            };
            var result = await userManager.CreateAsync(admin, adminPassword);
            if (!result.Succeeded)
                throw new InvalidOperationException("Seeding super admin failed: " + string.Join("; ", result.Errors.Select(e => e.Description)));
            admin.NormalizedUserName = adminUsername.ToUpperInvariant();
            await db.SaveChangesAsync();
            logger.LogInformation("Seeded super admin account {Username}", adminUsername);
        }

        await WebGisPermissionSeed.SeedAsync(db);
    }
}
