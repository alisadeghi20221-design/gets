using System.Text.Json;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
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

public sealed record CreateUserRequest(
    string Username, string DisplayName, string? AccountType, Guid SubsystemId, string? Password, string? ConfirmPassword,
    DateTime? ExpiresAtUtc, string? PhoneNumber, bool IsEditor);
public sealed record UpdateUserRequest(string DisplayName, string? PhoneNumber, DateTime? ExpiresAtUtc, Guid SubsystemId, bool IsEditor, bool IsActive);
public sealed record ResetPasswordRequest(string NewPassword, string ConfirmPassword);
public sealed record AssignGroupRequest(Guid GroupId);
public sealed record AssignRoleRequest(Guid RoleId);

public static partial class UsersEndpoints
{
    private static readonly HashSet<string> ReservedUsernames = new(StringComparer.OrdinalIgnoreCase) { "admin", "administrator", "system", "root" };

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_.-]*$")]
    private static partial Regex UsernameRegex();

    public static IEndpointRouteBuilder MapUsersEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/users").WithTags("Users");
        g.MapGet("", List).RequireAuthorization();
        g.MapGet("/export", Export).RequireAuthorization();
        g.MapPost("", Create).RequireAuthorization();
        g.MapGet("/{id:guid}", GetDetail).RequireAuthorization();
        g.MapPut("/{id:guid}", Update).RequireAuthorization();
        g.MapDelete("/{id:guid}", Delete).RequireAuthorization();
        g.MapPost("/{id:guid}/reset-password", ResetPassword).RequireAuthorization();
        g.MapPost("/{id:guid}/groups", AddGroup).RequireAuthorization();
        g.MapDelete("/{id:guid}/groups/{groupId:guid}", RemoveGroup).RequireAuthorization();
        g.MapPost("/{id:guid}/roles", AddRole).RequireAuthorization();
        g.MapDelete("/{id:guid}/roles/{roleId:guid}", RemoveRole).RequireAuthorization();
        return app;
    }

    private sealed record ListQuery(string? Search, Guid? SubsystemId, string? Active, string? AccountType, string? Editor, int Page = 1, int PageSize = 20, string? SortBy = "username", string? SortDir = "asc");

    private static IQueryable<User> ScopedUsers(UamsDbContext db, HashSet<Guid> managed) =>
        db.Users.AsNoTracking().Where(u => managed.Contains(u.SubsystemId) && !u.IsSystemAccount);

    private static IQueryable<User> ApplyFilters(IQueryable<User> query, ListQuery q)
    {
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var term = q.Search.Trim();
            query = query.Where(u => (u.UserName != null && u.UserName.Contains(term)) || u.DisplayName.Contains(term) || (u.PhoneNumber != null && u.PhoneNumber.Contains(term)));
        }
        if (q.SubsystemId is not null) query = query.Where(u => u.SubsystemId == q.SubsystemId);
        if (q.Active == "true") query = query.Where(u => u.IsActive);
        else if (q.Active == "false") query = query.Where(u => !u.IsActive);
        if (!string.IsNullOrWhiteSpace(q.AccountType) && Enum.TryParse<AccountType>(q.AccountType, true, out var type)) query = query.Where(u => u.AccountType == type);
        if (q.Editor == "true") query = query.Where(u => u.IsEditor);
        else if (q.Editor == "false") query = query.Where(u => !u.IsEditor);
        return query;
    }

    private static IQueryable<User> ApplySort(IQueryable<User> query, string? sortBy, string? dir)
    {
        var desc = string.Equals(dir, "desc", StringComparison.OrdinalIgnoreCase);
        return (sortBy?.ToLowerInvariant()) switch
        {
            "displayname" => desc ? query.OrderByDescending(u => u.DisplayName) : query.OrderBy(u => u.DisplayName),
            "expiresat" or "expiresatutc" => desc ? query.OrderByDescending(u => u.ExpiresAtUtc) : query.OrderBy(u => u.ExpiresAtUtc),
            "isactive" => desc ? query.OrderByDescending(u => u.IsActive) : query.OrderBy(u => u.IsActive),
            "iseditor" => desc ? query.OrderByDescending(u => u.IsEditor) : query.OrderBy(u => u.IsEditor),
            "subsystem" => desc ? query.OrderByDescending(u => u.SubsystemId) : query.OrderBy(u => u.SubsystemId),
            _ => desc ? query.OrderByDescending(u => u.UserName) : query.OrderBy(u => u.UserName)
        };
    }

    private static async Task<IResult> List([AsParameters] ListQuery q, HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Users", ct);
        var managed = await authz.GetManagedSubsystemIdsAsync(ctx.User.UserId(), ct);
        var page = Math.Max(1, q.Page);
        var pageSize = Math.Clamp(q.PageSize, 1, 100);
        var query = ApplySort(ApplyFilters(ScopedUsers(db, managed), q), q.SortBy, q.SortDir);
        var total = await query.CountAsync(ct);
        var items = await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var subsystems = await db.Subsystems.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Title, ct);
        var managerIds = await db.SubsystemManagers.AsNoTracking().Select(x => x.UserId).Distinct().ToListAsync(ct);
        return Results.Ok(new
        {
            items = items.Select(u => new
            {
                u.Id, username = u.UserName, u.DisplayName, u.PhoneNumber, u.ExpiresAtUtc, u.IsActive, u.IsEditor,
                u.SubsystemId, subsystemTitle = subsystems.GetValueOrDefault(u.SubsystemId, ""), accountType = u.AccountType.ToString(),
                isManager = managerIds.Contains(u.Id)
            }),
            total, page, pageSize
        });
    }

    private static async Task<IResult> Export([AsParameters] ListQuery q, HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Users", ct);
        var managed = await authz.GetManagedSubsystemIdsAsync(ctx.User.UserId(), ct);
        var rows = await ApplySort(ApplyFilters(ScopedUsers(db, managed), q), q.SortBy, q.SortDir).Take(5000).ToListAsync(ct);
        var subsystems = await db.Subsystems.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Title, ct);
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("کاربران");
        ws.RightToLeft = true;
        var headers = new[] { "نام کاربری", "نام نمایشی", "شماره همراه", "تاریخ انقضا (UTC)", "وضعیت فعالیت", "ویرایشگر", "زیرسامانه", "نوع حساب" };
        for (var i = 0; i < headers.Length; i++) ws.Cell(1, i + 1).Value = headers[i];
        ws.Row(1).Style.Font.Bold = true;
        var r = 2;
        foreach (var u in rows)
        {
            ws.Cell(r, 1).Value = u.UserName ?? "";
            ws.Cell(r, 2).Value = u.DisplayName;
            ws.Cell(r, 3).Value = u.PhoneNumber ?? "";
            ws.Cell(r, 4).Value = u.ExpiresAtUtc?.ToString("yyyy-MM-dd HH:mm") ?? "";
            ws.Cell(r, 5).Value = u.IsActive ? "فعال" : "غیرفعال";
            ws.Cell(r, 6).Value = u.IsEditor ? "بله" : "خیر";
            ws.Cell(r, 7).Value = subsystems.GetValueOrDefault(u.SubsystemId, "");
            ws.Cell(r, 8).Value = u.AccountType == AccountType.Internal ? "داخلی" : "سازمانی";
            r++;
        }
        ws.Columns().AdjustToContents();
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return Results.File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "users.xlsx");
    }

    private static DomainException ValidationError(Dictionary<string, string[]> errors) =>
        DomainException.BadRequest("پارامتر های ارسالی معتبر نیستند", errors: errors);

    private static DateTime? AsUtc(DateTime? value) => value switch
    {
        null => null,
        { Kind: DateTimeKind.Utc } v => v,
        { Kind: DateTimeKind.Local } v => v.ToUniversalTime(),
        var v => DateTime.SpecifyKind(v!.Value, DateTimeKind.Utc)
    };

    private static async Task<IResult> Create(CreateUserRequest request, HttpContext ctx, UamsDbContext db, AuthorizationService authz, SettingsService settings,
        UserManager<User> userManager, IOrganizationalDirectory directory, AuditLedgerService audit, OutboxService outbox, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Users", ct);
        var actorId = ctx.User.UserId();
        var currentSettings = await settings.GetAsync(ct);
        var errors = new Dictionary<string, string[]>();
        var username = (request.Username ?? "").Trim();
        var displayName = (request.DisplayName ?? "").Trim();
        if (username.Length == 0 || username.Length > 100 || !UsernameRegex().IsMatch(username)) errors["username"] = ["نام کاربری باید با حرف انگلیسی یا رقم شروع شود و فقط شامل حروف انگلیسی، رقم، خط تیره، زیرخط و نقطه باشد"];
        if (displayName.Length == 0) errors["displayName"] = ["نام نمایشی اجباری است"];
        else if (displayName.Length > 200) errors["displayName"] = ["نام نمایشی حداکثر ۲۰۰ نویسه است"];
        var subsystem = await db.Subsystems.FirstOrDefaultAsync(x => x.Id == request.SubsystemId, ct);
        if (subsystem is null) errors["subsystemId"] = ["زیرسامانه انتخابی نامعتبر است"];
        else if (!await authz.CanManageSubsystemAsync(actorId, subsystem.Id, ct)) throw DomainException.Forbidden("این زیرسامانه در حوزه مدیریت شما نیست");

        var accountTypeText = string.IsNullOrWhiteSpace(request.AccountType)
            ? (currentSettings.EnableOrganizationalAccounts ? "Organizational" : "Internal")
            : request.AccountType;
        if (!Enum.TryParse<AccountType>(accountTypeText, true, out var accountType)) errors["accountType"] = ["نوع حساب انتخابی نامعتبر است"];
        if (accountType == AccountType.Organizational && !currentSettings.EnableOrganizationalAccounts)
            errors["accountType"] = ["استفاده از حساب سازمانی برای این سازمان فعال نیست"];
        if (accountType == AccountType.Internal)
        {
            var passwordError = PasswordPolicy.Validate(request.Password, currentSettings.RequireComplexPassword);
            if (passwordError is not null) errors["password"] = [passwordError];
            if (!string.Equals(request.Password, request.ConfirmPassword, StringComparison.Ordinal)) errors["confirmPassword"] = ["تکرار رمز عبور با رمز جدید مطابقت ندارد"];
        }
        string? normalizedPhone = null;
        if (!string.IsNullOrWhiteSpace(request.PhoneNumber))
        {
            if (!MobileNumber.TryNormalize(request.PhoneNumber, out normalizedPhone)) errors["phoneNumber"] = ["شماره همراه معتبر نیست"];
        }
        else if (currentSettings.RequireTwoFactor) errors["phoneNumber"] = ["در صورت فعال بودن ورود دومرحله‌ای، شماره همراه الزامی است"];
        if (errors.Count > 0) throw ValidationError(errors);
        if (username.Equals("admin", StringComparison.OrdinalIgnoreCase) || ReservedUsernames.Contains(username) ||
            await db.Users.AnyAsync(u => u.NormalizedUserName == username.ToUpperInvariant() || (u.IsSystemAccount && u.UserName != null && u.UserName.ToLower() == username.ToLower()), ct))
            throw DomainException.Conflict("نام کاربری تکراری یا رزروشده است", "username_unavailable");

        if (accountType == AccountType.Organizational)
        {
            var lookup = await directory.LookupAsync(username, ct);
            if (lookup.Status == OrganizationalAuthStatus.NotConfigured)
                throw DomainException.Domain("سرویس حساب‌های سازمانی پیکربندی نشده است");
            if (lookup.Status == OrganizationalAuthStatus.Unavailable)
                throw DomainException.Domain("ارتباط با سرویس حساب‌های سازمانی برقرار نشد");
            if (lookup.Status == OrganizationalAuthStatus.NotFound || lookup.Status == OrganizationalAuthStatus.InvalidCredentials || lookup.User is null)
                throw DomainException.Domain("حساب در فهرست سازمان یافت نشد یا معتبر نیست");
            if (lookup.Status == OrganizationalAuthStatus.Disabled || !lookup.User.IsActive)
                throw DomainException.Domain("حساب سازمانی غیرفعال است");
            if (lookup.Status == OrganizationalAuthStatus.Expired || (lookup.User.ExpiresAtUtc is not null && lookup.User.ExpiresAtUtc <= DateTime.UtcNow))
                throw DomainException.Domain("مهلت حساب سازمانی پایان یافته است");
        }

        var expires = AsUtc(request.ExpiresAtUtc);
        var isEditor = subsystem!.RequiresEditor && request.IsEditor;
        var user = new User
        {
            Id = Guid.NewGuid(), UserName = username, NormalizedUserName = username.ToUpperInvariant(), DisplayName = displayName,
            AccountType = accountType, SubsystemId = subsystem.Id, IsEditor = isEditor, IsActive = true, ExpiresAtUtc = expires,
            PhoneNumber = normalizedPhone, PhoneNumberConfirmed = normalizedPhone is not null, LockoutEnabled = false,
            IsSuperAdmin = false, IsSystemAccount = false, CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow, CreatedByUserId = actorId
        };
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        IdentityResult result = accountType == AccountType.Internal
            ? await userManager.CreateAsync(user, request.Password!)
            : await userManager.CreateAsync(user);
        if (!result.Succeeded)
        {
            var duplicate = result.Errors.Any(e => e.Code.Contains("Duplicate", StringComparison.OrdinalIgnoreCase));
            throw duplicate ? DomainException.Conflict("نام کاربری تکراری است", "duplicate_username")
                : DomainException.Domain("ایجاد حساب کاربری ناموفق بود: " + string.Join("؛ ", result.Errors.Select(e => e.Description)));
        }

        var workspaceRequested = false;
        if (isEditor && currentSettings.EnableEditorWorkspace && subsystem.RequiresEditor)
        {
            await outbox.EnqueueAsync("WorkspaceRequested", user.Id.ToString(), new
            {
                userId = user.Id, username = user.UserName, subsystemId = subsystem.Id, subsystemCode = subsystem.Code, requestedAtUtc = DateTime.UtcNow
            }, correlationId: ctx.TraceIdentifier, ct: ct);
            workspaceRequested = true;
        }
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "UserCreated", ActorUserId = actorId, ActorUsername = ctx.User.UserName(),
            SubjectType = "user", SubjectId = user.Id.ToString(), SubjectTitle = user.UserName ?? "",
            Description = $"ایجاد حساب «{user.UserName}» در زیرسامانه «{subsystem.Title}» با نوع {(accountType == AccountType.Internal ? "داخلی" : "سازمانی")}" +
                          (workspaceRequested ? "؛ درخواست ایجاد فضای کاری ویرایشگر در صف یکپارچه‌سازی ثبت شد." : "."),
            DetailsJson = JsonSerializer.Serialize(new { userId = user.Id, subsystemId = subsystem.Id, accountType = accountType.ToString(), isEditor })
        }, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        return Results.Created($"/api/v1/users/{user.Id}", new { user.Id, username = user.UserName, user.DisplayName, workspaceRequested });
    }

    private static async Task<(User User, bool TargetIsManager)> LoadTargetAsync(Guid id, HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct, bool requireScope = true)
    {
        var target = await db.Users.Include(u => u.Subsystem).FirstOrDefaultAsync(u => u.Id == id, ct) ?? throw DomainException.NotFound("کاربر یافت نشد");
        if (requireScope)
        {
            var actorId = ctx.User.UserId();
            if (!await authz.IsSuperAdminAsync(actorId, ct) && !await authz.CanManageSubsystemAsync(actorId, target.SubsystemId, ct))
                throw DomainException.Forbidden("این کاربر در حوزه مدیریت شما نیست");
        }
        return (target, await db.SubsystemManagers.AnyAsync(x => x.UserId == target.Id, ct));
    }

    private static async Task<IResult> GetDetail(Guid id, HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Users", ct);
        var (target, isManager) = await LoadTargetAsync(id, ctx, db, authz, ct);
        var groups = await (from ug in db.UserGroups.AsNoTracking()
                            join g in db.Groups.AsNoTracking() on ug.GroupId equals g.Id
                            where ug.UserId == id
                            select new { g.Id, g.NameFa, g.NameEn, g.SubsystemId }).ToListAsync(ct);
        var roles = await (from ur in db.UserRoles.AsNoTracking()
                           join r in db.Roles.AsNoTracking() on ur.RoleId equals r.Id
                           where ur.UserId == id
                           select new { r.Id, r.NameFa, r.NameEn, r.SubsystemId }).ToListAsync(ct);
        var managedSubsystems = await db.SubsystemManagers.AsNoTracking().Where(x => x.UserId == id).Select(x => x.SubsystemId).ToListAsync(ct);
        var actorIsSuper = await PortalGuard.IsSuperAdminAsync(ctx, db, ct);
        return Results.Ok(new
        {
            target.Id, username = target.UserName, target.DisplayName, target.PhoneNumber, target.ExpiresAtUtc, target.IsActive, target.IsEditor,
            target.SubsystemId, subsystemTitle = target.Subsystem?.Title, accountType = target.AccountType.ToString(),
            isManager, managedSubsystems, groups, roles,
            canEdit = actorIsSuper || !target.IsSuperAdmin && !target.IsSystemAccount && !isManager
        });
    }

    private static async Task<IResult> Update(Guid id, UpdateUserRequest request, HttpContext ctx, UamsDbContext db, AuthorizationService authz, SettingsService settings,
        UserManager<User> userManager, AuditLedgerService audit, SessionService sessions, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Users", ct);
        var actorId = ctx.User.UserId();
        var actorIsSuper = await authz.IsSuperAdminAsync(actorId, ct);
        var (target, isManager) = await LoadTargetAsync(id, ctx, db, authz, ct);
        if (target.IsSystemAccount || target.IsSuperAdmin) throw DomainException.Forbidden("حساب مدیر ارشد از این مسیر قابل ویرایش نیست");
        if (isManager && !actorIsSuper) throw DomainException.Forbidden("ویرایش حساب مدیران فقط در اختیار مدیر ارشد است");
        var currentSettings = await settings.GetAsync(ct);
        var errors = new Dictionary<string, string[]>();
        var displayName = (request.DisplayName ?? "").Trim();
        if (displayName.Length == 0) errors["displayName"] = ["نام نمایشی اجباری است"];
        else if (displayName.Length > 200) errors["displayName"] = ["نام نمایشی حداکثر ۲۰۰ نویسه است"];
        string? normalizedPhone = null;
        if (!string.IsNullOrWhiteSpace(request.PhoneNumber))
        {
            if (!MobileNumber.TryNormalize(request.PhoneNumber, out normalizedPhone)) errors["phoneNumber"] = ["شماره همراه معتبر نیست"];
        }
        else if (currentSettings.RequireTwoFactor) errors["phoneNumber"] = ["در صورت فعال بودن ورود دومرحله‌ای، شماره همراه الزامی است"];
        var newSubsystem = await db.Subsystems.FirstOrDefaultAsync(x => x.Id == request.SubsystemId, ct);
        if (newSubsystem is null) errors["subsystemId"] = ["زیرسامانه انتخابی نامعتبر است"];
        else if (!await authz.CanManageSubsystemAsync(actorId, newSubsystem.Id, ct)) throw DomainException.Forbidden("زیرسامانه مقصد در حوزه مدیریت شما نیست");
        if (errors.Count > 0) throw ValidationError(errors);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var oldActive = target.IsActive;
        var oldEditor = target.IsEditor;
        var oldExpiry = target.ExpiresAtUtc;
        var oldSubsystem = target.SubsystemId;
        var oldDisplay = target.DisplayName;
        var oldPhone = target.PhoneNumber;
        var newExpiry = AsUtc(request.ExpiresAtUtc);
        var newIsEditor = newSubsystem!.RequiresEditor && request.IsEditor;
        target.DisplayName = displayName;
        target.PhoneNumber = normalizedPhone;
        target.PhoneNumberConfirmed = normalizedPhone is not null;
        target.ExpiresAtUtc = newExpiry;
        target.SubsystemId = newSubsystem.Id;
        target.IsEditor = newIsEditor;
        target.IsActive = request.IsActive;
        target.UpdatedAtUtc = DateTime.UtcNow;
        target.UpdatedByUserId = actorId;
        await db.SaveChangesAsync(ct);
        var notices = await sessions.TerminateAllForUserAsync(target.Id, SessionReasons.ProfileModified, ct);
        var logs = new List<(string Type, string Description)>();
        if (oldActive != request.IsActive) logs.Add(("AccountStatusChanged", $"وضعیت فعالیت حساب «{target.UserName}» از «{(oldActive ? "فعال" : "غیرفعال")}» به «{(request.IsActive ? "فعال" : "غیرفعال")}» تغییر کرد."));
        if (oldEditor != newIsEditor) logs.Add(("AccountActivityStatusChanged", $"وضعیت ویرایشگری حساب «{target.UserName}» از «{(oldEditor ? "ویرایشگر" : "غیر ویرایشگر")}» به «{(newIsEditor ? "ویرایشگر" : "غیر ویرایشگر")}» تغییر کرد."));
        if (oldExpiry != newExpiry) logs.Add(("AccountExpiryChanged", $"تاریخ انقضای حساب «{target.UserName}» تغییر کرد."));
        if (oldSubsystem != newSubsystem.Id) logs.Add(("AccountSubsystemChanged", $"زیرسامانه حساب «{target.UserName}» از «{target.Subsystem?.Title}» به «{newSubsystem.Title}» تغییر کرد."));
        if (!string.Equals(oldDisplay, target.DisplayName, StringComparison.Ordinal))
        {
            await audit.AppendChangeAsync(new ChangeLog
            {
                ChangeType = "AccountDisplayNameChanged", ActorUserId = actorId, ActorUsername = ctx.User.UserName(),
                SubjectType = "user", SubjectId = target.Id.ToString(), SubjectTitle = target.UserName ?? "",
                Description = $"نام نمایشی حساب «{target.UserName}» از «{oldDisplay}» به «{target.DisplayName}» تغییر کرد.",
                DetailsJson = JsonSerializer.Serialize(new { oldValue = oldDisplay, newValue = target.DisplayName })
            }, ct);
        }
        if (!string.Equals(oldPhone, normalizedPhone, StringComparison.Ordinal))
        {
            await audit.AppendChangeAsync(new ChangeLog
            {
                ChangeType = "AccountPhoneChanged", ActorUserId = actorId, ActorUsername = ctx.User.UserName(),
                SubjectType = "user", SubjectId = target.Id.ToString(), SubjectTitle = target.UserName ?? "",
                Description = $"شماره همراه حساب «{target.UserName}» تغییر کرد.",
                DetailsJson = JsonSerializer.Serialize(new { oldValue = oldPhone, newValue = normalizedPhone })
            }, ct);
        }
        foreach (var (type, description) in logs)
        {
            await audit.AppendChangeAsync(new ChangeLog
            {
                ChangeType = type, ActorUserId = actorId, ActorUsername = ctx.User.UserName(),
                SubjectType = "user", SubjectId = target.Id.ToString(), SubjectTitle = target.UserName ?? "", Description = description,
                DetailsJson = JsonSerializer.Serialize(new { oldActive, newActive = request.IsActive, oldEditor, newEditor = newIsEditor, oldExpiry, newExpiry, oldSubsystem, newSubsystem = newSubsystem.Id })
            }, ct);
        }
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        await sessions.NotifyAsync(notices);
        return Results.Ok(new { message = "عملیات با موفقیت انجام شد", target.Id });
    }

    private static async Task<IResult> Delete(Guid id, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, SessionService sessions, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Users", ct);
        var actorIsSuper = await authz.IsSuperAdminAsync(ctx.User.UserId(), ct);
        var (target, isManager) = await LoadTargetAsync(id, ctx, db, authz, ct);
        if (target.IsSystemAccount || target.IsSuperAdmin) throw DomainException.Forbidden("حساب مدیر ارشد یا حساب سیستمی قابل حذف نیست");
        if (isManager && !actorIsSuper) throw DomainException.Forbidden("حذف حساب مدیران فقط در اختیار مدیر ارشد است");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var notices = await sessions.TerminateAllForUserAsync(target.Id, SessionReasons.AccountDeleted, ct);
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "UserDeleted", ActorUserId = ctx.User.UserId(), ActorUsername = ctx.User.UserName(),
            SubjectType = "user", SubjectId = target.Id.ToString(), SubjectTitle = target.UserName ?? "",
            Description = $"حساب کاربری «{target.UserName}» با نام نمایشی «{target.DisplayName}» به‌طور برگشت‌ناپذیر حذف شد و همه عضویت‌ها، نقش‌ها و نشست‌های او پایان یافت."
        }, ct);
        db.SubsystemManagers.RemoveRange(await db.SubsystemManagers.Where(x => x.UserId == target.Id).ToListAsync(ct));
        db.Users.Remove(target);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        await sessions.NotifyAsync(notices);
        return Results.NoContent();
    }

    private static async Task<IResult> ResetPassword(Guid id, ResetPasswordRequest request, HttpContext ctx, UamsDbContext db, AuthorizationService authz, SettingsService settings,
        UserManager<User> userManager, AuditLedgerService audit, SessionService sessions, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Users", ct);
        var actorId = ctx.User.UserId();
        var actorIsSuper = await authz.IsSuperAdminAsync(actorId, ct);
        var (target, isManager) = await LoadTargetAsync(id, ctx, db, authz, ct);
        if (isManager && !actorIsSuper) throw DomainException.Forbidden("تغییر رمز حساب مدیران فقط در اختیار مدیر ارشد است");
        if (target.AccountType != AccountType.Internal) throw DomainException.Domain("تغییر رمز داخلی برای حساب سازمانی مجاز نیست");
        var currentSettings = await settings.GetAsync(ct);
        var errors = new Dictionary<string, string[]>();
        var policy = PasswordPolicy.Validate(request.NewPassword, currentSettings.RequireComplexPassword);
        if (policy is not null) errors["newPassword"] = [policy];
        if (!string.Equals(request.NewPassword, request.ConfirmPassword, StringComparison.Ordinal)) errors["confirmPassword"] = ["تکرار رمز عبور با رمز جدید مطابقت ندارد"];
        if (await userManager.CheckPasswordAsync(target, request.NewPassword ?? "")) errors["newPassword"] = ["رمز جدید نباید با رمز قبلی یکسان باشد"];
        if (errors.Count > 0) throw ValidationError(errors);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var remove = await userManager.RemovePasswordAsync(target);
        if (!remove.Succeeded) throw DomainException.Domain("تغییر رمز ناموفق بود");
        var add = await userManager.AddPasswordAsync(target, request.NewPassword!);
        if (!add.Succeeded) throw DomainException.Domain("تغییر رمز ناموفق بود: " + string.Join("؛ ", add.Errors.Select(e => e.Description)));
        target.LockoutEnd = null;
        target.LockoutEnabled = false;
        target.AccessFailedCount = 0;
        target.UpdatedAtUtc = DateTime.UtcNow;
        target.UpdatedByUserId = actorId;
        db.LoginFailures.RemoveRange(await db.LoginFailures.Where(x => x.UserId == target.Id).ToListAsync(ct));
        await db.SaveChangesAsync(ct);
        var notices = await sessions.TerminateAllForUserAsync(target.Id, SessionReasons.PasswordChanged, ct);
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "PasswordChanged", ActorUserId = actorId, ActorUsername = ctx.User.UserName(),
            SubjectType = "user", SubjectId = target.Id.ToString(), SubjectTitle = target.UserName ?? "",
            Description = $"رمز عبور حساب «{target.UserName}» توسط مدیر مجاز تغییر یافت؛ قفل حساب برداشته و همه نشست‌ها خاتمه یافت."
        }, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        await sessions.NotifyAsync(notices);
        return Results.Ok(new { message = "رمز عبور با موفقیت تغییر کرد" });
    }

    private static async Task<IResult> AddGroup(Guid id, AssignGroupRequest request, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Users", ct);
        var actorId = ctx.User.UserId();
        var target = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct) ?? throw DomainException.NotFound("کاربر یافت نشد");
        var group = await db.Groups.Include(g => g.Subsystem).FirstOrDefaultAsync(g => g.Id == request.GroupId, ct) ?? throw DomainException.NotFound("گروه یافت نشد");
        if (!await authz.CanManageSubsystemAsync(actorId, target.SubsystemId, ct) || !await authz.CanManageSubsystemAsync(actorId, group.SubsystemId, ct))
            throw DomainException.Forbidden("برای عضویت در گروه، مدیر باید بر زیرسامانه کاربر و زیرسامانه گروه اختیار داشته باشد");
        if (await db.UserGroups.AnyAsync(x => x.UserId == id && x.GroupId == group.Id, ct))
            return Results.Ok(new { message = "کاربر از قبل عضو این گروه است" });
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.UserGroups.Add(new UserGroup { UserId = id, GroupId = group.Id, CreatedAtUtc = DateTime.UtcNow, CreatedByUserId = actorId });
        await db.SaveChangesAsync(ct);
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "GroupMembershipAdded", ActorUserId = actorId, ActorUsername = ctx.User.UserName(),
            SubjectType = "user", SubjectId = target.Id.ToString(), SubjectTitle = target.UserName ?? "",
            Description = $"کاربر «{target.UserName}» عضو گروه «{group.NameFa}» شد.", DetailsJson = JsonSerializer.Serialize(new { userId = target.Id, groupId = group.Id })
        }, ct);
        await authz.MarkDirtyAsync([target.Id], group.SubsystemId, "GroupMembershipAdded", false, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        return Results.Ok(new { message = "عملیات با موفقیت انجام شد" });
    }

    private static async Task<IResult> RemoveGroup(Guid id, Guid groupId, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Users", ct);
        var actorId = ctx.User.UserId();
        var target = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct) ?? throw DomainException.NotFound("کاربر یافت نشد");
        var group = await db.Groups.Include(g => g.Subsystem).FirstOrDefaultAsync(g => g.Id == groupId, ct) ?? throw DomainException.NotFound("گروه یافت نشد");
        if (!await authz.CanManageSubsystemAsync(actorId, target.SubsystemId, ct) || !await authz.CanManageSubsystemAsync(actorId, group.SubsystemId, ct))
            throw DomainException.Forbidden("برای حذف عضویت گروهی، مدیر باید بر زیرسامانه کاربر و زیرسامانه گروه اختیار داشته باشد");
        var membership = await db.UserGroups.FirstOrDefaultAsync(x => x.UserId == id && x.GroupId == groupId, ct);
        if (membership is null) return Results.Ok(new { message = "عملیات با موفقیت انجام شد" });
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.UserGroups.Remove(membership);
        await db.SaveChangesAsync(ct);
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "GroupMembershipRemoved", ActorUserId = actorId, ActorUsername = ctx.User.UserName(),
            SubjectType = "user", SubjectId = target.Id.ToString(), SubjectTitle = target.UserName ?? "",
            Description = $"عضویت کاربر «{target.UserName}» در گروه «{group.NameFa}» حذف شد.", DetailsJson = JsonSerializer.Serialize(new { userId = target.Id, groupId = group.Id })
        }, ct);
        await authz.MarkDirtyAsync([target.Id], group.SubsystemId, "GroupMembershipRemoved", true, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        return Results.Ok(new { message = "عملیات با موفقیت انجام شد" });
    }

    private static async Task<IResult> AddRole(Guid id, AssignRoleRequest request, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Users", ct);
        var actorId = ctx.User.UserId();
        var target = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct) ?? throw DomainException.NotFound("کاربر یافت نشد");
        var role = await db.Roles.FirstOrDefaultAsync(r => r.Id == request.RoleId, ct) ?? throw DomainException.NotFound("نقش یافت نشد");
        if (!await authz.CanManageSubsystemAsync(actorId, role.SubsystemId, ct)) throw DomainException.Forbidden("مدیریت عضویت‌های این نقش در اختیار مدیر زیرسامانه همان نقش است");
        if (await db.UserRoles.AnyAsync(x => x.UserId == id && x.RoleId == role.Id, ct)) return Results.Ok(new { message = "نقش از قبل به کاربر واگذار شده است" });
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.UserRoles.Add(new UserRole { UserId = id, RoleId = role.Id, CreatedAtUtc = DateTime.UtcNow, CreatedByUserId = actorId });
        await db.SaveChangesAsync(ct);
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "RoleAssigned", ActorUserId = actorId, ActorUsername = ctx.User.UserName(),
            SubjectType = "user", SubjectId = target.Id.ToString(), SubjectTitle = target.UserName ?? "",
            Description = $"نقش «{role.NameFa}» به کاربر «{target.UserName}» واگذار شد.", DetailsJson = JsonSerializer.Serialize(new { userId = target.Id, roleId = role.Id })
        }, ct);
        await authz.MarkDirtyAsync([target.Id], role.SubsystemId, "RoleAssigned", false, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        return Results.Ok(new { message = "عملیات با موفقیت انجام شد" });
    }

    private static async Task<IResult> RemoveRole(Guid id, Guid roleId, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Users", ct);
        var actorId = ctx.User.UserId();
        var target = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct) ?? throw DomainException.NotFound("کاربر یافت نشد");
        var role = await db.Roles.FirstOrDefaultAsync(r => r.Id == roleId, ct) ?? throw DomainException.NotFound("نقش یافت نشد");
        if (!await authz.CanManageSubsystemAsync(actorId, role.SubsystemId, ct)) throw DomainException.Forbidden("مدیریت عضویت‌های این نقش در اختیار مدیر زیرسامانه همان نقش است");
        var assignment = await db.UserRoles.FirstOrDefaultAsync(x => x.UserId == id && x.RoleId == roleId, ct);
        if (assignment is null) return Results.Ok(new { message = "عملیات با موفقیت انجام شد" });
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.UserRoles.Remove(assignment);
        await db.SaveChangesAsync(ct);
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "RoleUnassigned", ActorUserId = actorId, ActorUsername = ctx.User.UserName(),
            SubjectType = "user", SubjectId = target.Id.ToString(), SubjectTitle = target.UserName ?? "",
            Description = $"نقش «{role.NameFa}» از کاربر «{target.UserName}» پس گرفته شد.", DetailsJson = JsonSerializer.Serialize(new { userId = target.Id, roleId = role.Id })
        }, ct);
        await authz.MarkDirtyAsync([target.Id], role.SubsystemId, "RoleUnassigned", true, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        return Results.Ok(new { message = "عملیات با موفقیت انجام شد" });
    }
}
