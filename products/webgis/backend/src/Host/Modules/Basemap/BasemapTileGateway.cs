using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WebGis.Host.Common;
using WebGis.Host.Data;
using WebGis.Host.Gateway;

namespace WebGis.Host.Modules.Basemap;

public sealed record BasemapTileResult(byte[] Bytes, string ContentType, bool NoContent);

public sealed class BasemapTileGateway(
    BasemapRegistry registry,
    BasemapUpstreamClient upstream,
    BasemapTileCache cache,
    BasemapMetrics metrics,
    BasemapUpstreamGate gate,
    WebGisDbContext db)
{
    private readonly ConcurrentDictionary<string, Lazy<Task<BasemapFetchedTile>>> _inflight = new(StringComparer.Ordinal);

    public async Task<BasemapTileResult> GetTileAsync(
        Guid sourceId, string? revisionText, string? levelText, string? colText, string? rowText,
        WebGisAuthz authz, Guid userId, CancellationToken ct)
    {
        if (!BasemapDomain.TryParseStrictLong(revisionText, out var requestedRevision) || requestedRevision <= 0 ||
            !BasemapDomain.TryParseStrictLong(levelText, out var level) || !BasemapDomain.TryParseStrictLong(colText, out var col) ||
            !BasemapDomain.TryParseStrictLong(rowText, out var row) || level > int.MaxValue)
        {
            await authz.RequireAsync("WebGIS.Map.View", ct);
            throw DomainException.BadRequest("مختصات کاشی نامعتبر است", "tile_coordinates_invalid");
        }

        var source = await db.BasemapSources.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sourceId, ct);
        if (source is null)
        {
            await authz.RequireAsync("WebGIS.Map.View", ct);
            throw DomainException.NotFound("منبع نقشه پایه یافت نشد", "basemap_not_found");
        }
        if (source.State != "active" || source.PublishedRevision is null)
        {
            await authz.RequireAsync("WebGIS.Map.View", ct);
            throw DomainException.NotFound("منبع نقشه پایه یافت نشد", "basemap_not_found");
        }
        var liveRevision = await db.BasemapRevisions.AsNoTracking()
            .FirstOrDefaultAsync(r => r.SourceId == sourceId && r.Revision == source.PublishedRevision.Value, ct);
        if (liveRevision is null)
        {
            await authz.RequireAsync("WebGIS.Map.View", ct);
            throw new DomainException(503, "basemap_state_invalid", "وضعیت منبع نقشه پایه معتبر نیست");
        }
        var policy = registry.FindPolicy(liveRevision.PolicyKey);
        var activities = (policy?.RequiredActivities ?? []).Append("WebGIS.Map.View").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var decisions = await authz.DecideAsync(activities, ct);
        if (!decisions.TryGetValue("WebGIS.Map.View", out var canView) || !canView || policy is null ||
            !policy.RequiredActivities.All(a => decisions.TryGetValue(a, out var allowed) && allowed))
            throw DomainException.Forbidden("خطا در دسترسی: شما مجوز لازم برای مشاهده این نقشه پایه را ندارید");

        if (source.PublishedRevision.Value != requestedRevision)
            throw DomainException.Conflict("نسخه نقشه پایه منقضی شده است؛ کاتالوگ را تازه‌سازی کنید", "basemap_revision_expired");

        var connection = registry.FindConnection(liveRevision.ConnectionKey);
        if (connection is null)
            throw new DomainException(503, "basemap_connection_unavailable", "سرویس نقشه پایه در دسترس نیست");
        if (!string.Equals(BasemapSettingsBuilder.ComputeFingerprint(liveRevision, connection), liveRevision.Fingerprint, StringComparison.Ordinal))
            throw new DomainException(503, "basemap_connection_changed", "پیکربندی اتصال نقشه پایه تغییر کرده است؛ نسخه جدید باید آزمون و منتشر شود");

        BasemapGridDocument? grid;
        try { grid = JsonSerializer.Deserialize<BasemapGridDocument>(liveRevision.GridJson, BasemapDomain.StorageJson); }
        catch (JsonException) { grid = null; }
        if (grid is null || level < 0 || level >= grid.Levels.Count)
            throw DomainException.BadRequest("سطح کاشی درخواستی معتبر نیست", "tile_level_invalid");
        if (!BasemapDomain.TryGetAllowedTile(grid, liveRevision.Extent, level, col, row))
            throw DomainException.BadRequest("کاشی درخواستی خارج از محدوده مجاز منبع است", "tile_out_of_range");

        var stopwatch = Stopwatch.StartNew();
        var cacheAllowed = liveRevision.AllowCache && policy.AllowSharedCache;
        var cacheKey = BasemapTileCache.BuildKey(sourceId, liveRevision.Revision, liveRevision.Fingerprint, (int)level, col, row);
        if (cacheAllowed)
        {
            var storedSettings = await db.BasemapSettings.AsNoTracking().FirstOrDefaultAsync(ct);
            cache.Configure(
                storedSettings?.TtlSeconds ?? registry.Options.Cache.TtlSeconds,
                storedSettings?.MaxBytes ?? registry.Options.Cache.MaxBytes);
        }
        if (cacheAllowed && cache.TryGet(cacheKey, out var cached))
        {
            metrics.RecordLookup(hit: true);
            metrics.RecordWarm(stopwatch.Elapsed.TotalMilliseconds);
            return new BasemapTileResult(cached.Bytes, cached.ContentType, cached.NoContent);
        }
        metrics.RecordLookup(hit: false);
        var scopeKey = cacheAllowed ? cacheKey : cacheKey + ":user:" + userId.ToString("N");
        var fetched = await CoalesceAsync(scopeKey, async () =>
        {
            var cold = Stopwatch.StartNew();
            try
            {
                using var lease = await gate.AcquireAsync(CancellationToken.None);
                var tile = await upstream.FetchTileAsync(connection, liveRevision, (int)level, col, row, CancellationToken.None);
                if (cacheAllowed) cache.Set(cacheKey, new CachedBasemapTile(tile.Bytes, tile.ContentType, tile.NoContent));
                return tile;
            }
            catch (BasemapUpstreamException ex)
            {
                if (ex.StatusCode == 504) metrics.RecordTimeout();
                else if (ex.StatusCode != 429) metrics.RecordSourceError();
                throw;
            }
            finally
            {
                metrics.RecordCold(cold.Elapsed.TotalMilliseconds);
            }
        }, ct);
        return new BasemapTileResult(fetched.Bytes, fetched.ContentType, fetched.NoContent);
    }

    private async Task<BasemapFetchedTile> CoalesceAsync(string key, Func<Task<BasemapFetchedTile>> factory, CancellationToken ct)
    {
        var candidate = new Lazy<Task<BasemapFetchedTile>>(async () =>
        {
            try { return await factory(); }
            finally { _inflight.TryRemove(key, out _); }
        }, LazyThreadSafetyMode.ExecutionAndPublication);
        var actual = _inflight.GetOrAdd(key, candidate);
        try
        {
            return await actual.Value.WaitAsync(ct);
        }
        catch (BasemapUpstreamException ex)
        {
            if (ex.StatusCode == 429) throw new DomainException(429, ex.Code, ex.SafeMessage);
            if (ex.StatusCode is 400 or 502 or 503 or 504) throw new DomainException(ex.StatusCode, ex.Code, ex.SafeMessage);
            throw new DomainException(503, ex.Code, ex.SafeMessage);
        }
    }
}
