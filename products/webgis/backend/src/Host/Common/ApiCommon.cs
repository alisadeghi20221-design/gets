using System.Diagnostics;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WebGis.Host.Common;

public sealed class DomainException(int statusCode, string code, string message, IDictionary<string, string[]>? errors = null) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public string Code { get; } = code;
    public IDictionary<string, string[]>? Errors { get; } = errors;
    public static DomainException BadRequest(string message, string code = "invalid_request", IDictionary<string, string[]>? errors = null) => new(400, code, message, errors);
    public static DomainException Unauthorized(string message = "خطای احراز هویت", string code = "unauthenticated") => new(401, code, message);
    public static DomainException Forbidden(string message = "خطا در دسترسی", string code = "forbidden") => new(403, code, message);
    public static DomainException NotFound(string message = "یافت نشد", string code = "not_found") => new(404, code, message);
    public static DomainException Conflict(string message, string code = "conflict") => new(409, code, message);
    public static DomainException Domain(string message, string code = "domain_error", IDictionary<string, string[]>? errors = null) => new(422, code, message, errors);
}

public static class ApiJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { PropertyNameCaseInsensitive = true };
}

public sealed class ApiExceptionMiddleware(RequestDelegate next, ILogger<ApiExceptionMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext ctx)
    {
        try { await next(ctx); }
        catch (DomainException ex)
        {
            if (!ctx.Response.HasStarted) await WriteProblem(ctx, ex.StatusCode, ex.Code, ex.Message, ex.Errors);
        }
        catch (OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested) { }
        catch (Exception ex)
        {
            var traceId = Activity.Current?.TraceId.ToString() ?? ctx.TraceIdentifier;
            logger.LogError(ex, "Unhandled WebGIS error {TraceId} on {Path}", traceId, ctx.Request.Path);
            if (!ctx.Response.HasStarted) await WriteProblem(ctx, 500, "server_error", "خطایی در سرور رخ داده است");
        }
    }

    public static async Task WriteProblem(HttpContext ctx, int status, string code, string detail, IDictionary<string, string[]>? errors = null)
    {
        if (ctx.Response.HasStarted) return;
        ctx.Response.Clear();
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/problem+json; charset=utf-8";
        var correlationId = Activity.Current?.TraceId.ToString() ?? ctx.TraceIdentifier;
        var payload = new Dictionary<string, object?>
        {
            ["type"] = "about:blank", ["title"] = detail, ["status"] = status, ["detail"] = detail, ["code"] = code,
            ["traceId"] = correlationId, ["correlationId"] = correlationId
        };
        if (errors is not null) payload["errors"] = errors;
        await ctx.Response.WriteAsync(JsonSerializer.Serialize(payload, ApiJson.Options));
    }
}

public static class Crypto
{
    public static string Sha256(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
    public static string Hmac(string value, string key)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(key));
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(value)));
    }
    public static bool FixedEquals(string a, string b)
    {
        var x = Encoding.UTF8.GetBytes(a); var y = Encoding.UTF8.GetBytes(b);
        return x.Length == y.Length && CryptographicOperations.FixedTimeEquals(x, y);
    }
    public static string NewToken(int bytes = 32) => Convert.ToHexString(RandomNumberGenerator.GetBytes(bytes));
}

public static class ClaimExtensions
{
    public static Guid UserId(this ClaimsPrincipal p)
    {
        var v = p.FindFirst("sub")?.Value ?? p.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(v, out var id) ? id : throw DomainException.Unauthorized();
    }
    public static Guid SessionId(this ClaimsPrincipal p)
    {
        var v = p.FindFirst("sid")?.Value;
        return Guid.TryParse(v, out var id) ? id : throw DomainException.Unauthorized("نشست معتبر نیست");
    }
    public static string Username(this ClaimsPrincipal p) => p.FindFirst("preferred_username")?.Value ?? p.FindFirst("name")?.Value ?? p.Identity?.Name ?? "";
    public static string DisplayName(this ClaimsPrincipal p) => p.FindFirst("display_name")?.Value ?? p.FindFirst("name")?.Value ?? p.Username();
}

public static class SafeUrl
{
    public static string Local(string? value, string fallback = "/app/map")
    {
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        if (!value.StartsWith('/') || value.StartsWith("//") || value.StartsWith("/\\")) return fallback;
        return value;
    }
}
