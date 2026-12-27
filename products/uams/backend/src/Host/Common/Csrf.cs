using System.Security.Cryptography;
using System.Text;
using Uams.Host.Modules.Audit;

namespace Uams.Host.Common;

public static class Csrf
{
    public const string CookieName = "uams_csrf";
    public const string HeaderName = "X-CSRF-Token";

    public static string Issue(HttpContext context)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        context.Response.Cookies.Append(CookieName, token, CookieOptions(context));
        return token;
    }

    public static CookieOptions CookieOptions(HttpContext context) => new()
    {
        HttpOnly = false,
        Secure = context.Request.IsHttps || !context.Request.Host.Host.Contains("localhost", StringComparison.OrdinalIgnoreCase) && !context.Request.Host.Host.Contains("127.0.0.1"),
        SameSite = SameSiteMode.Lax,
        Path = "/",
        IsEssential = true
    };
}

public sealed class CsrfMiddleware(RequestDelegate next)
{
    private static readonly HashSet<string> SafeMethods = new(StringComparer.OrdinalIgnoreCase) { "GET", "HEAD", "OPTIONS", "TRACE" };
    private static readonly string[] AnonymousAuthPaths =
    [
        "/api/v1/auth/login", "/api/v1/auth/login/otp", "/api/v1/auth/captcha", "/api/v1/auth/csrf", "/api/v1/auth/login-context"
    ];

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.User.Identity?.IsAuthenticated == true &&
            context.Request.Path.StartsWithSegments("/api/v1") &&
            !SafeMethods.Contains(context.Request.Method) &&
            !AnonymousAuthPaths.Any(p => context.Request.Path.Equals(p, StringComparison.OrdinalIgnoreCase)))
        {
            var cookie = context.Request.Cookies[Csrf.CookieName];
            var header = context.Request.Headers[Csrf.HeaderName].ToString();
            if (string.IsNullOrEmpty(cookie) || string.IsNullOrEmpty(header) || !SecurityHashing.FixedEquals(cookie, header))
            {
                await ApiExceptionMiddleware.WriteProblem(context, StatusCodes.Status403Forbidden, "csrf_invalid", "خطا در دسترسی: نشانه ضدجعل درخواست معتبر نیست");
                return;
            }
        }
        await next(context);
    }
}
