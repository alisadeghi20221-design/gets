using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using WebGis.Host.Common;
using WebGis.Host.Data;
using WebGis.Host.Gateway;

namespace WebGis.Host.Modules;

public sealed record TraceRequest(Guid? NetworkId, string Mode, Guid FromFeatureId, Guid? ToFeatureId = null);
public sealed record SetFlowRequest(List<Guid>? SourceFeatureIds = null);
public sealed record BuildNetworkRequest(List<Guid>? SourceTypeIds = null, List<Guid>? SourceFeatureIds = null, double? SnapToleranceMeters = null);

public static class NetworkModule
{
    public static IEndpointRouteBuilder MapNetworkEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/networks", ListNetworks).RequireAuthorization();
        app.MapGet("/api/v1/networks/{networkId:guid}/flow", GetLastFlow).RequireAuthorization();
        app.MapPost("/api/v1/networks/{networkId:guid}/set-flow", SetFlow).RequireAuthorization();
        app.MapPost("/api/v1/networks/{networkId:guid}/build", BuildNetwork).RequireAuthorization();
        app.MapDelete("/api/v1/networks/{networkId:guid}/build", DeleteBuild).RequireAuthorization();
        app.MapPost("/api/v1/networks/{networkId:guid}/trace", Trace).RequireAuthorization();
        return app;
    }

    private static async Task<IResult> ListNetworks(HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAnyAsync(ct, "WebGIS.Network.Trace", "WebGIS.Network.SetFlow", "WebGIS.Network.Manage");
        var definitions = await db.NetworkDefinitions.AsNoTracking().Where(n => n.Enabled).OrderBy(n => n.Title).ToListAsync(ct);
        var allMembers = await db.NetworkMembers.AsNoTracking().Where(m => m.Enabled).ToListAsync(ct);
        var flows = await db.NetworkFlowResults.AsNoTracking().ToDictionaryAsync(x => x.NetworkId, ct);
        var flowSourceIdList = flows.Values.SelectMany(f => ParseGuids(f.SourceFeatureIdsJson)).ToList();
        var accessibleFeatureIds = await AccessibleFeatureIdsAsync(db, authz, allMembers.Select(m => m.FeatureId).Concat(flowSourceIdList), ct);
        allMembers = allMembers.Where(m => accessibleFeatureIds.Contains(m.FeatureId)).ToList();
        var reference = await db.ReferenceRevisions.AsNoTracking().FirstAsync(ct);
        var builds = await db.NetworkBuildResults.AsNoTracking().ToDictionaryAsync(x => x.NetworkId, ct);
        var buildDtos = new Dictionary<Guid, object>();
        foreach (var definition in definitions)
            if (builds.TryGetValue(definition.Id, out var build))
                buildDtos[definition.Id] = await BuildDtoAsync(build, reference.CurrentRevision, db, authz, ct);
        return Results.Ok(new
        {
            items = definitions.Select(n => new
            {
                n.Id, n.Code, n.Title, n.Description, memberCount = allMembers.Count(m => m.NetworkId == n.Id),
                flowRevision = flows.GetValueOrDefault(n.Id)?.ReferenceRevision, flowComputedAtUtc = flows.GetValueOrDefault(n.Id)?.ComputedAtUtc,
                flowStale = flows.GetValueOrDefault(n.Id) is { } storedFlow && storedFlow.ReferenceRevision != reference.CurrentRevision,
                flowSourceIds = ParseGuids(flows.GetValueOrDefault(n.Id)?.SourceFeatureIdsJson).Where(accessibleFeatureIds.Contains).ToList(),
                members = allMembers.Where(m => m.NetworkId == n.Id).Select(m => new { m.FeatureId, m.Role, m.FromNodeFeatureId, m.ToNodeFeatureId, m.Enabled }),
                build = buildDtos.GetValueOrDefault(n.Id)
            })
        });
    }

    private static async Task<IResult> SetFlow(Guid networkId, SetFlowRequest? request, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Network.SetFlow", ct);
        if (!await db.NetworkDefinitions.AnyAsync(n => n.Id == networkId && n.Enabled, ct)) throw DomainException.NotFound("تعریف شبکه یافت نشد");
        var builtNetwork = await db.NetworkBuildResults.AsNoTracking().FirstOrDefaultAsync(x => x.NetworkId == networkId, ct);
        if (builtNetwork is not null)
        {
            var builtGraph = JsonSerializer.Deserialize<NetworkGraphDto>(builtNetwork.GraphJson, ApiJson.Options) ?? new NetworkGraphDto();
            var builtReference = await db.ReferenceRevisions.AsNoTracking().FirstAsync(ct);
            await SaveBuiltFlowAsync(db, networkId, builtReference, builtGraph, ct);
            var storedBuiltFlow = await db.NetworkFlowResults.AsNoTracking().FirstAsync(x => x.NetworkId == networkId, ct);
            var builtDirections = JsonSerializer.Deserialize<Dictionary<string, string>>(storedBuiltFlow.DirectionsJson, ApiJson.Options) ?? [];
            return await FlowResponseAsync(networkId, storedBuiltFlow, builtDirections, ParseGuids(storedBuiltFlow.SourceFeatureIdsJson), builtReference.CurrentRevision, authz, db, ct);
        }
        var members = await db.NetworkMembers.AsNoTracking().Where(m => m.NetworkId == networkId && m.Enabled).ToListAsync(ct);
        var edges = members.Where(m => m.Role == "Edge" && m.FromNodeFeatureId is not null && m.ToNodeFeatureId is not null).ToList();
        var requestedSources = (request?.SourceFeatureIds ?? []).Where(id => id != Guid.Empty).Distinct().ToList();
        HashSet<Guid> sources;
        if (requestedSources.Count > 0)
        {
            var nodeIds = members.Where(m => m.Role != "Edge").Select(m => m.FeatureId).ToHashSet();
            var accessibleRequested = await AccessibleFeatureIdsAsync(db, authz, requestedSources, ct);
            if (requestedSources.Any(id => !accessibleRequested.Contains(id)))
                throw DomainException.Forbidden("به تجهیز انتخاب‌شده به‌عنوان منبع دسترسی ندارید", "source_forbidden");
            if (requestedSources.Any(id => !nodeIds.Contains(id)))
                throw DomainException.Domain("تجهیز منبع باید یکی از گره‌های همین شبکه باشد", "source_not_in_network");
            sources = requestedSources.ToHashSet();
        }
        else
        {
            sources = members.Where(m => m.Role == "Source").Select(m => m.FeatureId).ToHashSet();
        }
        var directions = edges.ToDictionary(e => e.FeatureId, _ => "Uninitialized");
        // Multi-source BFS distances; an edge is directed away from the closer source. Equal distances mean converging flow.
        var distances = new Dictionary<Guid, int>();
        var queue = new Queue<Guid>();
        foreach (var source in sources) { distances[source] = 0; queue.Enqueue(source); }
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            foreach (var edge in edges)
            {
                var other = edge.FromNodeFeatureId == node ? edge.ToNodeFeatureId : edge.ToNodeFeatureId == node ? edge.FromNodeFeatureId : null;
                if (other is null || distances.ContainsKey(other.Value)) continue;
                distances[other.Value] = distances[node] + 1;
                queue.Enqueue(other.Value);
            }
        }
        foreach (var edge in edges)
        {
            var from = edge.FromNodeFeatureId!.Value; var to = edge.ToNodeFeatureId!.Value;
            var hasFrom = distances.TryGetValue(from, out var fromDistance);
            var hasTo = distances.TryGetValue(to, out var toDistance);
            if (!hasFrom && !hasTo) directions[edge.FeatureId] = "Uninitialized";
            else if (hasFrom && !hasTo) directions[edge.FeatureId] = "WithDigitized";
            else if (!hasFrom && hasTo) directions[edge.FeatureId] = "AgainstDigitized";
            else if (fromDistance < toDistance) directions[edge.FeatureId] = "WithDigitized";
            else if (toDistance < fromDistance) directions[edge.FeatureId] = "AgainstDigitized";
            else directions[edge.FeatureId] = "Indeterminate";
        }
        // Deterministic edge ordering in the stored result.
        var ordered = edges.OrderBy(e => e.FeatureId).ToDictionary(e => e.FeatureId.ToString(), e => directions[e.FeatureId]);
        var reference = await db.ReferenceRevisions.AsNoTracking().FirstAsync(ct);
        var existing = await db.NetworkFlowResults.FirstOrDefaultAsync(x => x.NetworkId == networkId, ct);
        if (existing is null)
        {
            existing = new NetworkFlowResult { NetworkId = networkId };
            db.NetworkFlowResults.Add(existing);
        }
        existing.ReferenceRevision = reference.CurrentRevision;
        existing.ComputedAtUtc = DateTime.UtcNow;
        existing.DirectionsJson = JsonSerializer.Serialize(ordered, ApiJson.Options);
        existing.SourceFeatureIdsJson = JsonSerializer.Serialize(sources.OrderBy(id => id).ToList(), ApiJson.Options);
        await db.SaveChangesAsync(ct);
        var visibleEdgeIds = await AccessibleFeatureIdsAsync(db, authz, edges.Select(e => e.FeatureId), ct);
        var visibleSources = await AccessibleFeatureIdsAsync(db, authz, sources, ct);
        var visibleDirections = directions.Where(kv => visibleEdgeIds.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
        var uninitialized = visibleDirections.Values.Count(v => v == "Uninitialized");
        var indeterminate = visibleDirections.Values.Count(v => v == "Indeterminate");
        var diagnostics = new List<string>();
        if (visibleSources.Count == 0) diagnostics.Add("NoSource: هیچ گره مبدأ قابل دسترسی در این شبکه وجود ندارد");
        if (uninitialized > 0) diagnostics.Add($"Uninitialized: {uninitialized} یال از هیچ مبدأی قابل دسترسی نیست");
        if (indeterminate > 0) diagnostics.Add($"Indeterminate: جهت {indeterminate} یال به‌دلیل تعارض جریان نامعین است");
        return Results.Ok(new
        {
            jobId = Guid.NewGuid(), networkId, referenceRevision = reference.CurrentRevision, computedAtUtc = existing.ComputedAtUtc,
            directions = visibleDirections.OrderBy(kv => kv.Key).Select(kv => new { featureId = kv.Key, direction = kv.Value, status = kv.Value == "Uninitialized" ? "Uninitialized" : "Solved" }),
            sourceFeatureIds = visibleSources.OrderBy(id => id).ToList(), stale = false,
            diagnostics
        });
    }

    private static async Task<IResult> GetLastFlow(Guid networkId, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAnyAsync(ct, "WebGIS.Network.Trace", "WebGIS.Network.SetFlow", "WebGIS.Network.Manage");
        if (!await db.NetworkDefinitions.AnyAsync(n => n.Id == networkId && n.Enabled, ct)) throw DomainException.NotFound("تعریف شبکه یافت نشد");
        var stored = await db.NetworkFlowResults.AsNoTracking().FirstOrDefaultAsync(x => x.NetworkId == networkId, ct)
            ?? throw DomainException.NotFound("هنوز نتیجه آنالیزی برای این شبکه ذخیره نشده است", "flow_not_found");
        var reference = await db.ReferenceRevisions.AsNoTracking().FirstAsync(ct);
        var directions = JsonSerializer.Deserialize<Dictionary<string, string>>(stored.DirectionsJson, ApiJson.Options) ?? [];
        var edgeIds = directions.Keys.Select(key => Guid.TryParse(key, out var id) ? id : Guid.Empty).Where(id => id != Guid.Empty).ToList();
        var visibleEdgeIds = await AccessibleFeatureIdsAsync(db, authz, edgeIds, ct);
        var visibleDirections = directions.Where(kv => Guid.TryParse(kv.Key, out var id) && visibleEdgeIds.Contains(id)).ToDictionary(kv => kv.Key, kv => kv.Value);
        var sources = ParseGuids(stored.SourceFeatureIdsJson);
        var visibleSources = await AccessibleFeatureIdsAsync(db, authz, sources, ct);
        var uninitialized = visibleDirections.Values.Count(v => v == "Uninitialized");
        var indeterminate = visibleDirections.Values.Count(v => v == "Indeterminate");
        var diagnostics = new List<string>();
        if (visibleSources.Count == 0) diagnostics.Add("NoSource: هیچ گره مبدأ قابل دسترسی در این شبکه وجود ندارد");
        if (uninitialized > 0) diagnostics.Add($"Uninitialized: {uninitialized} یال از هیچ مبدأی قابل دسترسی نیست");
        if (indeterminate > 0) diagnostics.Add($"Indeterminate: جهت {indeterminate} یال به‌دلیل تعارض جریان نامعین است");
        return Results.Ok(new
        {
            networkId, referenceRevision = stored.ReferenceRevision, computedAtUtc = stored.ComputedAtUtc,
            stale = stored.ReferenceRevision != reference.CurrentRevision,
            directions = visibleDirections.OrderBy(kv => kv.Key).Select(kv => new { featureId = kv.Key, direction = kv.Value, status = kv.Value == "Uninitialized" ? "Uninitialized" : "Solved" }),
            sourceFeatureIds = visibleSources.OrderBy(id => id).ToList(), diagnostics
        });
    }

    private static async Task<IResult> BuildNetwork(Guid networkId, BuildNetworkRequest? request, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Network.Manage", ct);
        if (!await db.NetworkDefinitions.AnyAsync(n => n.Id == networkId && n.Enabled, ct)) throw DomainException.NotFound("تعریف شبکه یافت نشد");
        var types = await db.EntityTypes.AsNoTracking().ToDictionaryAsync(t => t.Id, ct);
        var sourceTypeIds = (request?.SourceTypeIds ?? []).Where(id => id != Guid.Empty).Distinct().ToList();
        var requestedSourceFeatureIds = (request?.SourceFeatureIds ?? []).Where(id => id != Guid.Empty).Distinct().ToList();
        if (sourceTypeIds.Count == 0 && requestedSourceFeatureIds.Count == 0)
        {
            sourceTypeIds = types.Values
                .Where(t => t.Code.Equals("substation", StringComparison.OrdinalIgnoreCase) || (t.Title.Contains("پست") && !t.GeometryKind.Equals("LineString", StringComparison.OrdinalIgnoreCase)))
                .Select(t => t.Id).Distinct().ToList();
            if (sourceTypeIds.Count == 0) throw DomainException.BadRequest("نوع تجهیزات منبع (مثلاً پست انتقال) را انتخاب کنید", "source_type_required");
        }
        foreach (var typeId in sourceTypeIds)
        {
            if (!types.TryGetValue(typeId, out var sourceType)) throw DomainException.BadRequest("نوع تجهیزات منبع انتخاب‌شده یافت نشد");
            if (sourceType.GeometryKind.Equals("LineString", StringComparison.OrdinalIgnoreCase))
                throw DomainException.BadRequest("خطوط نمی‌توانند نوع تجهیز منبع باشند؛ تجهیزات نقطه‌ای یا پستی را انتخاب کنید", "invalid_source_type");
        }
        var heads = await db.FeatureHeads.AsNoTracking().ToListAsync(ct);
        foreach (var featureId in requestedSourceFeatureIds)
        {
            var source = heads.FirstOrDefault(h => h.Id == featureId) ?? throw DomainException.BadRequest("تجهیز منبع انتخاب‌شده یافت نشد");
            if (source.Geom is LineString || (types.TryGetValue(source.TypeId, out var sourceType) && sourceType.GeometryKind.Equals("LineString", StringComparison.OrdinalIgnoreCase)))
                throw DomainException.BadRequest("تجهیز منبع باید نقطه‌ای یا پلیگونی باشد", "invalid_source_equipment");
        }
        var tolerance = Math.Clamp(request?.SnapToleranceMeters ?? 150d, 0d, 10_000d);
        var graph = NetworkGraphBuilder.Build(heads, types, sourceTypeIds, requestedSourceFeatureIds, tolerance);
        var reference = await db.ReferenceRevisions.AsNoTracking().FirstAsync(ct);
        var now = DateTime.UtcNow;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var build = await db.NetworkBuildResults.FirstOrDefaultAsync(x => x.NetworkId == networkId, ct);
        if (build is null) { build = new NetworkBuildResult { NetworkId = networkId }; db.NetworkBuildResults.Add(build); }
        build.ReferenceRevision = reference.CurrentRevision;
        build.BuiltAtUtc = now;
        build.GraphJson = JsonSerializer.Serialize(graph, ApiJson.Options);
        build.SourceTypeIdsJson = JsonSerializer.Serialize(sourceTypeIds, ApiJson.Options);
        build.SnapToleranceMeters = tolerance;
        await db.SaveChangesAsync(ct);
        await SaveBuiltFlowAsync(db, networkId, reference, graph, ct);
        await tx.CommitAsync(ct);
        return Results.Ok(await BuildDtoAsync(build, reference.CurrentRevision, db, authz, ct));
    }

    private static async Task<IResult> DeleteBuild(Guid networkId, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Network.Manage", ct);
        if (!await db.NetworkDefinitions.AnyAsync(n => n.Id == networkId && n.Enabled, ct)) throw DomainException.NotFound("تعریف شبکه یافت نشد");
        var build = await db.NetworkBuildResults.FirstOrDefaultAsync(x => x.NetworkId == networkId, ct);
        if (build is not null) db.NetworkBuildResults.Remove(build);
        var flow = await db.NetworkFlowResults.FirstOrDefaultAsync(x => x.NetworkId == networkId, ct);
        if (flow is not null) db.NetworkFlowResults.Remove(flow);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<object> BuildDtoAsync(NetworkBuildResult build, long currentRevision, WebGisDbContext db, WebGisAuthz authz, CancellationToken ct)
    {
        var graph = JsonSerializer.Deserialize<NetworkGraphDto>(build.GraphJson, ApiJson.Options) ?? new NetworkGraphDto();
        var accessibleAreas = await AreasModule.AccessibleAreaIdsAsync(db, authz, ct);
        var featureIds = graph.Junctions.Where(j => j.FeatureId is not null).Select(j => j.FeatureId!.Value)
            .Concat(graph.Edges.Select(e => e.FeatureId)).Concat(graph.Sources.Select(s => s.FeatureId)).Distinct().ToList();
        var accessibleFeatureIds = featureIds.Count == 0 ? [] : await db.FeatureHeads.AsNoTracking()
            .Where(f => featureIds.Contains(f.Id) && f.AreaId != null && accessibleAreas.Contains(f.AreaId.Value))
            .Select(f => f.Id).ToHashSetAsync(ct);
        bool JunctionVisible(NetworkJunctionDto junction)
        {
            if (junction.FeatureId is Guid featureId) return accessibleFeatureIds.Contains(featureId);
            return junction.AreaId is Guid areaId && accessibleAreas.Contains(areaId);
        }
        var junctions = graph.Junctions.Where(JunctionVisible).ToList();
        var junctionIds = junctions.Select(j => j.Id).ToHashSet();
        var edges = graph.Edges.Where(e => accessibleFeatureIds.Contains(e.FeatureId) && junctionIds.Contains(e.FromJunctionId) && junctionIds.Contains(e.ToJunctionId)).ToList();
        var sources = graph.Sources.Where(s => accessibleFeatureIds.Contains(s.FeatureId) && junctionIds.Contains(s.JunctionId)).ToList();
        var sourceTypeIds = new List<Guid>();
        try { sourceTypeIds = JsonSerializer.Deserialize<List<Guid>>(build.SourceTypeIdsJson, ApiJson.Options) ?? []; } catch { /* legacy/malformed build metadata */ }
        return new
        {
            builtAtUtc = build.BuiltAtUtc, referenceRevision = build.ReferenceRevision, stale = build.ReferenceRevision != currentRevision,
            snapToleranceMeters = build.SnapToleranceMeters, sourceTypeIds,
            junctionCount = junctions.Count, edgeCount = edges.Count, sourceCount = sources.Count,
            junctions, edges, sources
        };
    }

    private static async Task SaveBuiltFlowAsync(WebGisDbContext db, Guid networkId, ReferenceRevision reference, NetworkGraphDto graph, CancellationToken ct)
    {
        var directions = ComputeGraphDirections(graph);
        var ordered = directions.OrderBy(kv => kv.Key).ToDictionary(kv => kv.Key.ToString(), kv => kv.Value);
        var result = await db.NetworkFlowResults.FirstOrDefaultAsync(x => x.NetworkId == networkId, ct);
        if (result is null) { result = new NetworkFlowResult { NetworkId = networkId }; db.NetworkFlowResults.Add(result); }
        result.ReferenceRevision = reference.CurrentRevision;
        result.ComputedAtUtc = DateTime.UtcNow;
        result.DirectionsJson = JsonSerializer.Serialize(ordered, ApiJson.Options);
        result.SourceFeatureIdsJson = JsonSerializer.Serialize(graph.Sources.Select(s => s.FeatureId).Distinct().OrderBy(id => id).ToList(), ApiJson.Options);
        await db.SaveChangesAsync(ct);
    }

    private static Dictionary<Guid, string> ComputeGraphDirections(NetworkGraphDto graph)
    {
        var junctionIds = graph.Junctions.Select(j => j.Id).ToHashSet();
        var adjacency = new Dictionary<string, List<string>>();
        void AddAdjacent(string a, string b)
        {
            if (!junctionIds.Contains(a) || !junctionIds.Contains(b)) return;
            if (!adjacency.TryGetValue(a, out var list)) adjacency[a] = list = [];
            list.Add(b);
        }
        foreach (var edge in graph.Edges) { AddAdjacent(edge.FromJunctionId, edge.ToJunctionId); AddAdjacent(edge.ToJunctionId, edge.FromJunctionId); }
        var distances = new Dictionary<string, int>();
        var queue = new Queue<string>();
        foreach (var sourceJunction in graph.Sources.Select(s => s.JunctionId).Where(junctionIds.Contains).Distinct())
        {
            distances[sourceJunction] = 0;
            queue.Enqueue(sourceJunction);
        }
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!adjacency.TryGetValue(current, out var neighbors)) continue;
            foreach (var neighbor in neighbors)
            {
                if (distances.ContainsKey(neighbor)) continue;
                distances[neighbor] = distances[current] + 1;
                queue.Enqueue(neighbor);
            }
        }
        var directions = new Dictionary<Guid, string>();
        foreach (var edge in graph.Edges)
        {
            var hasFrom = distances.TryGetValue(edge.FromJunctionId, out var fromDistance);
            var hasTo = distances.TryGetValue(edge.ToJunctionId, out var toDistance);
            directions[edge.FeatureId] = !hasFrom && !hasTo ? "Uninitialized"
                : hasFrom && !hasTo ? "WithDigitized"
                : !hasFrom && hasTo ? "AgainstDigitized"
                : fromDistance < toDistance ? "WithDigitized"
                : toDistance < fromDistance ? "AgainstDigitized"
                : "Indeterminate";
        }
        return directions;
    }

    private static async Task<IResult> FlowResponseAsync(Guid networkId, NetworkFlowResult stored, Dictionary<string, string> directions, List<Guid> sourceFeatureIds, long currentRevision, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        var edgeIds = directions.Keys.Select(key => Guid.TryParse(key, out var id) ? id : Guid.Empty).Where(id => id != Guid.Empty).ToList();
        var visibleEdgeIds = await AccessibleFeatureIdsAsync(db, authz, edgeIds, ct);
        var visibleDirections = directions.Where(kv => Guid.TryParse(kv.Key, out var id) && visibleEdgeIds.Contains(id)).ToDictionary(kv => kv.Key, kv => kv.Value);
        var visibleSources = await AccessibleFeatureIdsAsync(db, authz, sourceFeatureIds, ct);
        var uninitialized = visibleDirections.Values.Count(v => v == "Uninitialized");
        var indeterminate = visibleDirections.Values.Count(v => v == "Indeterminate");
        var diagnostics = new List<string>();
        if (visibleSources.Count == 0) diagnostics.Add("NoSource: هیچ گره مبدأ قابل دسترسی در این شبکه وجود ندارد");
        if (uninitialized > 0) diagnostics.Add($"Uninitialized: {uninitialized} یال از هیچ مبدأی قابل دسترسی نیست");
        if (indeterminate > 0) diagnostics.Add($"Indeterminate: جهت {indeterminate} یال به‌دلیل تعارض جریان نامعین است");
        return Results.Ok(new
        {
            jobId = Guid.NewGuid(), networkId, referenceRevision = stored.ReferenceRevision, computedAtUtc = stored.ComputedAtUtc,
            stale = stored.ReferenceRevision != currentRevision,
            directions = visibleDirections.OrderBy(kv => kv.Key).Select(kv => new { featureId = kv.Key, direction = kv.Value, status = kv.Value == "Uninitialized" ? "Uninitialized" : "Solved" }),
            sourceFeatureIds = visibleSources.OrderBy(id => id).ToList(), diagnostics
        });
    }

    private static List<Guid> ParseGuids(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<Guid>>(json, ApiJson.Options) ?? []; }
        catch { return []; }
    }

    private static async Task<IResult> Trace(Guid networkId, TraceRequest request, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Network.Trace", ct);
        if (!await db.NetworkDefinitions.AnyAsync(n => n.Id == networkId && n.Enabled, ct)) throw DomainException.NotFound("تعریف شبکه یافت نشد");
        var mode = (request.Mode ?? "").Trim();
        if (mode is not ("Connected" or "Path" or "Upstream" or "Downstream")) throw DomainException.BadRequest("حالت تحلیل باید Connected، Path، Upstream یا Downstream باشد");
        var members = await db.NetworkMembers.AsNoTracking().Where(m => m.NetworkId == networkId && m.Enabled).ToListAsync(ct);
        var accessibleFeatureIds = await AccessibleFeatureIdsAsync(db, authz, members.Select(m => m.FeatureId), ct);
        members = members.Where(m => accessibleFeatureIds.Contains(m.FeatureId)).ToList();
        if (!members.Any(m => m.FeatureId == request.FromFeatureId)) throw DomainException.Domain("عارضه شروع در تعریف این شبکه عضو نیست", "not_in_network");
        var edges = members.Where(m => m.Role == "Edge" && m.FromNodeFeatureId is not null && m.ToNodeFeatureId is not null).ToList();
        var nodeIds = members.Where(m => m.Role != "Edge").Select(m => m.FeatureId).ToHashSet();
        var reference = await db.ReferenceRevisions.AsNoTracking().FirstAsync(ct);
        var diagnostics = new List<string>();
        var flowUsed = false;
        var elements = new HashSet<Guid> { request.FromFeatureId };

        if (mode is "Connected" or "Path")
        {
            if (mode == "Path" && request.ToFeatureId is null) throw DomainException.BadRequest("برای تحلیل مسیر، عارضه مقصد اجباری است");
            if (request.ToFeatureId is not null && !nodeIds.Contains(request.ToFeatureId.Value)) throw DomainException.Domain("عارضه مقصد در تعریف این شبکه عضو نیست", "not_in_network");
            // Undirected adjacency for connectivity/path: current network membership defines the active snapshot.
            var adjacency = new Dictionary<Guid, List<(Guid Other, Guid Edge)>>();
            void Add(Guid a, Guid b, Guid edge)
            {
                if (!adjacency.TryGetValue(a, out var list)) adjacency[a] = list = [];
                list.Add((b, edge));
            }
            foreach (var e in edges) { Add(e.FromNodeFeatureId!.Value, e.ToNodeFeatureId!.Value, e.FeatureId); Add(e.ToNodeFeatureId!.Value, e.FromNodeFeatureId!.Value, e.FeatureId); }
            var queue = new Queue<Guid>(); var visited = new HashSet<Guid>(); var parent = new Dictionary<Guid, (Guid Node, Guid Edge)>();
            queue.Enqueue(request.FromFeatureId); visited.Add(request.FromFeatureId);
            while (queue.Count > 0)
            {
                var node = queue.Dequeue();
                if (!adjacency.TryGetValue(node, out var neighbors)) continue;
                foreach (var (other, edge) in neighbors)
                {
                    elements.Add(edge); elements.Add(other);
                    if (visited.Add(other)) { parent[other] = (node, edge); queue.Enqueue(other); }
                }
            }
            if (mode == "Path")
            {
                elements.Clear(); elements.Add(request.FromFeatureId);
                if (request.ToFeatureId is not null && visited.Contains(request.ToFeatureId.Value))
                {
                    var cur = request.ToFeatureId.Value; elements.Add(cur);
                    while (cur != request.FromFeatureId && parent.TryGetValue(cur, out var p))
                    {
                        elements.Add(p.Edge); elements.Add(p.Node); cur = p.Node;
                    }
                }
                else diagnostics.Add("NoPath: مسیری بین دو عارضه در این شبکه یافت نشد");
            }
        }
        else
        {
            var flow = await db.NetworkFlowResults.AsNoTracking().FirstOrDefaultAsync(x => x.NetworkId == networkId, ct);
            if (flow is null || flow.ReferenceRevision != reference.CurrentRevision)
                throw DomainException.Domain("نتیجه جهت جریان برای نسخه مرجع فعلی موجود نیست؛ ابتدا محاسبه جهت جریان را اجرا کنید", "flow_stale");
            flowUsed = true;
            var directions = JsonSerializer.Deserialize<Dictionary<string, string>>(flow.DirectionsJson, ApiJson.Options) ?? [];
            // Build directed adjacency. Downstream follows flow; upstream traverses reverse edges.
            var directed = new Dictionary<Guid, List<(Guid Other, Guid Edge)>>();
            void AddDirected(Guid from, Guid to, Guid edge)
            {
                if (!directed.TryGetValue(from, out var list)) directed[from] = list = [];
                list.Add((to, edge));
            }
            foreach (var e in edges)
            {
                var dir = directions.GetValueOrDefault(e.FeatureId.ToString(), "Uninitialized");
                if (dir == "WithDigitized") AddDirected(e.FromNodeFeatureId!.Value, e.ToNodeFeatureId!.Value, e.FeatureId);
                else if (dir == "AgainstDigitized") AddDirected(e.ToNodeFeatureId!.Value, e.FromNodeFeatureId!.Value, e.FeatureId);
            }
            if (mode == "Upstream")
            {
                var reversed = new Dictionary<Guid, List<(Guid Other, Guid Edge)>>();
                foreach (var (from, list) in directed)
                    foreach (var (to, edge) in list)
                    {
                        if (!reversed.TryGetValue(to, out var rl)) reversed[to] = rl = [];
                        rl.Add((from, edge));
                    }
                directed = reversed;
            }
            var queue = new Queue<Guid>(); var visited = new HashSet<Guid> { request.FromFeatureId };
            queue.Enqueue(request.FromFeatureId);
            while (queue.Count > 0)
            {
                var node = queue.Dequeue();
                if (!directed.TryGetValue(node, out var neighbors)) continue;
                foreach (var (other, edge) in neighbors)
                {
                    elements.Add(edge); elements.Add(other);
                    if (visited.Add(other)) queue.Enqueue(other);
                }
            }
        }
        return Results.Ok(new
        {
            networkId, referenceRevision = reference.CurrentRevision, mode, fromFeatureId = request.FromFeatureId,
            toFeatureId = request.ToFeatureId, elements = elements.ToList(), flowUsed, diagnostics, computedAtUtc = DateTime.UtcNow
        });
    }

    private static async Task<HashSet<Guid>> AccessibleFeatureIdsAsync(WebGisDbContext db, WebGisAuthz authz, IEnumerable<Guid> featureIds, CancellationToken ct)
    {
        var ids = featureIds.Distinct().ToList();
        if (ids.Count == 0) return [];
        var accessibleAreas = await AreasModule.AccessibleAreaIdsAsync(db, authz, ct);
        return await db.FeatureHeads.AsNoTracking()
            .Where(f => ids.Contains(f.Id) && f.AreaId != null && accessibleAreas.Contains(f.AreaId.Value))
            .Select(f => f.Id).ToHashSetAsync(ct);
    }
}
