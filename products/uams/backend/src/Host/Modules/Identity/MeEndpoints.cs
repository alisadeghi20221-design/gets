using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Uams.Host.Common;
using Uams.Host.Data;
using Uams.Host.Modules.Audit;
using Uams.Host.Modules.Authorization;
using Uams.Host.Modules.Configuration;
using Uams.Host.Modules.Integration;
using Uams.Host.Modules.Sessions;

namespace Uams.Host.Modules.Identity;

public sealed record ChangeOwnPasswordRequest(string CurrentPassword, string NewPassword, string ConfirmPassword);

public static class MeEndpoints
{
    public static IEndpointRouteBuilder MapMeEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/meta", Meta).AllowAnonymous();
        app.MapGet("/api/v1/me", Me).RequireAuthorization();
        app.MapGet("/api/v1/me/menu", Menu).RequireAuthorization();
        app.MapPost("/api/v1/me/change-password", ChangePassword).RequireAuthorization();
        app.MapGet("/api/v1/help/uams", Help).RequireAuthorization();

        var lookups = app.MapGroup("/api/v1/lookups").WithTags("Lookups");
        lookups.MapGet("/subsystems", LookupSubsystems).RequireAuthorization();
        lookups.MapGet("/groups", LookupGroups).RequireAuthorization();
        lookups.MapGet("/roles", LookupRoles).RequireAuthorization();
        lookups.MapGet("/users", LookupUsers).RequireAuthorization();
        lookups.MapGet("/activities", LookupActivities).RequireAuthorization();
        return app;
    }

    private static async Task<IResult> Meta(SettingsService settings, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0] ?? "1.0.0";
        return Results.Ok(new
        {
            organizationName = s.OrganizationName, version, s.VersionNotes,
            logoUrl = "/logo.svg", defaultSubsystemCode = AuthService.UamsSubsystemCode,
            requireTwoFactor = s.RequireTwoFactor, manualAccessUpdate = s.ManualAccessUpdate,
            enableOrganizationalAccounts = s.EnableOrganizationalAccounts,
            enableEditorWorkspace = s.EnableEditorWorkspace,
            enableActivityStructureTransfer = s.EnableActivityStructureTransfer,
            enableUserActivityLogging = s.EnableUserActivityLogging,
            showErrorReports = s.ShowErrorReports,
            enableWindowsWorkstationAccountOption = s.EnableWindowsWorkstationAccountOption
        });
    }

    private static async Task<IResult> Me(HttpContext ctx, UamsDbContext db, AuthorizationService authz, SettingsService settings, CancellationToken ct)
    {
        var userId = ctx.User.UserId(); var sid = ctx.User.SessionId();
        var user = await db.Users.AsNoTracking().Include(u => u.Subsystem).FirstOrDefaultAsync(u => u.Id == userId, ct)
                   ?? throw DomainException.Unauthorized("کاربر یافت نشد");
        var session = await db.Sessions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == sid, ct);
        var currentSettings = await settings.GetAsync(ct);
        var managed = await db.SubsystemManagers.AsNoTracking().Where(x => x.UserId == userId).Join(db.Subsystems.AsNoTracking(), m => m.SubsystemId, s => s.Id,
            (m, s) => new { s.Id, s.Title }).ToListAsync(ct);
        var loginEvents = await db.LoginLogs.AsNoTracking()
            .Where(x => x.UserId == userId && x.EntryType == "Login" && x.Result != "Failed" && x.SubsystemId == ctx.User.SubsystemId())
            .OrderBy(x => x.OccurredAtUtc).Select(x => x.OccurredAtUtc).ToListAsync(ct);
        return Results.Ok(new
        {
            userId = user.Id, username = user.UserName, displayName = user.DisplayName,
            subsystemId = user.SubsystemId, subsystemCode = user.Subsystem?.Code, subsystemTitle = user.Subsystem?.Title,
            isSuperAdmin = user.IsSuperAdmin, isEditor = user.IsEditor, accountType = user.AccountType.ToString(),
            phoneNumber = user.PhoneNumber, expiresAtUtc = user.ExpiresAtUtc,
            isManager = managed.Count > 0, managedSubsystems = managed,
            sessionId = sid, sessionSubsystemId = ctx.User.SubsystemId(),
            firstLoginAtUtc = loginEvents.Count > 0 ? loginEvents[0] : (DateTime?)null,
            lastLoginAtUtc = loginEvents.Count > 0 ? loginEvents[^1] : (DateTime?)null,
            sessionExpiresAtUtc = session?.ExpiresAtUtc,
            idleTimeoutMinutes = currentSettings.IdleTimeoutMinutes,
            manualAccessUpdate = currentSettings.ManualAccessUpdate,
            requireTwoFactor = currentSettings.RequireTwoFactor,
            versionNotes = currentSettings.VersionNotes,
            canChangeOwnPassword = user.AccountType == AccountType.Internal
        });
    }

    private static async Task<IResult> Menu(HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        var userId = ctx.User.UserId(); var subsystemId = ctx.User.SubsystemId();
        var access = await authz.EnsureAccessAsync(userId, subsystemId, ct: ct);
        var isSuper = await authz.IsSuperAdminAsync(userId, ct);
        var rows = await (from ep in db.EffectivePermissions.AsNoTracking()
                          join a in db.Activities.AsNoTracking() on ep.ActivityId equals a.Id
                          where ep.UserId == userId && ep.SubsystemId == subsystemId && ep.IsMenuVisible
                          select new { a.Id, a.ParentId, a.Code, a.Title, a.Category, a.SortOrder, a.IsEnabled }).ToListAsync(ct);
        if (!isSuper) rows = rows.Where(r => !string.Equals(r.Code, "Settings", StringComparison.OrdinalIgnoreCase)).ToList();
        rows = rows.Where(r => !string.Equals(r.Code, "Login", StringComparison.OrdinalIgnoreCase)).OrderBy(r => r.SortOrder).ThenBy(r => r.Title).ToList();
        var subsystem = await db.Subsystems.AsNoTracking().FirstOrDefaultAsync(x => x.Id == subsystemId, ct);
        return Results.Ok(new
        {
            accessVersion = access.AccessVersion,
            subsystem = new { id = subsystemId, code = subsystem?.Code, title = subsystem?.Title },
            visibleActivities = rows.Select(r => new { r.Id, r.ParentId, code = r.Code, title = r.Title, r.Category, r.SortOrder })
        });
    }

    private static async Task<IResult> ChangePassword(ChangeOwnPasswordRequest request, HttpContext ctx, UamsDbContext db, UserManager<User> userManager,
        SettingsService settings, AuthorizationService authz, AuditLedgerService audit, SessionService sessions, CancellationToken ct)
    {
        var userId = ctx.User.UserId();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct) ?? throw DomainException.Unauthorized("کاربر یافت نشد");
        if (user.AccountType != AccountType.Internal) throw DomainException.Domain("تغییر رمز داخلی برای حساب سازمانی جایگزین رمز سازمانی نیست");
        var currentSettings = await settings.GetAsync(ct);
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrEmpty(request.CurrentPassword) || !await userManager.CheckPasswordAsync(user, request.CurrentPassword))
            errors["currentPassword"] = ["رمز عبور فعلی نادرست است"];
        var policy = PasswordPolicy.Validate(request.NewPassword, currentSettings.RequireComplexPassword);
        if (policy is not null) errors["newPassword"] = [policy];
        if (!string.Equals(request.NewPassword, request.ConfirmPassword, StringComparison.Ordinal)) errors["confirmPassword"] = ["تکرار رمز عبور با رمز جدید مطابقت ندارد"];
        if (request.NewPassword == request.CurrentPassword) errors["newPassword"] = ["رمز جدید نباید با رمز قبلی یکسان باشد"];
        if (errors.Count > 0) throw DomainException.BadRequest("پارامتر های ارسالی معتبر نیستند", errors: errors);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var result = await userManager.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!result.Succeeded) throw DomainException.Domain("تغییر رمز ناموفق بود: " + string.Join("؛ ", result.Errors.Select(e => e.Description)));
        user.LockoutEnd = null; user.LockoutEnabled = false; user.AccessFailedCount = 0; user.UpdatedAtUtc = DateTime.UtcNow;
        db.LoginFailures.RemoveRange(await db.LoginFailures.Where(x => x.UserId == user.Id).ToListAsync(ct));
        await db.SaveChangesAsync(ct);
        var notices = await sessions.TerminateAllForUserAsync(user.Id, SessionReasons.PasswordChanged, ct);
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "PasswordChanged", ActorUserId = user.Id, ActorUsername = ctx.User.UserName(),
            SubjectType = "user", SubjectId = user.Id.ToString(), SubjectTitle = user.UserName ?? "",
            Description = "کاربر رمز عبور خود را تغییر داد؛ قفل حساب برداشته و همه نشست‌های او خاتمه یافت."
        }, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        await sessions.NotifyAsync(notices);
        return Results.Ok(new { message = "رمز عبور با موفقیت تغییر کرد؛ لطفاً دوباره وارد شوید" });
    }

    private static async Task<IResult> Help(HttpContext ctx, IWebHostEnvironment env)
    {
        var path = Path.Combine(env.ContentRootPath, "wwwroot", "help", "uams-guide.md");
        if (!File.Exists(path)) throw DomainException.NotFound("راهنمای زیرسامانه یافت نشد");
        return Results.File(await File.ReadAllBytesAsync(path, ctx.RequestAborted), "text/markdown; charset=utf-8", "uams-help.md");
    }

    private static async Task<IResult> LookupSubsystems(HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        var managed = await authz.GetManagedSubsystemIdsAsync(ctx.User.UserId(), ct);
        var rows = await db.Subsystems.AsNoTracking().Where(x => managed.Contains(x.Id)).OrderBy(x => x.Title)
            .Select(x => new { x.Id, x.Code, x.Title, x.RequiresEditor }).ToListAsync(ct);
        return Results.Ok(new { items = rows });
    }

    private static async Task<IResult> LookupGroups(Guid? subsystemId, HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        var managed = await authz.GetManagedSubsystemIdsAsync(ctx.User.UserId(), ct);
        var q = db.Groups.AsNoTracking().Where(x => managed.Contains(x.SubsystemId));
        if (subsystemId is not null) q = q.Where(x => x.SubsystemId == subsystemId);
        var rows = await q.OrderBy(x => x.NameFa).Select(x => new { x.Id, x.NameFa, x.NameEn, x.SubsystemId }).ToListAsync(ct);
        return Results.Ok(new { items = rows });
    }

    private static async Task<IResult> LookupRoles(Guid? subsystemId, HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        var managed = await authz.GetManagedSubsystemIdsAsync(ctx.User.UserId(), ct);
        var q = db.Roles.AsNoTracking().Where(x => managed.Contains(x.SubsystemId));
        if (subsystemId is not null) q = q.Where(x => x.SubsystemId == subsystemId);
        var rows = await q.OrderBy(x => x.NameFa).Select(x => new { x.Id, x.NameFa, x.NameEn, x.SubsystemId }).ToListAsync(ct);
        return Results.Ok(new { items = rows });
    }

    private static async Task<IResult> LookupUsers(Guid? subsystemId, HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        var managed = await authz.GetManagedSubsystemIdsAsync(ctx.User.UserId(), ct);
        var now = DateTime.UtcNow;
        var q = db.Users.AsNoTracking().Where(x => managed.Contains(x.SubsystemId) && !x.IsSystemAccount && !x.IsSuperAdmin && x.IsActive && (x.ExpiresAtUtc == null || x.ExpiresAtUtc > now));
        if (subsystemId is not null) q = q.Where(x => x.SubsystemId == subsystemId);
        var rows = await q.OrderBy(x => x.DisplayName).Take(2000).Select(x => new { x.Id, username = x.UserName, x.DisplayName, x.SubsystemId, x.IsEditor }).ToListAsync(ct);
        return Results.Ok(new { items = rows });
    }

    private static async Task<IResult> LookupActivities(Guid? subsystemId, HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        var managed = await authz.GetManagedSubsystemIdsAsync(ctx.User.UserId(), ct);
        var q = db.Activities.AsNoTracking().Where(x => managed.Contains(x.SubsystemId));
        if (subsystemId is not null) q = q.Where(x => x.SubsystemId == subsystemId);
        var rows = await q.OrderBy(x => x.SortOrder).ThenBy(x => x.Title).Select(x => new { x.Id, x.Code, x.Title, x.SubsystemId, x.ParentId, x.IsEnabled, x.IsLoginActivity }).ToListAsync(ct);
        return Results.Ok(new { items = rows });
    }
}
