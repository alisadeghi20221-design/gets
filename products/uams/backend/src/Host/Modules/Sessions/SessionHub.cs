using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Uams.Host.Modules.Sessions;

[Authorize]
public sealed class SessionHub(SessionService sessions) : Hub
{
    public override async Task OnConnectedAsync()
    {
        var sidText = Context.User?.FindFirst("sid")?.Value;
        if (!Guid.TryParse(sidText, out var sid))
        {
            Context.Abort();
            return;
        }
        var validation = await sessions.ValidateAsync(sid, touchActivity: false, Context.ConnectionAborted);
        if (!validation.Valid)
        {
            Context.Abort();
            return;
        }
        await Groups.AddToGroupAsync(Context.ConnectionId, SessionService.GroupName(sid), Context.ConnectionAborted);
        await base.OnConnectedAsync();
    }
}
