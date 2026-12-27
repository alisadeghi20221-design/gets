using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Validation.AspNetCore;
using Uams.Host.Common;
using Uams.Host.Data;
using Uams.Host.Modules.Audit;
using Uams.Host.Modules.Sessions;

namespace Uams.Host.Modules.Authorization;

public sealed record AccessCheckBatchRequest(string[] Activities, string? ResourceType);
public sealed record AccessCheckUsersRequest(Guid[] UserIds, string[] Activities, Guid? SubsystemId);
public sealed record AccessRefreshRequest(Guid[]? SubsystemIds);

public static class AccessEndpoints
{
    public static IEndpointRouteBuilder MapAccessEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/access").WithTags("Authorization");
        g.MapPost("/check-batch", CheckBatch);
        g.MapPost("/check-users", CheckUsers).RequireAuthorization();
        g.MapGet("/tree", Tree).RequireAuthorization();
        g.MapPost("/refresh", Refresh).RequireAuthorization();
        return app;
    }

    private static async Task<IResult> CheckBatch(AccessCheckBatchRequest request, HttpContext ctx, UamsDbContext db, AuthorizationService authz, SessionService sessions, CancellationToken ct)
    {
        if (request.Activities is null || request.Activities.Length == 0) throw DomainException.BadRequest("فهرست فعالیت‌ها الزامی است");
        if (request.Activities.Length > 200) throw DomainException.BadRequest("حداکثر ۲۰۰ فعالیت در هر بررسی مجاز است");
        Guid userId; Guid subsystemId;
        var bearer = ctx.Request.Headers.Authorization.ToString();
        if (bearer.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            var auth = await ctx.AuthenticateAsync(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
            if (auth.Principal is null || !auth.Succeeded) throw DomainException.Unauthorized("خطای احراز هویت");
            var sidText = auth.Principal.FindFirst("sid")?.Value;
            if (!Guid.TryParse(sidText, out var sid)) throw DomainException.Forbidden("توکن بدون نشست کاربر برای بررسی دسترسی مجاز نیست");
            var validation = await sessions.ValidateAsync(sid, false, ct);
            if (!validation.Valid || validation.Session is null) throw DomainException.Unauthorized("پایان نشست کاربری");
            userId = validation.Session.UserId;
            var subsystemCode = auth.Principal.FindFirst("subsystem")?.Value;
            if (string.IsNullOrWhiteSpace(subsystemCode)) throw DomainException.Forbidden("زیرسامانه توکن مشخص نیست");
            var subsystem = await db.Subsystems.AsNoTracking().FirstOrDefaultAsync(x => x.NormalizedCode == subsystemCode.ToLowerInvariant(), ct);
            if (subsystem is null) throw DomainException.Forbidden("زیرسامانه توکن معتبر نیست");
            subsystemId = subsystem.Id;
        }
        else
        {
            if (ctx.User.Identity?.IsAuthenticated != true) throw DomainException.Unauthorized("خطای احراز هویت");
            userId = ctx.User.UserId(); subsystemId = ctx.User.SubsystemId();
        }
        var result = await authz.CheckBatchAsync(userId, subsystemId, request.Activities, ct);
        return Results.Ok(new
        {
            accessVersion = result.AccessVersion,
            decisions = result.Decisions.Select(d => new { activity = d.Activity, title = d.Title, d.HasPermission, d.IsActivityEnabled, d.IsMenuVisible, d.CanExecute })
        });
    }

    private static async Task<IResult> CheckUsers(AccessCheckUsersRequest request, HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        if (request.UserIds is null || request.UserIds.Length == 0 || request.Activities is null || request.Activities.Length == 0)
            throw DomainException.BadRequest("فهرست کاربران و فعالیت‌ها الزامی است");
        if (request.UserIds.Length > 100) throw DomainException.BadRequest("حداکثر ۱۰۰ کاربر در هر بررسی مجاز است");
        var actorId = ctx.User.UserId();
        var actorIsSuper = await authz.IsSuperAdminAsync(actorId, ct);
        var managed = await authz.GetManagedSubsystemIdsAsync(actorId, ct);
        var ids = request.UserIds.Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToListAsync(ct);
        if (users.Count != ids.Count) throw DomainException.NotFound("یکی از کاربران یافت نشد");
        var rows = new List<object>();
        foreach (var user in users)
        {
            var subsystemId = request.SubsystemId ?? user.SubsystemId;
            if (!actorIsSuper && !managed.Contains(subsystemId))
                throw DomainException.Forbidden("بررسی دسترسی کاربر انتخاب‌شده در حوزه مدیریت شما نیست");
            var result = await authz.CheckBatchAsync(user.Id, subsystemId, request.Activities, ct);
            foreach (var d in result.Decisions)
                rows.Add(new { userId = user.Id, username = user.UserName, displayName = user.DisplayName, subsystemId, accessVersion = result.AccessVersion,
                    activity = d.Activity, title = d.Title, d.HasPermission, d.IsActivityEnabled, d.IsMenuVisible, d.CanExecute, d.IsDenied });
        }
        return Results.Ok(new { results = rows });
    }

    private static async Task<IResult> Tree(string subjectType, Guid subjectId, HttpContext ctx, AuthorizationService authz, CancellationToken ct)
    {
        var items = await authz.GetSubjectTreeAsync(subjectType, subjectId, ctx.User.UserId(), ct);
        return Results.Ok(new { subjectType, subjectId, items });
    }

    private static async Task<IResult> Refresh(AccessRefreshRequest? request, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        var actorId = ctx.User.UserId();
        var actorIsSuper = await authz.IsSuperAdminAsync(actorId, ct);
        var managed = await authz.GetManagedSubsystemIdsAsync(actorId, ct);
        var requested = request?.SubsystemIds?.Distinct().ToList() ?? [];
        if (requested.Count == 0)
        {
            requested = actorIsSuper ? await db.Subsystems.AsNoTracking().Select(x => x.Id).ToListAsync(ct) : managed.ToList();
        }
        else
        {
            if (!actorIsSuper && requested.Any(id => !managed.Contains(id))) throw DomainException.Forbidden("برخی زیرسامانه‌های انتخابی در حوزه مدیریت شما نیستند");
            if (await db.Subsystems.CountAsync(x => requested.Contains(x.Id), ct) != requested.Count) throw DomainException.NotFound("یکی از زیرسامانه‌ها یافت نشد");
        }
        if (requested.Count == 0) return Results.Ok(new { refreshed = 0, message = "عملیات با موفقیت انجام شد" });
        var count = await authz.RefreshAllAsync(requested, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "AccessRefreshed", ActorUserId = actorId, ActorUsername = ctx.User.UserName(),
            SubjectType = "access", SubjectTitle = "دسترسی کاربران",
            Description = $"به‌روزرسانی دسترسی کاربران اجرا شد؛ {count} ترکیب کاربر و زیرسامانه بازمحاسبه شد.",
            DetailsJson = JsonSerializer.Serialize(new { subsystemIds = requested, count })
        }, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        return Results.Ok(new { refreshed = count, message = "دسترسی کاربران با موفقیت به‌روزرسانی شد" });
    }
}
