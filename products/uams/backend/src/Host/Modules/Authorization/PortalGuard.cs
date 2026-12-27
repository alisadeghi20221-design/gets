using Microsoft.EntityFrameworkCore;
using Uams.Host.Common;
using Uams.Host.Data;

namespace Uams.Host.Modules.Authorization;

public static class PortalGuard
{
    public static async Task<Guid> UamsSubsystemIdAsync(UamsDbContext db, CancellationToken ct = default) =>
        await db.Subsystems.AsNoTracking().Where(x => x.NormalizedCode == "uams").Select(x => x.Id).FirstAsync(ct);

    public static async Task RequireAsync(HttpContext ctx, UamsDbContext db, AuthorizationService authz, string activityCode, CancellationToken ct = default)
    {
        var userId = ctx.User.UserId();
        var subsystemId = await UamsSubsystemIdAsync(db, ct);
        await authz.RequireAsync(userId, subsystemId, activityCode, ct);
    }

    public static async Task<bool> IsSuperAdminAsync(HttpContext ctx, UamsDbContext db, CancellationToken ct = default) =>
        await db.Users.AsNoTracking().AnyAsync(x => x.Id == ctx.User.UserId() && x.IsSuperAdmin, ct);
}

public sealed class PortalSubsystemMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (context.User.Identity?.IsAuthenticated == true &&
            context.Request.Path.StartsWithSegments("/api/v1") &&
            !context.Request.Path.StartsWithSegments("/api/v1/auth") &&
            !context.Request.Path.StartsWithSegments("/api/v1/dev") &&
            !context.Request.Path.StartsWithSegments("/api/v1/me") &&
            !context.Request.Path.StartsWithSegments("/api/v1/sessions/validate") &&
            !context.Request.Path.StartsWithSegments("/api/v1/sessions/touch") &&
            !context.Request.Path.StartsWithSegments("/api/v1/sessions/presence") &&
            !context.Request.Path.StartsWithSegments("/api/v1/sessions/validate") &&
            !context.Request.Path.StartsWithSegments("/api/v1/access/check-batch") &&
            context.User.FindFirst("subsystem")?.Value != "UAMS")
        {
            await ApiExceptionMiddleware.WriteProblem(context, StatusCodes.Status403Forbidden, "portal_session_required", "این نشست متعلق به پنل مدیریت UAMS نیست");
            return;
        }
        await next(context);
    }
}
