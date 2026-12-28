using System.Security.Claims;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using OpenIddict.Validation.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;
using Uams.Host.Common;
using Uams.Host.Data;
using Uams.Host.Modules.Audit;
using Uams.Host.Modules.Authorization;
using Uams.Host.Modules.Sessions;

namespace Uams.Host.Modules.Identity;

public static class OidcEndpoints
{
    public static IEndpointRouteBuilder MapOidcEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/connect/authorize", Authorize).AllowAnonymous();
        app.MapPost("/connect/authorize", Authorize).AllowAnonymous();
        app.MapPost("/connect/token", Token).AllowAnonymous();
        app.MapGet("/connect/userinfo", UserInfo).AllowAnonymous();
        app.MapPost("/connect/userinfo", UserInfo).AllowAnonymous();
        app.MapGet("/connect/logout", Logout).AllowAnonymous();
        app.MapPost("/connect/logout", Logout).AllowAnonymous();
        return app;
    }

    private static async Task<IResult> Authorize(HttpContext ctx, UamsDbContext db, AuthorizationService authz, SessionService sessions,
        IConfiguration configuration, ILoggerFactory loggerFactory, CancellationToken ct)
    {
        var logger = loggerFactory.CreateLogger("Oidc.Authorize");
        var request = OpenIddictServerAspNetCoreHelpers.GetOpenIddictServerRequest(ctx);
        var clientSubsystemCode = configuration[$"Oidc:ClientSubsystems:{request?.ClientId}"] ?? AuthService.UamsSubsystemCode;
        AuthenticationProperties ChallengeProperties()
        {
            var properties = new AuthenticationProperties
            {
                RedirectUri = ctx.Request.PathBase + ctx.Request.Path + ctx.Request.QueryString
            };
            properties.Items["subsystem"] = clientSubsystemCode;
            return properties;
        }
        if (ctx.User.Identity?.IsAuthenticated != true)
        {
            return Results.Challenge(ChallengeProperties(), [IdentityConstants.ApplicationScheme]);
        }
        var validation = await sessions.ValidateAsync(ctx.User.SessionId(), false, ct);
        if (!validation.Valid)
        {
            await ctx.SignOutAsync(IdentityConstants.ApplicationScheme);
            return Results.Challenge(ChallengeProperties(), [IdentityConstants.ApplicationScheme]);
        }
        if (request is null) throw new InvalidOperationException("The OpenID Connect request cannot be retrieved.");
        var subsystem = await db.Subsystems.AsNoTracking().FirstOrDefaultAsync(x => x.NormalizedCode == clientSubsystemCode.ToLowerInvariant(), ct)
                        ?? throw new InvalidOperationException("OIDC client subsystem is not configured.");
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == ctx.User.UserId(), ct);
        if (user is null) return Results.Forbid();
        var loginActivity = await db.Activities.AsNoTracking().FirstOrDefaultAsync(a => a.SubsystemId == subsystem.Id && a.IsLoginActivity, ct);
        if (!user.IsSuperAdmin && (loginActivity is null || !await authz.CanAsync(user.Id, subsystem.Id, loginActivity.Code, ct)))
        {
            return Results.Forbid();
        }

        var identity = new ClaimsIdentity(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme, Claims.Name, Claims.Role);
        identity.AddClaim(new Claim(Claims.Subject, user.Id.ToString()));
        identity.AddClaim(new Claim(Claims.Name, user.UserName ?? ""));
        identity.AddClaim(new Claim(Claims.PreferredUsername, user.UserName ?? ""));
        identity.AddClaim(new Claim("display_name", user.DisplayName));
        identity.AddClaim(new Claim(Claims.Email, user.Email ?? ""));
        identity.AddClaim(new Claim("sid", ctx.User.SessionId().ToString()));
        identity.AddClaim(new Claim("subsystem", subsystem.Code));
        identity.AddClaim(new Claim(Claims.Role, user.IsSuperAdmin ? "SuperAdmin" : "User"));
        var principal = new ClaimsPrincipal(identity);
        principal.SetScopes(request.GetScopes());
        foreach (var claim in principal.Claims)
        {
            claim.SetDestinations(claim.Type switch
            {
                Claims.Subject or Claims.Name or Claims.PreferredUsername or Claims.Email or "display_name" or "sid" or "subsystem" or Claims.Role => [Destinations.AccessToken, Destinations.IdentityToken],
                _ => [Destinations.AccessToken]
            });
        }
        return Results.SignIn(principal, null, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    private static async Task<IResult> Token(HttpContext ctx, IOpenIddictApplicationManager applications, SessionService sessions, UamsDbContext db, CancellationToken ct)
    {
        var request = OpenIddictServerAspNetCoreHelpers.GetOpenIddictServerRequest(ctx) ?? throw new InvalidOperationException("The OpenID Connect request cannot be retrieved.");
        if (request.IsClientCredentialsGrantType())
        {
            var application = request.ClientId is null ? null : await applications.FindByClientIdAsync(request.ClientId, ct);
            if (application is null) return OAuthError("invalid_client", "Client is not registered.");
            var identity = new ClaimsIdentity(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
            identity.AddClaim(new Claim(Claims.Subject, request.ClientId!));
            identity.AddClaim(new Claim(Claims.Name, request.ClientId!));
            var principal = new ClaimsPrincipal(identity);
            principal.SetScopes(request.GetScopes());
            foreach (var claim in principal.Claims) claim.SetDestinations(Destinations.AccessToken);
            return Results.SignIn(principal, null, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }

        if (request.IsAuthorizationCodeGrantType() || request.IsRefreshTokenGrantType())
        {
            var result = await ctx.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
            if (result.Principal is null || !result.Succeeded)
                return OAuthError("invalid_grant", "The authorization grant is invalid or expired.");
            var sidText = result.Principal.FindFirst("sid")?.Value;
            if (!Guid.TryParse(sidText, out var sid))
                return OAuthError("invalid_grant", "The session identifier is missing.");
            var validation = await sessions.ValidateAsync(sid, false, ct);
            if (!validation.Valid)
                return OAuthError("invalid_grant", "The session is no longer active.");
            // Build a fresh principal with user claims only. Reusing the authentication ticket principal would carry
            // stale token metadata (jti/expiry) into the new access/refresh tokens and fail online validation.
            var identity = new ClaimsIdentity(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme, Claims.Name, Claims.Role);
            foreach (var claim in result.Principal.Claims.Where(c => c.Type is Claims.Subject or Claims.Name or Claims.PreferredUsername or Claims.Email or "display_name" or "sid" or "subsystem" or Claims.Role))
                identity.AddClaim(new Claim(claim.Type, claim.Value));
            var principal = new ClaimsPrincipal(identity);
            // Token requests normally carry no scope parameter; keep the scopes granted to the authorization code/refresh token.
            var requestedScopes = request.GetScopes();
            principal.SetScopes(requestedScopes.Length > 0 ? requestedScopes : result.Principal.GetScopes());
            foreach (var claim in principal.Claims)
            {
                claim.SetDestinations(claim.Type switch
                {
                    Claims.Subject or Claims.Name or Claims.PreferredUsername or Claims.Email or "display_name" or "sid" or "subsystem" or Claims.Role => [Destinations.AccessToken, Destinations.IdentityToken],
                    _ => [Destinations.AccessToken]
                });
            }
            // Do not re-use the authorization-code ticket properties: some internal properties are not valid host sign-in parameters.
            return Results.SignIn(principal, null, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }
        return OAuthError("unsupported_grant_type", "The specified grant type is not supported.");
    }

    private static async Task<IResult> UserInfo(HttpContext ctx, SessionService sessions, CancellationToken ct)
    {
        var result = await ctx.AuthenticateAsync(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
        if (result.Principal is null || !result.Succeeded) return Results.Unauthorized();
        var sidText = result.Principal.FindFirst("sid")?.Value;
        if (Guid.TryParse(sidText, out var sid))
        {
            var validation = await sessions.ValidateAsync(sid, false, ct);
            if (!validation.Valid) return Results.Unauthorized();
        }
        var claims = result.Principal.Claims
            .Where(c => c.Type is Claims.Subject or Claims.Name or Claims.PreferredUsername or Claims.Email or "sid" or "subsystem")
            .GroupBy(c => c.Type).ToDictionary(g => g.Key, g => g.First().Value);
        return Results.Ok(claims);
    }

    private static async Task<IResult> Logout(HttpContext ctx, UamsDbContext db, SessionService sessions, AuditLedgerService audit, ILoggerFactory loggerFactory, CancellationToken ct)
    {
        if (ctx.User.Identity?.IsAuthenticated == true)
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
            await audit.FlushCheckpointsAsync(ct);
            await sessions.NotifyAsync(notices);
            await ctx.SignOutAsync(IdentityConstants.ApplicationScheme);
        }
        await ctx.SignOutAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        return Results.SignOut(authenticationSchemes: [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
    }

    private static IResult OAuthError(string error, string description) =>
        Results.Json(new { error, error_description = description }, statusCode: StatusCodes.Status400BadRequest);
}
