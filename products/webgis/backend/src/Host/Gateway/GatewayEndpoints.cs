using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using WebGis.Host.Common;
using WebGis.Host.Data;
using static WebGis.Host.Gateway.GatewayDefaults;

namespace WebGis.Host.Gateway;

public static class GatewayEndpoints
{
    public static IEndpointRouteBuilder MapGatewayEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/meta", (IConfiguration cfg) => Results.Ok(new
        {
            organizationName = cfg["App:OrganizationName"] ?? "شرکت نمونه انتقال برق",
            appTitle = cfg["App:Title"] ?? "سامانه عملیات مکانی شبکه انتقال برق (WebGIS)",
            version = "1.0.0"
        })).AllowAnonymous();
        app.MapGet("/api/v1/auth/login", Login).AllowAnonymous();
        app.MapPost("/api/v1/auth/login", Login).AllowAnonymous();
        app.MapGet("/api/v1/auth/csrf", (HttpContext ctx) => Results.Ok(new { token = IssueCsrf(ctx) })).AllowAnonymous();
        app.MapPost("/api/v1/auth/logout", Logout).RequireAuthorization();
        app.MapGet("/api/v1/me", Me).RequireAuthorization();
        app.MapPost("/api/v1/sessions/touch", Touch).RequireAuthorization();
        app.MapPost("/api/v1/sessions/presence", Presence).RequireAuthorization();
        app.MapPost("/api/v1/integration/events", IncomingEvent).AllowAnonymous();
        return app;
    }

    private static CookieOptions CsrfCookieOptions(HttpContext ctx) => new()
    {
        HttpOnly = false, SameSite = SameSiteMode.Lax, Path = "/", IsEssential = true,
        Secure = ctx.Request.IsHttps || (!ctx.Request.Host.Host.Contains("localhost", StringComparison.OrdinalIgnoreCase) && !ctx.Request.Host.Host.Contains("127.0.0.1"))
    };

    private static string IssueCsrf(HttpContext ctx)
    {
        var token = Crypto.NewToken(24);
        if (ctx.Request.Cookies[WebGisCsrfMiddleware.CookieName] is not { Length: > 0 } existing)
        {
            ctx.Response.Cookies.Append(WebGisCsrfMiddleware.CookieName, token, CsrfCookieOptions(ctx));
            return token;
        }
        return existing;
    }

    private static IResult Login(HttpContext ctx, string? returnUrl)
    {
        var target = SafeUrl.Local(returnUrl, "/app/map");
        return Results.Challenge(new AuthenticationProperties { RedirectUri = target }, [OpenIdConnectDefaults.AuthenticationScheme]);
    }

    private static async Task<IResult> Logout(HttpContext ctx, BffTokenStore tokens)
    {
        var sidText = ctx.User.FindFirst("sid")?.Value;
        if (Guid.TryParse(sidText, out var sid)) tokens.Remove(sid);
        await ctx.SignOutAsync(WebGisCookieScheme);
        ctx.Response.Cookies.Delete(WebGisCsrfMiddleware.CookieName, new CookieOptions { Path = "/" });
        return Results.NoContent();
    }

    private static async Task<IResult> Me(HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        var decisions = await authz.DecideAsync(WebGisAuthSetup.KnownPermissions.Where(p => p != "WebGIS.Login").Append("Login"), ct);
        var permissions = WebGisAuthSetup.KnownPermissions.ToDictionary(p => p, p => p == "WebGIS.Login" ? decisions.GetValueOrDefault("Login") : decisions.GetValueOrDefault(p));
        var reference = await db.ReferenceRevisions.AsNoTracking().FirstAsync(ct);
        return Results.Ok(new
        {
            userId = ctx.User.UserId(), username = ctx.User.Username(), displayName = ctx.User.DisplayName(),
            sid = ctx.User.SessionId(), permissions, referenceRevision = reference.CurrentRevision
        });
    }

    private static async Task<IResult> Touch(HttpContext ctx, BffTokenStore tokens, IUamsGatewayClient uams, CancellationToken ct)
    {
        var sid = ctx.User.SessionId();
        if (!tokens.TryGet(sid, out var set) || !await uams.ValidateSessionAsync(set.AccessToken, sid, ct))
            throw DomainException.Unauthorized("پایان نشست کاربری", "session_revoked");
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> Presence(HttpContext ctx, BffTokenStore tokens, IUamsGatewayClient uams, CancellationToken ct)
    {
        var sid = ctx.User.SessionId();
        if (!tokens.TryGet(sid, out var set) || !await uams.ValidateSessionAsync(set.AccessToken, sid, ct))
            throw DomainException.Unauthorized("پایان نشست کاربری", "session_revoked");
        return Results.Ok(new { ok = true });
    }

    private static async Task<IResult> IncomingEvent(HttpContext ctx, IConfiguration configuration, IHostEnvironment environment, SessionRevocationRegistry revoked, BffTokenStore tokens,
        IHubContext<SessionHub> hub, ILoggerFactory loggerFactory, CancellationToken ct)
    {
        var logger = loggerFactory.CreateLogger("WebGis.Integration");
        using var reader = new StreamReader(ctx.Request.Body, Encoding.UTF8);
        var body = await reader.ReadToEndAsync(ct);
        var secret = configuration["Integration:UamsOutboxHmacSecret"];
        if (!string.IsNullOrWhiteSpace(secret))
        {
            var signature = ctx.Request.Headers["X-Uams-Signature"].ToString();
            if (string.IsNullOrWhiteSpace(signature) || !Crypto.FixedEquals(Crypto.Hmac(body, secret), signature))
                return Results.Problem(statusCode: 401, title: "امضای رویداد یکپارچه‌سازی معتبر نیست");
        }
        else if (!environment.IsDevelopment())
            return Results.Problem(statusCode: 503, title: "راز اشتراکی Outbox پیکربندی نشده است");
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var type = GetProperty(root, "type").GetString();
            if (type == "SessionRevoked")
            {
                var payload = GetProperty(root, "payload");
                var sid = GetProperty(payload, "sessionId").GetGuid();
                var reason = GetProperty(payload, "reason").GetString() ?? "SecurityRevoked";
                var occurred = GetProperty(payload, "occurredAtUtc").GetDateTime().ToUniversalTime();
                var eventId = GetProperty(root, "eventId").GetGuid();
                revoked.Revoke(sid, eventId, reason, occurred);
                tokens.Remove(sid);
                await hub.Clients.Group(SessionHub.GroupName(sid)).SendAsync("SessionRevoked", new
                {
                    eventId, reason, reasonText = SessionRevocationRegistry.PersianReason(reason), occurredAtUtc = occurred
                }, ct);
            }
            else
            {
                logger.LogInformation("Ignored integration event type {Type} in WebGIS incoming endpoint", type);
            }
            return Results.Accepted("/api/v1/integration/events", new { accepted = true });
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            logger.LogWarning(ex, "Malformed incoming integration event");
            return Results.Problem(statusCode: 400, title: "بدنه رویداد یکپارچه‌سازی معتبر نیست");
        }
    }

    /// <summary>UAMS outbox envelopes may be PascalCase (older) or camelCase (current); accept both without weakening content validation.</summary>
    private static JsonElement GetProperty(JsonElement element, string name)
    {
        if (element.TryGetProperty(name, out var exact)) return exact;
        foreach (var property in element.EnumerateObject())
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)) return property.Value;
        throw new KeyNotFoundException($"Property '{name}' was not found.");
    }
}
