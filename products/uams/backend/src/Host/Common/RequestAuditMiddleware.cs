using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Uams.Host.Data;
using Uams.Host.Modules.Audit;
using Uams.Host.Modules.Configuration;
using Uams.Host.Modules.Sessions;

namespace Uams.Host.Common;

public sealed class SessionActivityMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, SessionService sessions)
    {
        var path = context.Request.Path;
        if (context.User.Identity?.IsAuthenticated == true &&
            path.StartsWithSegments("/api/v1") &&
            !path.StartsWithSegments("/api/v1/auth") &&
            !path.StartsWithSegments("/api/v1/sessions/presence") &&
            !path.StartsWithSegments("/api/v1/sessions/touch") &&
            !path.StartsWithSegments("/api/v1/dev"))
        {
            if (!await sessions.TouchActivityAsync(context.User.SessionId(), context.RequestAborted))
            {
                await ApiExceptionMiddleware.WriteProblem(context, StatusCodes.Status401Unauthorized, "session_revoked", "پایان نشست کاربری");
                return;
            }
        }
        await next(context);
    }
}

public sealed class ActivityAuditMiddleware(RequestDelegate next, IServiceScopeFactory scopeFactory, ILogger<ActivityAuditMiddleware> logger)
{
    private static readonly string[] ExcludedPrefixes =
    [
        "/api/v1/auth", "/api/v1/sessions/touch", "/api/v1/sessions/presence", "/api/v1/dev",
        "/api/v1/me", "/api/v1/meta", "/api/v1/lookups", "/api/v1/help"
    ];

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch
        {
            throw;
        }
        try
        {
            await LogIfNeededAsync(context);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Activity logging failed for {Path}", context.Request.Path);
        }
    }

    private async Task LogIfNeededAsync(HttpContext context)
    {
        if (context.User.Identity?.IsAuthenticated != true) return;
        var path = context.Request.Path;
        if (!path.StartsWithSegments("/api/v1")) return;
        if (ExcludedPrefixes.Any(p => path.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase))) return;
        if (HttpMethods.IsOptions(context.Request.Method)) return;

        await using var scope = scopeFactory.CreateAsyncScope();
        var settingsService = scope.ServiceProvider.GetRequiredService<SettingsService>();
        var settings = await settingsService.GetAsync();
        if (!settings.EnableUserActivityLogging) return;
        var db = scope.ServiceProvider.GetRequiredService<UamsDbContext>();
        var audit = scope.ServiceProvider.GetRequiredService<AuditLedgerService>();
        var status = context.Response.StatusCode;
        var action = status is 401 or 403 ? "Unauthorized"
            : status is 400 or 422 ? "InvalidRequest"
            : status >= 500 ? "ServerError"
            : HttpMethods.IsGet(context.Request.Method) ? "FormOpened" : "ButtonClicked";
        var segments = path.Value?.Split('/', StringSplitOptions.RemoveEmptyEntries) ?? [];
        var section = segments.Length >= 3 ? segments[2] : "";
        var form = FormName(section);
        var client = ClientInfoParser.From(context);
        var userId = context.User.UserId();
        var subsystemId = context.User.SubsystemId();
        var subsystemTitle = await db.Subsystems.AsNoTracking().Where(x => x.Id == subsystemId).Select(x => x.Title).FirstOrDefaultAsync() ?? "";
        await using var tx = await db.Database.BeginTransactionAsync();
        await audit.AppendActivityAsync(new ActivityLog
        {
            UserId = userId, Username = context.User.UserName(), SubsystemId = subsystemId, SubsystemTitle = subsystemTitle,
            ActionType = action, Form = form, SelectedOption = $"{context.Request.Method} {path}",
            Description = $"درخواست {context.Request.Method} به {path} با وضعیت {status}",
            ComputerName = client.ComputerName, ComputerUser = client.ComputerUser, IpAddress = client.IpAddress,
            OsType = client.OsType, OsVersion = client.OsVersion, TraceId = Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier
        });
        await tx.CommitAsync();
        await audit.FlushCheckpointsAsync();
    }

    private static string FormName(string section) => section.ToLowerInvariant() switch
    {
        "users" => "کاربران",
        "groups" => "گروه‌ها",
        "roles" => "نقش‌ها",
        "activities" => "فعالیت‌ها",
        "access" => "دسترسی‌ها",
        "managers" => "مدیران",
        "sessions" => "نشست‌های فعال",
        "settings" => "تنظیمات",
        "reports" => "گزارش‌ها",
        _ => section
    };
}
