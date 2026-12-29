using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Uams.Host.Common;
using Uams.Host.Data;
using Uams.Host.Modules.Configuration;
using Uams.Host.Modules.Audit;
using Uams.Host.Modules.Security;
using Uams.Host.Modules.Sessions;

namespace Uams.Host.Modules.Identity;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/auth").WithTags("Auth");

        group.MapGet("/csrf", (HttpContext ctx) => Results.Ok(new { token = Csrf.Issue(ctx) })).AllowAnonymous();

        group.MapGet("/login-context", async (string? subsystem, string? username, UamsDbContext db, SettingsService settings, IOrganizationalDirectory directory, CancellationToken ct) =>
        {
            var code = string.IsNullOrWhiteSpace(subsystem) ? AuthService.UamsSubsystemCode : subsystem.Trim();
            var sub = await db.Subsystems.AsNoTracking().FirstOrDefaultAsync(x => x.NormalizedCode == code.ToLowerInvariant(), ct);
            if (sub is null) throw DomainException.BadRequest("زیرسامانه انتخابی نامعتبر است");
            var currentSettings = await settings.GetAsync(ct);
            var required = currentSettings.CaptchaThreshold == 1;
            if (!required && !string.IsNullOrWhiteSpace(username))
            {
                var normalized = username.Trim().ToUpperInvariant();
                var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.NormalizedUserName == normalized, ct);
                if (user is not null)
                {
                    var failure = await db.LoginFailures.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == user.Id && x.SubsystemId == sub.Id, ct);
                    required = failure is not null && failure.FailedCount >= currentSettings.CaptchaThreshold;
                }
            }
            return Results.Ok(new
            {
                subsystemCode = sub.Code, subsystemTitle = sub.Title, captchaRequired = required,
                twoFactorRequired = currentSettings.RequireTwoFactor,
                domainLoginEnabled = currentSettings.EnableOrganizationalAccounts && directory.IsConfigured
            });
        }).AllowAnonymous();

        group.MapGet("/captcha", async (string? subsystem, UamsDbContext db, CaptchaService captcha, CancellationToken ct) =>
        {
            var code = string.IsNullOrWhiteSpace(subsystem) ? AuthService.UamsSubsystemCode : subsystem.Trim();
            var sub = await db.Subsystems.AsNoTracking().FirstOrDefaultAsync(x => x.NormalizedCode == code.ToLowerInvariant(), ct)
                      ?? throw DomainException.BadRequest("زیرسامانه انتخابی نامعتبر است");
            return Results.Ok(await captcha.IssueAsync(sub.Id, ct));
        }).AllowAnonymous();

        group.MapPost("/login", async (LoginRequest request, HttpContext ctx, AuthService auth, CancellationToken ct) =>
        {
            var client = ClientInfoParser.From(ctx);
            var outcome = await auth.LoginAsync(request, client, AuthService.IsLocalRequest(ctx, client), ct);
            if (outcome.Succeeded && outcome.Login is not null)
            {
                await IssueCookiesAsync(ctx, outcome.Login);
            }
            return Results.Json(outcome, statusCode: outcome.StatusCode);
        }).AllowAnonymous();

        group.MapPost("/login/otp", async (VerifyOtpRequest request, HttpContext ctx, AuthService auth, CancellationToken ct) =>
        {
            var client = ClientInfoParser.From(ctx);
            var outcome = await auth.VerifyOtpAsync(request, client, AuthService.IsLocalRequest(ctx, client), ct);
            if (outcome.Succeeded && outcome.Login is not null)
                await IssueCookiesAsync(ctx, outcome.Login);
            return Results.Json(outcome, statusCode: outcome.StatusCode);
        }).AllowAnonymous();

        group.MapPost("/logout", async (HttpContext ctx, UamsDbContext db, AuditLedgerService audit, SessionService sessions, ILogger<AuthEndpointsMarker> logger, CancellationToken ct) =>
        {
            var sid = ctx.User.SessionId();
            var notices = new List<RevokedNotice>();
            await using (var tx = await db.Database.BeginTransactionAsync(ct))
            {
                var session = await db.Sessions.FirstOrDefaultAsync(x => x.Id == sid, ct);
                if (session is not null)
                {
                    var notice = await sessions.TerminateAsync(session, SessionReasons.Logout, ct);
                    if (notice is not null) notices.Add(notice);
                }
                await tx.CommitAsync(ct);
            }
            try { await audit.FlushCheckpointsAsync(ct); } catch (Exception ex) { logger.LogWarning(ex, "Checkpoint flush failed"); }
            await sessions.NotifyAsync(notices);
            await ctx.SignOutAsync(IdentityConstants.ApplicationScheme);
            ctx.Response.Cookies.Delete(Csrf.CookieName, new CookieOptions { Path = "/" });
            return Results.NoContent();
        }).RequireAuthorization();

        return app;
    }

    private static async Task IssueCookiesAsync(HttpContext ctx, CompleteLogin login)
    {
        var principal = UamsClaims.ToPrincipal(login);
        await ctx.SignInAsync(IdentityConstants.ApplicationScheme, principal, new AuthenticationProperties
        {
            IsPersistent = false,
            ExpiresUtc = new DateTimeOffset(login.ExpiresAtUtc, TimeSpan.Zero),
            AllowRefresh = false
        });
        Csrf.Issue(ctx);
    }
}

public sealed class AuthEndpointsMarker;
