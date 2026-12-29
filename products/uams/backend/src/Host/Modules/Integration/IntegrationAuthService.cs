using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Uams.Host.Common;
using Uams.Host.Data;
using Uams.Host.Modules.Configuration;
using Uams.Host.Modules.Identity;
using Uams.Host.Modules.Sessions;

namespace Uams.Host.Modules.Integration;

public sealed record JwtClaims(Guid SessionId, Guid UserId, string Username, Guid SubsystemId, string SubsystemCode, DateTime IssuedAtUtc, DateTime ExpiresAtUtc);
public sealed record IssuedJwt(string AccessToken, string TokenType, DateTime ExpiresAtUtc, long ExpiresInSeconds, JwtClaims Claims);
public sealed record BearerValidation(bool Valid, JwtClaims? Claims, Session? Session, string? Error);

/// <summary>Minimal standards-compliant HS256 JWT issuer/validator; session state stays authoritative in the database.</summary>
public sealed class JwtTokenService(IConfiguration configuration)
{
    private const string Issuer = "uams";
    private const string Audience = "uams-api";
    private readonly byte[] _key = Encoding.UTF8.GetBytes(
        configuration["Security:JwtSigningKey"] ?? "uams-development-jwt-signing-key-change-before-production-32-bytes");

    public IssuedJwt Issue(CompleteLogin login, int lifetimeMinutes, DateTime now)
    {
        var expires = now.AddMinutes(Math.Clamp(lifetimeMinutes, 1, 1440));
        if (expires > login.ExpiresAtUtc) expires = login.ExpiresAtUtc;
        if (expires <= now) expires = now.AddSeconds(1);
        var claims = new JwtClaims(login.SessionId, login.UserId, login.Username, login.SubsystemId, login.SubsystemCode, now, expires);
        var header = Base64Url(Encoding.UTF8.GetBytes("{\"alg\":\"HS256\",\"typ\":\"JWT\"}"));
        var payload = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object?>
        {
            ["iss"] = Issuer, ["aud"] = Audience, ["sub"] = claims.UserId.ToString(), ["sid"] = claims.SessionId.ToString(),
            ["username"] = claims.Username, ["subsystem"] = claims.SubsystemCode, ["subsystemId"] = claims.SubsystemId.ToString(),
            ["iat"] = new DateTimeOffset(now).ToUnixTimeSeconds(), ["exp"] = new DateTimeOffset(expires).ToUnixTimeSeconds(),
            ["jti"] = Guid.NewGuid().ToString("N")
        }));
        var unsigned = header + "." + payload;
        using var hmac = new HMACSHA256(_key);
        var signature = Base64Url(hmac.ComputeHash(Encoding.ASCII.GetBytes(unsigned)));
        return new IssuedJwt(unsigned + "." + signature, "Bearer", expires, Math.Max(0, (long)(expires - now).TotalSeconds), claims);
    }

    public JwtClaims? Validate(string? token, DateTime now, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(token)) { error = "missing_token"; return null; }
        var parts = token.Split('.');
        if (parts.Length != 3) { error = "invalid_token"; return null; }
        try
        {
            using var hmac = new HMACSHA256(_key);
            var expected = hmac.ComputeHash(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]));
            var actual = FromBase64Url(parts[2]);
            if (!CryptographicOperations.FixedTimeEquals(expected, actual)) { error = "invalid_signature"; return null; }
            using var header = JsonDocument.Parse(FromBase64Url(parts[0]));
            if (!header.RootElement.TryGetProperty("alg", out var alg) || alg.GetString() != "HS256") { error = "invalid_algorithm"; return null; }
            using var payload = JsonDocument.Parse(FromBase64Url(parts[1]));
            var root = payload.RootElement;
            if (root.GetProperty("iss").GetString() != Issuer || root.GetProperty("aud").GetString() != Audience) { error = "invalid_claims"; return null; }
            var exp = DateTimeOffset.FromUnixTimeSeconds(root.GetProperty("exp").GetInt64()).UtcDateTime;
            if (exp <= now) { error = "token_expired"; return null; }
            var iat = DateTimeOffset.FromUnixTimeSeconds(root.GetProperty("iat").GetInt64()).UtcDateTime;
            if (!Guid.TryParse(root.GetProperty("sid").GetString(), out var sid) ||
                !Guid.TryParse(root.GetProperty("sub").GetString(), out var userId) ||
                !Guid.TryParse(root.GetProperty("subsystemId").GetString(), out var subsystemId))
            { error = "invalid_claims"; return null; }
            return new JwtClaims(sid, userId, root.GetProperty("username").GetString() ?? "", subsystemId,
                root.GetProperty("subsystem").GetString() ?? "", iat, exp);
        }
        catch (Exception)
        {
            error = "invalid_token";
            return null;
        }
    }

    private static string Base64Url(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static byte[] FromBase64Url(string value)
    {
        var padded = value.Replace('-', '+').Replace('_', '/');
        padded += new string('=', (4 - padded.Length % 4) % 4);
        return Convert.FromBase64String(padded);
    }
}

public sealed class IntegrationAuthService(
    UamsDbContext db,
    SessionService sessions,
    SettingsService settings,
    JwtTokenService jwt)
{
    public async Task<IssuedJwt> IssueAsync(CompleteLogin login, CancellationToken ct = default)
    {
        var current = await settings.GetAsync(ct);
        return jwt.Issue(login, current.TokenValidityMinutes, DateTime.UtcNow);
    }

    public static string? ReadBearer(HttpContext ctx)
    {
        var header = ctx.Request.Headers.Authorization.ToString();
        return header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header["Bearer ".Length..].Trim() : null;
    }

    public async Task<BearerValidation> ValidateAsync(string? token, CancellationToken ct = default)
    {
        var claims = jwt.Validate(token, DateTime.UtcNow, out var error);
        if (claims is null) return new BearerValidation(false, null, null, error);
        var subsystem = await db.Subsystems.AsNoTracking().FirstOrDefaultAsync(x => x.Id == claims.SubsystemId, ct);
        if (subsystem is null || !string.Equals(subsystem.Code, claims.SubsystemCode, StringComparison.OrdinalIgnoreCase))
            return new BearerValidation(false, claims, null, "invalid_subsystem");
        var validation = await sessions.ValidateAsync(claims.SessionId, touchActivity: false, ct);
        if (!validation.Valid || validation.Session is null)
            return new BearerValidation(false, claims, null, validation.InvalidReason ?? "session_revoked");
        var session = validation.Session;
        if (session.UserId != claims.UserId || session.SubsystemId != claims.SubsystemId)
            return new BearerValidation(false, claims, null, "session_mismatch");
        return new BearerValidation(true, claims, session, null);
    }

    public async Task<BearerValidation> AuthenticateAsync(HttpContext ctx, CancellationToken ct = default)
    {
        var validation = await ValidateAsync(ReadBearer(ctx), ct);
        if (!validation.Valid) throw DomainException.Unauthorized("توکن دسترسی نامعتبر، منقضی یا نشست آن پایان یافته است");
        return validation;
    }
}
