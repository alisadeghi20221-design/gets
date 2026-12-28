using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WebGis.Host.Common;
using WebGis.Host.Data;
using WebGis.Host.Gateway;

namespace WebGis.Host.Modules.Basemap;

public sealed record BasemapCatalogLevel(
    int Level, double Resolution, double[] Origin, int[] TileSize, int[] MatrixSize, long[] Limits);

public sealed record BasemapCatalogItem(
    Guid Id, long Revision, string Title, int SortOrder, string Protocol, string Crs, double[] Extent,
    IReadOnlyList<BasemapCatalogLevel> Levels, string Attribution, bool AllowPrint);

public sealed class BasemapCatalogService(BasemapRegistry registry, WebGisDbContext db)
{
    public static List<string> RequiredActivities(IEnumerable<BasemapPolicy> policies) =>
        policies.SelectMany(p => p.RequiredActivities).Prepend("WebGIS.Map.View").Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public async Task<List<BasemapCatalogItem>> GetAuthorizedAsync(WebGisAuthz authz, CancellationToken ct)
    {
        var policies = registry.Policies.ToList();
        var decisions = await authz.DecideAsync(RequiredActivities(policies), ct);
        if (!decisions.TryGetValue("WebGIS.Map.View", out var canView) || !canView)
            throw DomainException.Forbidden("خطا در دسترسی: شما مجوز لازم برای این عملیات را در WebGIS ندارید");
        var allowedPolicies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var policy in policies)
            if (policy.RequiredActivities.All(a => decisions.TryGetValue(a, out var allowed) && allowed))
                allowedPolicies.Add(policy.Key);

        var sources = await db.BasemapSources.AsNoTracking()
            .Where(s => s.State == "active" && s.PublishedRevision != null).ToListAsync(ct);
        if (sources.Count == 0) return [];
        var sourceIds = sources.Select(s => s.Id).ToList();
        var revisions = await db.BasemapRevisions.AsNoTracking().Where(r => sourceIds.Contains(r.SourceId)).ToListAsync(ct);
        var revisionMap = revisions.ToDictionary(r => (r.SourceId, r.Revision));
        var items = new List<BasemapCatalogItem>();
        foreach (var source in sources)
        {
            if (!allowedPolicies.Contains(revisionMap.GetValueOrDefault((source.Id, source.PublishedRevision!.Value))?.PolicyKey ?? "")) continue;
            if (!revisionMap.TryGetValue((source.Id, source.PublishedRevision.Value), out var revision)) continue;
            var item = ToCatalogItem(revision);
            if (item is not null) items.Add(item);
        }
        return items.OrderBy(i => i.SortOrder).ThenBy(i => i.Id).ToList();
    }

    public BasemapCatalogItem? ToCatalogItem(BasemapRevision revision)
    {
        BasemapGridDocument? grid;
        try { grid = JsonSerializer.Deserialize<BasemapGridDocument>(revision.GridJson, BasemapDomain.StorageJson); }
        catch (JsonException) { return null; }
        if (grid is null) return null;
        return new BasemapCatalogItem(
            revision.SourceId, revision.Revision, revision.Title, revision.SortOrder, revision.Protocol, revision.Crs,
            revision.Extent.ToArray(),
            grid.Levels.Select(l => new BasemapCatalogLevel(l.Level, l.Resolution, l.Origin.ToArray(), l.TileSize.ToArray(), l.MatrixSize.ToArray(), l.Limits.ToArray())).ToList(),
            revision.Attribution, revision.AllowPrint);
    }
}
