using System.Security.Claims;

namespace Uams.Host.Common;

public static class UamsClaims
{
    public static Guid UserId(this ClaimsPrincipal principal)
    {
        var value = principal.FindFirst("sub")?.Value ?? principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(value, out var id) ? id : throw DomainException.Unauthorized("خطای احراز هویت");
    }

    public static Guid SessionId(this ClaimsPrincipal principal)
    {
        var value = principal.FindFirst("sid")?.Value;
        return Guid.TryParse(value, out var id) ? id : throw DomainException.Unauthorized("خطای احراز هویت");
    }

    public static Guid SubsystemId(this ClaimsPrincipal principal)
    {
        var value = principal.FindFirst("subsystem_id")?.Value;
        return Guid.TryParse(value, out var id) ? id : throw DomainException.Unauthorized("خطای احراز هویت");
    }

    public static string UserName(this ClaimsPrincipal principal) => principal.FindFirst("name")?.Value ?? "";
    public static bool IsSuperAdminClaim(this ClaimsPrincipal principal) => principal.FindFirst("is_super_admin")?.Value == "true";

    public static ClaimsPrincipal ToPrincipal(Modules.Identity.CompleteLogin login)
    {
        var claims = new List<Claim>
        {
            new("sub", login.UserId.ToString()),
            new(ClaimTypes.NameIdentifier, login.UserId.ToString()),
            new("name", login.Username),
            new(ClaimTypes.Name, login.Username),
            new("display_name", login.DisplayName),
            new("sid", login.SessionId.ToString()),
            new("subsystem_id", login.SubsystemId.ToString()),
            new("subsystem", login.SubsystemCode),
            new("is_super_admin", login.IsSuperAdmin ? "true" : "false")
        };
        return new ClaimsPrincipal(new ClaimsIdentity(claims, Microsoft.AspNetCore.Identity.IdentityConstants.ApplicationScheme));
    }
}
