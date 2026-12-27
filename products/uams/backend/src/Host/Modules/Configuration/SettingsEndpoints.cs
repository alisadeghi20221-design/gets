using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Uams.Host.Common;
using Uams.Host.Data;
using Uams.Host.Modules.Audit;
using Uams.Host.Modules.Authorization;
using Uams.Host.Modules.Security;

namespace Uams.Host.Modules.Configuration;

public sealed class SettingsUpdateRequest
{
    public string OrganizationName { get; set; } = "";
    public string? AdminMobile { get; set; }
    public int SessionValidityHours { get; set; }
    public int IdleTimeoutMinutes { get; set; }
    public int OtpValidityMinutes { get; set; }
    public int CaptchaThreshold { get; set; }
    public int LockoutThreshold { get; set; }
    public int OriginWaitMinutes { get; set; }
    public bool RequireComplexPassword { get; set; }
    public bool RequireTwoFactor { get; set; }
    public bool ManualAccessUpdate { get; set; }
    public string SmsSenderNumber { get; set; } = "";
    public string LoginSmsTemplate { get; set; } = "";
    public string AlertSmsTemplate { get; set; } = "";
    public bool EnableOrganizationalAccounts { get; set; }
    public bool EnableEditorWorkspace { get; set; }
    public bool EnableActivityStructureTransfer { get; set; }
    public bool EnableUserActivityLogging { get; set; }
    public bool ShowErrorReports { get; set; }
    public bool UseGenericLoginErrors { get; set; }
    public bool EnableWindowsWorkstationAccountOption { get; set; }
    public string VersionNotes { get; set; } = "";
}

public sealed record IpRangeRequest(string StartIp, string EndIp);

public static class SettingsEndpoints
{
    public static IEndpointRouteBuilder MapSettingsEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/settings").WithTags("Settings");
        g.MapGet("", Get).RequireAuthorization();
        g.MapPut("", Update).RequireAuthorization();
        g.MapPost("/ip-ranges", AddIpRange).RequireAuthorization();
        g.MapDelete("/ip-ranges/{id:guid}", RemoveIpRange).RequireAuthorization();
        return app;
    }

    private static async Task RequireSuperAdmin(HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Settings", ct);
        if (!await PortalGuard.IsSuperAdminAsync(ctx, db, ct)) throw DomainException.Forbidden("مشاهده و تغییر تنظیمات فقط در اختیار مدیر ارشد است");
    }

    private static async Task<IResult> Get(HttpContext ctx, UamsDbContext db, AuthorizationService authz, SettingsService settings, CancellationToken ct)
    {
        await RequireSuperAdmin(ctx, db, authz, ct);
        var s = await settings.GetAsync(ct);
        var ranges = await db.AllowedIpRanges.AsNoTracking().OrderBy(x => x.CreatedAtUtc).ToListAsync(ct);
        return Results.Ok(new { settings = s, allowedIpRanges = ranges });
    }

    private static async Task<IResult> Update(SettingsUpdateRequest request, HttpContext ctx, UamsDbContext db, AuthorizationService authz, SettingsService settings, AuditLedgerService audit, CancellationToken ct)
    {
        await RequireSuperAdmin(ctx, db, authz, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var s = await settings.GetTrackedAsync(ct);
        if (s is null)
        {
            s = new OrganizationSettings();
            db.OrganizationSettings.Add(s);
            await db.SaveChangesAsync(ct);
        }
        var before = JsonSerializer.Serialize(s);
        if (!string.IsNullOrWhiteSpace(request.AdminMobile) && !MobileNumber.TryNormalize(request.AdminMobile, out _))
            throw DomainException.BadRequest("پارامتر های ارسالی معتبر نیستند", errors: new Dictionary<string, string[]> { ["adminMobile"] = ["شماره همراه معتبر نیست"] });
        if (!string.IsNullOrWhiteSpace(request.AdminMobile)) request.AdminMobile = NormalizePhone(request.AdminMobile);
        s.OrganizationName = (request.OrganizationName ?? "").Trim();
        s.AdminMobile = string.IsNullOrWhiteSpace(request.AdminMobile) ? null : request.AdminMobile;
        s.SessionValidityHours = request.SessionValidityHours;
        s.IdleTimeoutMinutes = request.IdleTimeoutMinutes;
        s.OtpValidityMinutes = request.OtpValidityMinutes;
        s.CaptchaThreshold = request.CaptchaThreshold;
        s.LockoutThreshold = request.LockoutThreshold;
        s.OriginWaitMinutes = request.OriginWaitMinutes;
        s.RequireComplexPassword = request.RequireComplexPassword;
        s.RequireTwoFactor = request.RequireTwoFactor;
        s.ManualAccessUpdate = request.ManualAccessUpdate;
        s.SmsSenderNumber = (request.SmsSenderNumber ?? "").Trim();
        s.LoginSmsTemplate = (request.LoginSmsTemplate ?? "").Trim();
        s.AlertSmsTemplate = (request.AlertSmsTemplate ?? "").Trim();
        s.EnableOrganizationalAccounts = request.EnableOrganizationalAccounts;
        s.EnableEditorWorkspace = request.EnableEditorWorkspace;
        s.EnableActivityStructureTransfer = request.EnableActivityStructureTransfer;
        s.EnableUserActivityLogging = request.EnableUserActivityLogging;
        s.ShowErrorReports = request.ShowErrorReports;
        s.UseGenericLoginErrors = request.UseGenericLoginErrors;
        s.EnableWindowsWorkstationAccountOption = request.EnableWindowsWorkstationAccountOption;
        s.VersionNotes = (request.VersionNotes ?? "").Trim();
        s.UpdatedAtUtc = DateTime.UtcNow;
        s.UpdatedByUserId = ctx.User.UserId();
        var errors = SettingsService.Validate(s);
        if (request.RequireTwoFactor)
        {
            var missing = await db.Users.AsNoTracking().CountAsync(u => !u.IsSuperAdmin && !u.IsSystemAccount && u.IsActive && (u.AccountType == Modules.Identity.AccountType.Internal) && (u.PhoneNumber == null || u.PhoneNumber == ""), ct);
            if (missing > 0) errors["requireTwoFactor"] = [$"شماره همراه {missing} کاربر فعال ثبت نشده است؛ ابتدا شماره همراه کاربران را تکمیل کنید"];
        }
        if (errors.Count > 0) throw DomainException.BadRequest("پارامتر های ارسالی معتبر نیستند", errors: errors);
        await db.SaveChangesAsync(ct);
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "SettingsUpdated", ActorUserId = ctx.User.UserId(), ActorUsername = ctx.User.UserName(),
            SubjectType = "settings", SubjectTitle = "تنظیمات سازمان",
            Description = "تنظیمات سازمان و سیاست‌های امنیتی توسط مدیر ارشد ذخیره شد.",
            DetailsJson = JsonSerializer.Serialize(new { before = JsonDocument.Parse(before).RootElement, after = JsonDocument.Parse(JsonSerializer.Serialize(s)).RootElement })
        }, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        return Results.Ok(new { message = "تنظیمات ثبت شد", settings = s });
    }

    private static string NormalizePhone(string input)
    {
        MobileNumber.TryNormalize(input, out var normalized);
        return normalized;
    }

    private static async Task<IResult> AddIpRange(IpRangeRequest request, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        await RequireSuperAdmin(ctx, db, authz, ct);
        if (!IPAddress.TryParse(request.StartIp, out var start) || !IPAddress.TryParse(request.EndIp, out var end))
            throw DomainException.BadRequest("ابتدای بازه باید نشانی شبکه معتبر باشد", errors: new Dictionary<string, string[]> { ["startIp"] = ["ابتدا و انتهای بازه باید نشانی شبکه معتبر باشند"] });
        if (start.IsIPv4MappedToIPv6) start = start.MapToIPv4();
        if (end.IsIPv4MappedToIPv6) end = end.MapToIPv4();
        if (start.AddressFamily != end.AddressFamily) throw DomainException.BadRequest("ابتدا و انتهای بازه باید از یک خانواده نشانی باشند");
        if (Compare(start, end) > 0) throw DomainException.BadRequest("شروع بازه نباید از پایان آن بزرگ‌تر باشد");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var range = new AllowedIpRange { Id = Guid.NewGuid(), StartIp = start.ToString(), EndIp = end.ToString(), CreatedAtUtc = DateTime.UtcNow };
        db.AllowedIpRanges.Add(range);
        await db.SaveChangesAsync(ct);
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "IpRangeAdded", ActorUserId = ctx.User.UserId(), ActorUsername = ctx.User.UserName(),
            SubjectType = "settings", SubjectId = range.Id.ToString(), SubjectTitle = "بازه مجاز ورود",
            Description = $"بازه نشانی مجاز ورود از {range.StartIp} تا {range.EndIp} تعریف شد."
        }, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        return Results.Ok(new { range, message = "تنظیمات ثبت شد" });
    }

    private static async Task<IResult> RemoveIpRange(Guid id, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        await RequireSuperAdmin(ctx, db, authz, ct);
        var range = await db.AllowedIpRanges.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (range is null) return Results.Ok(new { message = "تنظیمات ثبت شد" });
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.AllowedIpRanges.Remove(range);
        await db.SaveChangesAsync(ct);
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "IpRangeRemoved", ActorUserId = ctx.User.UserId(), ActorUsername = ctx.User.UserName(),
            SubjectType = "settings", SubjectId = id.ToString(), SubjectTitle = "بازه مجاز ورود",
            Description = $"بازه نشانی مجاز ورود از {range.StartIp} تا {range.EndIp} حذف شد."
        }, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        return Results.Ok(new { message = "تنظیمات ثبت شد" });
    }

    private static int Compare(IPAddress a, IPAddress b)
    {
        var x = a.GetAddressBytes(); var y = b.GetAddressBytes();
        for (var i = 0; i < x.Length; i++)
        {
            if (x[i] < y[i]) return -1;
            if (x[i] > y[i]) return 1;
        }
        return 0;
    }
}
