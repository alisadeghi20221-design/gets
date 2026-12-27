using Microsoft.EntityFrameworkCore;
using Uams.Host.Data;
using Uams.Host.Modules.Audit;
using Uams.Host.Modules.Configuration;

namespace Uams.Host.Modules.Sessions;

public sealed class SessionJanitorService(IServiceScopeFactory scopeFactory, ILogger<SessionJanitorService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(60));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await SweepAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Session janitor sweep failed"); }
            try { await timer.WaitForNextTickAsync(stoppingToken); } catch (OperationCanceledException) { break; }
        }
    }

    private async Task SweepAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<UamsDbContext>();
        var settings = await scope.ServiceProvider.GetRequiredService<SettingsService>().GetAsync(ct);
        var sessions = scope.ServiceProvider.GetRequiredService<SessionService>();
        var audit = scope.ServiceProvider.GetRequiredService<AuditLedgerService>();
        var now = DateTime.UtcNow;
        var idleCutoff = now.AddMinutes(-settings.IdleTimeoutMinutes);
        var candidates = await db.Sessions.Include(x => x.User)
            .Where(x => x.TerminatedAtUtc == null && (x.ExpiresAtUtc <= now || x.LastActivityAtUtc <= idleCutoff ||
                ((!x.User!.IsSuperAdmin && !x.User.IsActive) || (!x.User.IsSuperAdmin && x.User.ExpiresAtUtc != null && x.User.ExpiresAtUtc <= now))))
            .ToListAsync(ct);
        if (candidates.Count == 0) return;
        List<RevokedNotice> notices = [];
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        foreach (var session in candidates)
        {
            string reason;
            if (!session.User!.IsSuperAdmin && !session.User.IsActive) reason = SessionReasons.SecurityRevoked;
            else if (!session.User.IsSuperAdmin && session.User.ExpiresAtUtc is not null && session.User.ExpiresAtUtc <= now) reason = SessionReasons.Expired;
            else if (session.ExpiresAtUtc <= now) reason = SessionReasons.Expired;
            else reason = SessionReasons.Inactivity;
            var notice = await sessions.TerminateAsync(session, reason, ct);
            if (notice is not null) notices.Add(notice);
        }
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        await sessions.NotifyAsync(notices);
    }
}

public sealed class DailyAccessRefreshService(IServiceScopeFactory scopeFactory, ILogger<DailyAccessRefreshService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(24));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<UamsDbContext>();
                var authz = scope.ServiceProvider.GetRequiredService<Modules.Authorization.AuthorizationService>();
                var subsystemIds = await db.Subsystems.AsNoTracking().Select(x => x.Id).ToListAsync(stoppingToken);
                var count = await authz.RefreshAllAsync(subsystemIds, stoppingToken);
                logger.LogInformation("Daily access refresh completed for {Count} user/subsystem pairs", count);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Daily access refresh failed"); }
            try { await timer.WaitForNextTickAsync(stoppingToken); } catch (OperationCanceledException) { break; }
        }
    }
}
