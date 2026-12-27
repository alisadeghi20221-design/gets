using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Uams.Host.Common;
using Uams.Host.Data;
using Uams.Host.Modules.Audit;
using Uams.Host.Modules.Sessions;

namespace Uams.Host.Pages;

public sealed class LoginModel(
    UamsDbContext db,
    SessionService sessions,
    AuditLedgerService audit,
    ILogger<LoginModel> logger) : PageModel
{
    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            // Returning to the login page ends the previous panel session (U§9.1).
            var sidText = User.FindFirst("sid")?.Value;
            if (Guid.TryParse(sidText, out var sid))
            {
                var notices = new List<RevokedNotice>();
                await using (var tx = await db.Database.BeginTransactionAsync(ct))
                {
                    var session = await db.Sessions.FirstOrDefaultAsync(x => x.Id == sid, ct);
                    if (session is not null)
                    {
                        var notice = await sessions.TerminateAsync(session, SessionReasons.BackToLogin, ct);
                        if (notice is not null) notices.Add(notice);
                    }
                    await tx.CommitAsync(ct);
                }
                try { await audit.FlushCheckpointsAsync(ct); } catch (Exception ex) { logger.LogWarning(ex, "Checkpoint flush failed"); }
                await sessions.NotifyAsync(notices);
            }
            await HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
            Response.Cookies.Delete(Csrf.CookieName, new CookieOptions { Path = "/" });
            return Redirect(Request.Path + Request.QueryString);
        }
        Response.Headers.CacheControl = "no-store";
        return Page();
    }
}
