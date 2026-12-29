using Microsoft.EntityFrameworkCore;
using Uams.Host.Common;
using Uams.Host.Data;
using Uams.Host.Modules.Audit;
using Uams.Host.Modules.Authorization;
using Uams.Host.Modules.Configuration;
using Uams.Host.Modules.Identity;
using Uams.Host.Modules.Security;
using Uams.Host.Modules.Sessions;

namespace Uams.Host.Modules.Integration;

public sealed record IntegrationLoginRequest(
    string Username, string Password, string? Subsystem = null, string? CaptchaId = null, string? CaptchaCode = null,
    string? LoginType = null);
public sealed record IntegrationValidateTokenRequest(string? Token = null);
public sealed record IntegrationAccessRequest(string[] Activities);

public static class IntegrationEndpoints
{
    public static IEndpointRouteBuilder MapIntegrationEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/integration").WithTags("Integration");
        g.MapGet("/captcha", Captcha).AllowAnonymous();
        g.MapPost("/login", Login).AllowAnonymous();
        g.MapPost("/login/otp", VerifyOtp).AllowAnonymous();
        g.MapPost("/token/validate", ValidateToken).AllowAnonymous();
        g.MapPost("/logout", Logout);
        g.MapGet("/user-info", UserInfo);
        g.MapPost("/access", CheckAccess);
        return app;
    }

    private static async Task<IResult> Captcha(string? subsystem, UamsDbContext db, CaptchaService captcha, CancellationToken ct)
    {
        var code = string.IsNullOrWhiteSpace(subsystem) ? AuthService.UamsSubsystemCode : subsystem.Trim();
        var sub = await db.Subsystems.AsNoTracking().FirstOrDefaultAsync(x => x.NormalizedCode == code.ToLowerInvariant(), ct)
                  ?? throw DomainException.BadRequest("زیرسامانه انتخابی نامعتبر است");
        return Results.Ok(await captcha.IssueAsync(sub.Id, ct));
    }

    private static async Task<IResult> Login(IntegrationLoginRequest request, HttpContext ctx, AuthService auth, IntegrationAuthService tokens, CancellationToken ct)
    {
        var client = ClientInfoParser.From(ctx);
        var outcome = await auth.LoginAsync(new LoginRequest(request.Username, request.Password, request.Subsystem, request.CaptchaId, request.CaptchaCode, null, request.LoginType),
            client, AuthService.IsLocalRequest(ctx, client), ct);
        return await TokenOutcomeAsync(outcome, tokens, ct);
    }

    private static async Task<IResult> VerifyOtp(VerifyOtpRequest request, HttpContext ctx, AuthService auth, IntegrationAuthService tokens, CancellationToken ct)
    {
        var client = ClientInfoParser.From(ctx);
        var outcome = await auth.VerifyOtpAsync(request, client, AuthService.IsLocalRequest(ctx, client), ct);
        return await TokenOutcomeAsync(outcome, tokens, ct);
    }

    private static async Task<IResult> TokenOutcomeAsync(AuthOutcome outcome, IntegrationAuthService tokens, CancellationToken ct)
    {
        IssuedJwt? issued = null;
        if (outcome.Succeeded && outcome.Login is not null) issued = await tokens.IssueAsync(outcome.Login, ct);
        return Results.Json(new
        {
            outcome.Succeeded, outcome.Code, outcome.Message, outcome.RequiresTwoFactor, outcome.ChallengeId,
            outcome.ChallengeExpiresAtUtc, outcome.Captcha, outcome.AccessDenied, outcome.ActivityTitle, outcome.WaitSeconds,
            accessToken = issued?.AccessToken, tokenType = issued?.TokenType, expiresAtUtc = issued?.ExpiresAtUtc,
            expiresIn = issued?.ExpiresInSeconds, sessionId = issued?.Claims.SessionId,
            user = issued is null ? null : new
            {
                id = issued.Claims.UserId, username = issued.Claims.Username, displayName = outcome.Login!.DisplayName,
                subsystem = new { id = issued.Claims.SubsystemId, code = issued.Claims.SubsystemCode, title = outcome.Login.SubsystemTitle }
            }
        }, statusCode: outcome.StatusCode);
    }

    private static async Task<IResult> ValidateToken(IntegrationValidateTokenRequest? request, HttpContext ctx, IntegrationAuthService tokens, UamsDbContext db, CancellationToken ct)
    {
        var token = IntegrationAuthService.ReadBearer(ctx) ?? request?.Token;
        var validation = await tokens.ValidateAsync(token, ct);
        if (!validation.Valid || validation.Claims is null || validation.Session is null)
            return Results.Ok(new { active = false, error = validation.Error });
        var c = validation.Claims;
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == c.UserId, ct);
        return Results.Ok(new
        {
            active = true, userId = c.UserId, username = user?.UserName, displayName = user?.DisplayName,
            subsystemId = c.SubsystemId, subsystem = c.SubsystemCode, sid = c.SessionId,
            sessionExpiresAtUtc = validation.Session.ExpiresAtUtc, tokenExpiresAtUtc = c.ExpiresAtUtc,
            issuedAtUtc = c.IssuedAtUtc
        });
    }

    private static async Task<IResult> Logout(HttpContext ctx, UamsDbContext db, IntegrationAuthService tokens, SessionService sessions, AuditLedgerService audit, ILogger<IntegrationEndpointsMarker> logger, CancellationToken ct)
    {
        var validation = await tokens.AuthenticateAsync(ctx, ct);
        var notices = new List<RevokedNotice>();
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            var session = await db.Sessions.FirstOrDefaultAsync(x => x.Id == validation.Claims!.SessionId, ct);
            if (session is not null)
            {
                var notice = await sessions.TerminateAsync(session, SessionReasons.Logout, ct);
                if (notice is not null) notices.Add(notice);
            }
            await tx.CommitAsync(ct);
        }
        try { await audit.FlushCheckpointsAsync(ct); } catch (Exception ex) { logger.LogWarning(ex, "Checkpoint flush failed"); }
        await sessions.NotifyAsync(notices);
        return Results.NoContent();
    }

    private static async Task<IResult> UserInfo(HttpContext ctx, UamsDbContext db, IntegrationAuthService tokens, SettingsService settings, CancellationToken ct)
    {
        var validation = await tokens.AuthenticateAsync(ctx, ct);
        var c = validation.Claims!;
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == c.UserId, ct)
                   ?? throw DomainException.Unauthorized("کاربر یافت نشد");
        var current = await settings.GetAsync(ct);
        var groups = await (from ug in db.UserGroups.AsNoTracking()
                            join g in db.Groups.AsNoTracking() on ug.GroupId equals g.Id
                            where ug.UserId == user.Id && g.SubsystemId == c.SubsystemId
                            orderby g.NameFa
                            select new { g.Id, g.NameFa, g.NameEn, g.SubsystemId }).ToListAsync(ct);
        var roles = await (from ur in db.UserRoles.AsNoTracking()
                           join r in db.Roles.AsNoTracking() on ur.RoleId equals r.Id
                           where ur.UserId == user.Id && r.SubsystemId == c.SubsystemId
                           orderby r.NameFa
                           select new { r.Id, r.NameFa, r.NameEn, r.SubsystemId }).ToListAsync(ct);
        return Results.Ok(new
        {
            id = user.Id, username = user.UserName, displayName = user.DisplayName,
            accountType = user.AccountType.ToString(), phoneNumber = user.PhoneNumber,
            isActive = user.IsActive, expiresAtUtc = user.ExpiresAtUtc, isSuperAdmin = user.IsSuperAdmin,
            subsystem = new { id = c.SubsystemId, code = c.SubsystemCode }, sessionId = c.SessionId,
            sessionExpiresAtUtc = validation.Session!.ExpiresAtUtc, idleTimeoutMinutes = current.IdleTimeoutMinutes,
            groups, roles
        });
    }

    private static async Task<IResult> CheckAccess(IntegrationAccessRequest request, HttpContext ctx, AuthorizationService authz, IntegrationAuthService tokens, CancellationToken ct)
    {
        var validation = await tokens.AuthenticateAsync(ctx, ct);
        if (request.Activities is null || request.Activities.Length == 0) throw DomainException.BadRequest("فهرست فعالیت‌ها الزامی است");
        if (request.Activities.Length > 200) throw DomainException.BadRequest("حداکثر ۲۰۰ فعالیت در هر بررسی مجاز است");
        var c = validation.Claims!;
        var result = await authz.CheckBatchAsync(c.UserId, c.SubsystemId, request.Activities, ct);
        return Results.Ok(new
        {
            accessVersion = result.AccessVersion,
            decisions = result.Decisions.Select(d => new { activity = d.Activity, title = d.Title, d.HasPermission, d.IsActivityEnabled, d.IsMenuVisible, d.CanExecute, d.IsDenied })
        });
    }
}

public sealed class IntegrationEndpointsMarker;
