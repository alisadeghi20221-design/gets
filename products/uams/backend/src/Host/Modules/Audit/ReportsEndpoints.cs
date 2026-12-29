using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Uams.Host.Common;
using Uams.Host.Data;
using Uams.Host.Modules.Authorization;
using Uams.Host.Modules.Configuration;
using Uams.Host.Modules.Sessions;

namespace Uams.Host.Modules.Audit;

public static class ReportsEndpoints
{
    public static IEndpointRouteBuilder MapReportsEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/reports").WithTags("Reports");
        g.MapGet("/login", LoginReport).RequireAuthorization();
        g.MapGet("/activity", ActivityReport).RequireAuthorization();
        g.MapGet("/changes", ChangesReport).RequireAuthorization();
        g.MapGet("/errors", ErrorsReport).RequireAuthorization();
        g.MapGet("/integrity/{ledger}", Integrity).RequireAuthorization();
        return app;
    }

    private sealed record ReportQuery(string? StartDate, string? EndDate, string? Search, string? Username, Guid? SubsystemId, string? Result, string? ExitType, string? ActionType, string? ChangeType, string? Form, string? Section, int Page = 1, int PageSize = 20, string? SortBy = "occurredAt", string? SortDir = "desc");

    private sealed record ResolvedRange(DateTime StartUtc, DateTime EndExclusiveUtc, DateOnly StartDate, DateOnly EndDate);

    private static ResolvedRange ResolveRange(ReportQuery q, IConfiguration configuration)
    {
        var tzId = configuration["Organization:TimeZone"] ?? "Asia/Tehran";
        var tz = TimeZoneInfo.FindSystemTimeZoneById(tzId);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz));
        var end = today;
        var start = today.AddDays(-6);
        if (!string.IsNullOrWhiteSpace(q.EndDate) && DateOnly.TryParseExact(q.EndDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedEnd))
            end = parsedEnd;
        if (!string.IsNullOrWhiteSpace(q.StartDate) && DateOnly.TryParseExact(q.StartDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedStart))
            start = parsedStart;
        if (end < start) throw DomainException.BadRequest("تاریخ پایان نباید قبل از تاریخ شروع باشد");
        if (end.DayNumber - start.DayNumber > 9) throw DomainException.BadRequest("حداکثر بازه هر گزارش ده روز است؛ برای دوره‌های طولانی‌تر چند بازه جداگانه انتخاب کنید");
        static DateTime LocalMidnightUtc(DateOnly date, TimeZoneInfo zone)
        {
            var local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
            if (zone.IsInvalidTime(local)) local = local.AddHours(1);
            return TimeZoneInfo.ConvertTimeToUtc(local, zone);
        }
        return new ResolvedRange(LocalMidnightUtc(start, tz), LocalMidnightUtc(end.AddDays(1), tz), start, end);
    }

    private static async Task<bool> HasAdvancedAsync(HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        if (await PortalGuard.IsSuperAdminAsync(ctx, db, ct)) return true;
        try { return await authz.CanAsync(ctx.User.UserId(), ctx.User.SubsystemId(), "AdvancedReports", ct); }
        catch (Exception) { return false; }
    }

    private static async Task RequireAdvancedAsync(HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "AdvancedReports", ct);
        if (!await HasAdvancedAsync(ctx, db, authz, ct)) throw DomainException.Forbidden("این گزارش نیازمند مجوز گزارش‌های پیشرفته است");
    }

    private static string FailureReasonText(string? code) => code switch
    {
        "InvalidCredentials" => "نام کاربری یا رمز عبور نادرست",
        "InvalidCaptcha" => "کد تصویری نامعتبر",
        "AccountLocked" => "قفل حساب",
        "AccountDisabled" => "حساب غیرفعال",
        "AccountExpired" => "انقضای حساب",
        "OriginBlocked" => "محدودیت موقت مبدأ",
        "OriginNotAllowed" => "مبدأ شبکه غیرمجاز",
        "NoSubsystemPermission" => "نبود مجوز ورود به زیرسامانه",
        "MissingMobile" => "عدم ثبت شماره همراه برای ورود دومرحله‌ای",
        "InvalidOtp" => "کد پیامکی نامعتبر",
        "InvalidLoginType" => "ورود از نوع نادرست حساب",
        "OtpExpired" => "انقضای کد پیامکی",
        "OrganizationalDirectoryUnavailable" => "عدم دسترسی به سامانه حساب سازمانی",
        "OrgAccountDisabled" => "حساب سازمانی غیرفعال",
        "OrgAccountExpired" => "حساب سازمانی منقضی",
        "OrgAccountNotFound" => "حساب سازمانی یافت نشد",
        _ => code ?? ""
    };

    public static string ChangeTypeText(string code) => code switch
    {
        "UserCreated" => "ایجاد حساب کاربری",
        "UserDeleted" => "حذف حساب کاربری",
        "AccountStatusChanged" => "تغییر وضعیت فعالیت حساب",
        "AccountActivityStatusChanged" => "تغییر وضعیت فعالیت حساب (ویرایشگری)",
        "AccountExpiryChanged" => "تغییر تاریخ انقضای حساب",
        "AccountSubsystemChanged" => "تغییر زیرسامانه حساب",
        "AccountDisplayNameChanged" => "تغییر نام نمایشی حساب",
        "AccountPhoneChanged" => "تغییر شماره همراه حساب",
        "PasswordChanged" => "تغییر رمز عبور",
        "AccountLocked" => "قفل حساب کاربری",
        "OriginRestricted" => "محدود شدن مبدأ ورود",
        "GroupCreated" => "ایجاد گروه",
        "GroupUpdated" => "ویرایش گروه",
        "GroupDeleted" => "حذف گروه",
        "RoleCreated" => "ایجاد نقش",
        "RoleUpdated" => "ویرایش نقش",
        "RoleDeleted" => "حذف نقش",
        "GroupMembershipAdded" => "افزودن عضویت گروهی",
        "GroupMembershipRemoved" => "حذف عضویت گروهی",
        "RoleAssigned" => "واگذاری نقش به کاربر",
        "RoleUnassigned" => "پس گرفتن نقش از کاربر",
        "GroupRoleAssigned" => "واگذاری نقش به گروه",
        "GroupRoleRemoved" => "پس گرفتن نقش از گروه",
        "PermissionGranted" => "اعطای مجوز فعالیت به کاربر",
        "PermissionRevoked" => "لغو مجوز فعالیت از کاربر",
        "GroupPermissionGranted" => "اعطای مجوز فعالیت به گروه",
        "GroupPermissionRevoked" => "لغو مجوز فعالیت از گروه",
        "RolePermissionGranted" => "افزودن نقش به فعالیت",
        "RolePermissionRemoved" => "جدا کردن نقش از فعالیت",
        "ManagerAssigned" => "تعیین مدیر زیرسامانه",
        "ManagerRemoved" => "لغو سمت مدیریتی",
        "SettingsUpdated" => "تغییر تنظیمات سازمان",
        "IpRangeAdded" => "افزودن بازه مجاز ورود",
        "IpRangeRemoved" => "حذف بازه مجاز ورود",
        "AccessRefreshed" => "به‌روزرسانی دسترسی کاربران",
        _ => code
    };

    private static string ActionTypeText(string code) => code switch
    {
        "FormOpened" => "باز شدن فرم",
        "ButtonClicked" => "انتخاب دکمه",
        "InvalidRequest" => "درخواست نامعتبر",
        "Unauthorized" => "عدم دسترسی",
        "ServerError" => "خطای سرور",
        _ => code
    };

    private static async Task<IResult> LoginReport([AsParameters] ReportQuery q, HttpContext ctx, UamsDbContext db, AuthorizationService authz, IConfiguration configuration, CancellationToken ct)
    {
        var advanced = await HasAdvancedAsync(ctx, db, authz, ct);
        var actorId = ctx.User.UserId();
        var range = ResolveRange(q, configuration);
        var query = db.LoginLogs.AsNoTracking().Where(x => x.EntryType == "Login" && x.OccurredAtUtc >= range.StartUtc && x.OccurredAtUtc < range.EndExclusiveUtc);
        if (!advanced) query = query.Where(x => x.UserId == actorId);
        if (!string.IsNullOrWhiteSpace(q.Username)) { var t = q.Username.Trim(); query = query.Where(x => x.Username.Contains(t)); }
        if (!string.IsNullOrWhiteSpace(q.Search)) { var t = q.Search.Trim(); query = query.Where(x => x.Username.Contains(t) || x.SubsystemTitle.Contains(t) || (x.IpAddress != null && x.IpAddress.Contains(t))); }
        if (q.SubsystemId is not null) query = query.Where(x => x.SubsystemId == q.SubsystemId);
        if (!string.IsNullOrWhiteSpace(q.Result)) query = query.Where(x => x.Result == q.Result);
        var logins = await query.OrderByDescending(x => x.OccurredAtUtc).ToListAsync(ct);
        var sessionIds = logins.Where(x => x.SessionId is not null).Select(x => x.SessionId!.Value).Distinct().ToList();
        var logouts = await db.LoginLogs.AsNoTracking().Where(x => x.EntryType == "Logout" && x.SessionId != null && sessionIds.Contains(x.SessionId.Value))
            .GroupBy(x => x.SessionId).Select(g => g.OrderByDescending(x => x.Id).First()).ToDictionaryAsync(x => x.SessionId!.Value, ct);
        var rows = logins.Select(x =>
        {
            logouts.TryGetValue(x.SessionId ?? Guid.Empty, out var logout);
            return new
            {
                x.Id, x.SessionId, x.UserId, username = x.Username, x.SubsystemId, subsystemTitle = x.SubsystemTitle,
                loginAtUtc = x.OccurredAtUtc, result = x.Result, resultText = x.Result switch { "Success" => "ورود موفق", "Relogin" => "ورود مجدد", _ => "تلاش ناموفق" },
                x.FailureReason, failureReasonText = FailureReasonText(x.FailureReason),
                logoutAtUtc = logout?.OccurredAtUtc, exitType = logout?.ExitType, exitTypeText = logout?.ExitType,
                exitReason = logout?.ExitReason, exitReasonText = SessionReasons.Persian(logout?.ExitReason),
                computerName = x.ComputerName, computerUser = x.ComputerUser, ipAddress = x.IpAddress, osType = x.OsType, osVersion = x.OsVersion
            };
        }).ToList();
        if (!string.IsNullOrWhiteSpace(q.ExitType)) rows = rows.Where(x => x.exitType == q.ExitType).ToList();
        var desc = string.Equals(q.SortDir, "desc", StringComparison.OrdinalIgnoreCase);
        rows = (q.SortBy?.ToLowerInvariant()) switch
        {
            "username" => (desc ? rows.OrderByDescending(x => x.username) : rows.OrderBy(x => x.username)).ToList(),
            "subsystem" => (desc ? rows.OrderByDescending(x => x.subsystemTitle) : rows.OrderBy(x => x.subsystemTitle)).ToList(),
            "result" => (desc ? rows.OrderByDescending(x => x.result) : rows.OrderBy(x => x.result)).ToList(),
            _ => (desc ? rows.OrderByDescending(x => x.loginAtUtc) : rows.OrderBy(x => x.loginAtUtc)).ToList()
        };
        var page = Math.Max(1, q.Page); var size = Math.Clamp(q.PageSize, 1, 100);
        return Results.Ok(new { items = rows.Skip((page - 1) * size).Take(size), total = rows.Count, page, pageSize = size, isPersonalOnly = !advanced,
            startDate = range.StartDate.ToString("yyyy-MM-dd"), endDate = range.EndDate.ToString("yyyy-MM-dd") });
    }

    private static async Task<IResult> ActivityReport([AsParameters] ReportQuery q, HttpContext ctx, UamsDbContext db, AuthorizationService authz, SettingsService settings, IConfiguration configuration, CancellationToken ct)
    {
        await RequireAdvancedAsync(ctx, db, authz, ct);
        if (!(await settings.GetAsync(ct)).EnableUserActivityLogging) throw DomainException.Forbidden("ثبت فعالیت کاربران برای این سازمان فعال نیست");
        var range = ResolveRange(q, configuration);
        var query = db.ActivityLogs.AsNoTracking().Where(x => x.OccurredAtUtc >= range.StartUtc && x.OccurredAtUtc < range.EndExclusiveUtc);
        if (!string.IsNullOrWhiteSpace(q.Username)) { var t = q.Username.Trim(); query = query.Where(x => x.Username.Contains(t)); }
        if (!string.IsNullOrWhiteSpace(q.ActionType)) query = query.Where(x => x.ActionType == q.ActionType);
        if (!string.IsNullOrWhiteSpace(q.Form)) { var t = q.Form.Trim(); query = query.Where(x => x.Form.Contains(t)); }
        if (!string.IsNullOrWhiteSpace(q.Search)) { var t = q.Search.Trim(); query = query.Where(x => x.Description.Contains(t) || x.Username.Contains(t) || x.Form.Contains(t)); }
        if (q.SubsystemId is not null) query = query.Where(x => x.SubsystemId == q.SubsystemId);
        var desc = string.Equals(q.SortDir, "desc", StringComparison.OrdinalIgnoreCase);
        query = (q.SortBy?.ToLowerInvariant()) switch
        {
            "username" => desc ? query.OrderByDescending(x => x.Username) : query.OrderBy(x => x.Username),
            "actiontype" => desc ? query.OrderByDescending(x => x.ActionType) : query.OrderBy(x => x.ActionType),
            _ => desc ? query.OrderByDescending(x => x.OccurredAtUtc) : query.OrderBy(x => x.OccurredAtUtc)
        };
        var page = Math.Max(1, q.Page); var size = Math.Clamp(q.PageSize, 1, 100);
        var total = await query.CountAsync(ct);
        var rows = await query.Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return Results.Ok(new
        {
            items = rows.Select(x => new
            {
                x.Id, x.OccurredAtUtc, actionType = x.ActionType, actionTypeText = ActionTypeText(x.ActionType), x.Form, x.SelectedOption,
                x.Description, x.Username, x.SubsystemId, subsystemTitle = x.SubsystemTitle, x.ComputerName, x.ComputerUser,
                x.IpAddress, x.OsType, x.OsVersion, x.TraceId
            }), total, page, pageSize = size
        });
    }

    private static async Task<IResult> ChangesReport([AsParameters] ReportQuery q, HttpContext ctx, UamsDbContext db, AuthorizationService authz, IConfiguration configuration, CancellationToken ct)
    {
        await RequireAdvancedAsync(ctx, db, authz, ct);
        var range = ResolveRange(q, configuration);
        var query = db.ChangeLogs.AsNoTracking().Where(x => x.OccurredAtUtc >= range.StartUtc && x.OccurredAtUtc < range.EndExclusiveUtc);
        if (!string.IsNullOrWhiteSpace(q.Username)) { var t = q.Username.Trim(); query = query.Where(x => x.ActorUsername.Contains(t) || x.SubjectTitle.Contains(t)); }
        if (!string.IsNullOrWhiteSpace(q.ChangeType)) query = query.Where(x => x.ChangeType == q.ChangeType);
        if (!string.IsNullOrWhiteSpace(q.Search)) { var t = q.Search.Trim(); query = query.Where(x => x.Description.Contains(t) || x.SubjectTitle.Contains(t) || x.ActorUsername.Contains(t)); }
        var desc = string.Equals(q.SortDir, "desc", StringComparison.OrdinalIgnoreCase);
        query = (q.SortBy?.ToLowerInvariant()) switch
        {
            "actor" => desc ? query.OrderByDescending(x => x.ActorUsername) : query.OrderBy(x => x.ActorUsername),
            "changetype" => desc ? query.OrderByDescending(x => x.ChangeType) : query.OrderBy(x => x.ChangeType),
            _ => desc ? query.OrderByDescending(x => x.OccurredAtUtc) : query.OrderBy(x => x.OccurredAtUtc)
        };
        var page = Math.Max(1, q.Page); var size = Math.Clamp(q.PageSize, 1, 100);
        var total = await query.CountAsync(ct);
        var rows = await query.Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return Results.Ok(new
        {
            items = rows.Select(x => new
            {
                x.Id, x.OccurredAtUtc, x.ChangeType, changeTypeText = ChangeTypeText(x.ChangeType), x.ActorUsername,
                x.SubjectType, x.SubjectId, x.SubjectTitle, x.Description
            }), total, page, pageSize = size
        });
    }

    private static async Task<IResult> ErrorsReport([AsParameters] ReportQuery q, HttpContext ctx, UamsDbContext db, AuthorizationService authz, SettingsService settings, IConfiguration configuration, CancellationToken ct)
    {
        await RequireAdvancedAsync(ctx, db, authz, ct);
        if (!(await settings.GetAsync(ct)).ShowErrorReports) throw DomainException.Forbidden("نمایش گزارش خطاهای سامانه برای این سازمان فعال نیست");
        var range = ResolveRange(q, configuration);
        var query = db.SystemErrors.AsNoTracking().Where(x => x.OccurredAtUtc >= range.StartUtc && x.OccurredAtUtc < range.EndExclusiveUtc);
        if (!string.IsNullOrWhiteSpace(q.Search)) { var t = q.Search.Trim(); query = query.Where(x => x.ErrorDescription.Contains(t) || x.TraceId.Contains(t) || x.Section.Contains(t)); }
        if (!string.IsNullOrWhiteSpace(q.Section)) { var t = q.Section.Trim(); query = query.Where(x => x.Section.Contains(t)); }
        var page = Math.Max(1, q.Page); var size = Math.Clamp(q.PageSize, 1, 100);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.OccurredAtUtc).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return Results.Ok(new
        {
            items = rows.Select(x => new { x.Id, x.OccurredAtUtc, x.TraceId, x.ComputerName, x.ComputerUser, x.Username, x.SubsystemTitle, x.Section, x.ErrorDescription }),
            total, page, pageSize = size
        });
    }

    private static async Task<IResult> Integrity(string ledger, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        var normalized = ledger.ToLowerInvariant();
        if (normalized is not ("login" or "activity" or "change")) throw DomainException.BadRequest("نوع گزارش برای بررسی صحت معتبر نیست");
        if (normalized == "login")
        {
            // Every authenticated panel user may verify the integrity of the login report; advanced reports cover other ledgers.
        }
        else
        {
            await RequireAdvancedAsync(ctx, db, authz, ct);
        }
        var result = await audit.VerifyAsync(normalized, ct);
        return Results.Ok(result);
    }
}
