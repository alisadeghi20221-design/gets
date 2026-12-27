using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authentication;
using OpenIddict.Validation.AspNetCore;
using Uams.Host.Common;
using Uams.Host.Data;
using Uams.Host.Modules.Audit;
using Uams.Host.Modules.Authorization;

namespace Uams.Host.Modules.Sessions;

public sealed record TerminateSessionsRequest(Guid[]? SessionIds, Guid? Sid = null);
public sealed record ValidateSessionRequest(Guid? SessionId = null);

public static class SessionsEndpoints
{
    public static IEndpointRouteBuilder MapSessionsEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/sessions").WithTags("Sessions");
        g.MapGet("/active", Active).RequireAuthorization();
        g.MapPost("/terminate", Terminate).RequireAuthorization();
        g.MapPost("/validate", Validate);
        g.MapPost("/touch", Touch).RequireAuthorization();
        g.MapPost("/presence", Presence).RequireAuthorization();
        g.MapGet("/online-counts", OnlineCounts).RequireAuthorization();
        return app;
    }

    private sealed record ActiveSessionsQuery(string? Search, Guid? SubsystemId, int Page = 1, int PageSize = 20, string? SortBy = "lastActivity", string? SortDir = "desc");

    private static async Task<IResult> Active([AsParameters] ActiveSessionsQuery q, HttpContext ctx, UamsDbContext db, AuthorizationService authz, SessionService sessions, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "ActiveSessions", ct);
        var rows = await sessions.GetActiveSessionsAsync(ct);
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var t = q.Search.Trim();
            rows = rows.Where(x => (x.User?.UserName?.Contains(t) ?? false) || (x.User?.DisplayName.Contains(t) ?? false) || (x.Subsystem?.Title.Contains(t) ?? false)).ToList();
        }
        if (q.SubsystemId is not null) rows = rows.Where(x => x.SubsystemId == q.SubsystemId).ToList();
        var desc = string.Equals(q.SortDir, "desc", StringComparison.OrdinalIgnoreCase);
        rows = (q.SortBy?.ToLowerInvariant()) switch
        {
            "username" => (desc ? rows.OrderByDescending(x => x.User?.UserName) : rows.OrderBy(x => x.User?.UserName)).ToList(),
            "subsystem" => (desc ? rows.OrderByDescending(x => x.Subsystem?.Title) : rows.OrderBy(x => x.Subsystem?.Title)).ToList(),
            "login" => (desc ? rows.OrderByDescending(x => x.CreatedAtUtc) : rows.OrderBy(x => x.CreatedAtUtc)).ToList(),
            _ => (desc ? rows.OrderByDescending(x => x.LastActivityAtUtc) : rows.OrderBy(x => x.LastActivityAtUtc)).ToList()
        };
        var page = Math.Max(1, q.Page); var size = Math.Clamp(q.PageSize, 1, 100);
        var total = rows.Count;
        var now = DateTime.UtcNow;
        var items = rows.Skip((page - 1) * size).Take(size).Select(x => new
        {
            id = x.Id, userId = x.UserId, username = x.User?.UserName, displayName = x.User?.DisplayName,
            subsystemId = x.SubsystemId, subsystemTitle = x.Subsystem?.Title,
            loginAtUtc = x.CreatedAtUtc, lastActivityAtUtc = x.LastActivityAtUtc, lastHeartbeatAtUtc = x.LastHeartbeatAtUtc,
            expiresAtUtc = x.ExpiresAtUtc, ipAddress = x.ClientIp, osType = x.OsType, osVersion = x.OsVersion,
            online = x.LastHeartbeatAtUtc >= now.AddMinutes(-3), replacedPrevious = x.ReplacedPrevious
        });
        return Results.Ok(new { items, total, page, pageSize = size });
    }

    private static async Task<IResult> Terminate(TerminateSessionsRequest request, HttpContext ctx, UamsDbContext db, AuthorizationService authz, SessionService sessions, AuditLedgerService audit, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "ActiveSessions", ct);
        var ids = (request.SessionIds ?? (request.Sid is not null ? [request.Sid.Value] : [])).Distinct().ToList();
        if (ids.Count == 0) throw DomainException.BadRequest("حداقل یک نشست برای خاتمه انتخاب کنید");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var rows = await db.Sessions.Where(x => ids.Contains(x.Id) && x.TerminatedAtUtc == null).ToListAsync(ct);
        var notices = new List<RevokedNotice>();
        foreach (var session in rows)
        {
            var notice = await sessions.TerminateAsync(session, SessionReasons.AdminTerminated, ct);
            if (notice is not null) notices.Add(notice);
        }
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        await sessions.NotifyAsync(notices);
        var now = DateTime.UtcNow;
        return Results.Ok(new
        {
            terminated = notices.Count, message = "خاتمه نشست انجام شد",
            terminations = notices.Select(n => new { sid = n.SessionId, terminatedAt = now, reason = n.Reason })
        });
    }

    private static async Task<IResult> Validate(ValidateSessionRequest? request, HttpContext ctx, UamsDbContext db, AuthorizationService authz, SessionService sessions, CancellationToken ct)
    {
        var bearer = ctx.Request.Headers.Authorization.ToString();
        Guid targetSid;
        if (bearer.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            var auth = await ctx.AuthenticateAsync(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
            if (auth.Principal is null || !auth.Succeeded) throw DomainException.Unauthorized("خطای احراز هویت");
            var tokenSidText = auth.Principal.FindFirst("sid")?.Value;
            Guid? tokenSid = Guid.TryParse(tokenSidText, out var tokenSidParsed) ? tokenSidParsed : null;
            targetSid = request?.SessionId ?? tokenSid ?? throw DomainException.BadRequest("شناسه نشست برای بررسی الزامی است");
            if (tokenSid is not null && targetSid != tokenSid) throw DomainException.Forbidden("توکن کاربر فقط برای بررسی نشست همان کاربر معتبر است");
        }
        else
        {
            if (ctx.User.Identity?.IsAuthenticated != true) throw DomainException.Unauthorized("خطای احراز هویت");
            var currentSid = ctx.User.SessionId();
            targetSid = request?.SessionId ?? currentSid;
            if (targetSid != currentSid && !await authz.IsSuperAdminAsync(ctx.User.UserId(), ct))
                throw DomainException.Forbidden("بررسی نشست کاربر دیگر مجاز نیست");
        }
        var result = await sessions.ValidateAsync(targetSid, false, ct);
        if (!result.Valid || result.Session is null)
            return Results.Ok(new { active = false, sid = targetSid, @sub = (string?)null, subsystem = (string?)null, expiresAt = (DateTime?)null });
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == result.Session.UserId, ct);
        var subsystem = await db.Subsystems.AsNoTracking().FirstOrDefaultAsync(x => x.Id == result.Session.SubsystemId, ct);
        return Results.Ok(new
        {
            active = true, sub = result.Session.UserId.ToString(), username = user?.UserName, sid = result.Session.Id,
            subsystem = subsystem?.Code, subsystemId = result.Session.SubsystemId, expiresAt = result.Session.ExpiresAtUtc
        });
    }

    private static async Task<IResult> Touch(HttpContext ctx, SessionService sessions, CancellationToken ct)
    {
        var ok = await sessions.TouchActivityAsync(ctx.User.SessionId(), ct);
        if (!ok) throw DomainException.Unauthorized("پایان نشست کاربری");
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> Presence(HttpContext ctx, SessionService sessions, CancellationToken ct)
    {
        var ok = await sessions.TouchPresenceAsync(ctx.User.SessionId(), ct);
        if (!ok) throw DomainException.Unauthorized("پایان نشست کاربری");
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> OnlineCounts(HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "ActiveSessions", ct);
        var cutoff = DateTime.UtcNow.AddMinutes(-3);
        var rows = await db.Sessions.AsNoTracking().Where(x => x.TerminatedAtUtc == null && x.ExpiresAtUtc > DateTime.UtcNow)
            .GroupBy(x => x.SubsystemId)
            .Select(g => new { subsystemId = g.Key, onlineUsers = g.Count(x => x.LastHeartbeatAtUtc >= cutoff) })
            .ToListAsync(ct);
        var subsystems = await db.Subsystems.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Title, ct);
        return Results.Ok(new { counts = rows.Select(r => new { r.subsystemId, subsystemTitle = subsystems.GetValueOrDefault(r.subsystemId, ""), r.onlineUsers }) });
    }
}
