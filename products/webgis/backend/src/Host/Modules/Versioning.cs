using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO;
using WebGis.Host.Common;
using WebGis.Host.Data;
using WebGis.Host.Gateway;

namespace WebGis.Host.Modules;

public sealed record CreateBranchRequest(string? Name);
public sealed record ReconcileRequest(Guid? BranchId = null);
public sealed record ConflictResolution(Guid ObjectId, string Choice);
public sealed record ResolveConflictsRequest(long TargetRevision, List<ConflictResolution> Resolutions);
public sealed record PostBranchRequest(Guid PlanId, long TargetRevision);
public sealed record FeatureWriteRequest(Guid? BranchId, Guid? TypeId, string? BusinessCode, JsonElement? Attrs, JsonElement? Geometry, Guid? RequestId = null, Guid? TemplateId = null, Guid? AreaId = null);
public sealed record FeatureUpdateRequest(Guid BranchId, string? BusinessCode, JsonElement? Attrs, JsonElement? Geometry, Guid? RequestId = null, Guid? AreaId = null);
public sealed record BatchFeatureItem(string? BusinessCode, JsonElement? Attrs, JsonElement? Geometry);
public sealed record BatchCreateFeaturesRequest(Guid? BranchId, Guid? TypeId, Guid? TemplateId, List<BatchFeatureItem>? Items, Guid? AreaId = null);

public sealed class FeatureSnapshot
{
    public Guid Id { get; set; }
    public Guid TypeId { get; set; }
    public Guid SchemaId { get; set; }
    public Guid? AreaId { get; set; }
    public string BusinessCode { get; set; } = "";
    public string State { get; set; } = "Active";
    public Geometry? Geom { get; set; }
    public string? AttrsJson { get; set; }
    public bool Deleted { get; set; }
    public bool IsLocal { get; set; }
    public long Revision { get; set; }
}

internal sealed record Conflict(string ObjectId, string? BusinessCode, string Message, FeatureSnapshot? Base, FeatureSnapshot? Local, FeatureSnapshot? Remote);

public static class VersioningModule
{
    private static readonly GeometryFactory Gf = new(new PrecisionModel(), 4326);
    private static readonly GeoJsonReader GeoReader = new();
    private static readonly GeoJsonWriter GeoWriter = new();

    public static IEndpointRouteBuilder MapVersioningEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/features", GetFeatures).RequireAuthorization();
        app.MapGet("/api/v1/features/{id:guid}", GetFeature).RequireAuthorization();
        app.MapPost("/api/v1/features", CreateFeature).RequireAuthorization();
        app.MapPost("/api/v1/features/batch", CreateFeaturesBatch).RequireAuthorization();
        app.MapPut("/api/v1/features/{id:guid}", UpdateFeature).RequireAuthorization();
        app.MapDelete("/api/v1/features/{id:guid}", DeleteFeature).RequireAuthorization();
        app.MapGet("/api/v1/versions/branches", ListBranches).RequireAuthorization();
        app.MapPost("/api/v1/versions/branches", CreateBranch).RequireAuthorization();
        app.MapDelete("/api/v1/versions/branches/{id:guid}", AbandonBranch).RequireAuthorization();
        app.MapGet("/api/v1/versions/reference", GetReference).RequireAuthorization();
        app.MapPost("/api/v1/versions/branches/{id:guid}/reconcile", Reconcile).RequireAuthorization();
        app.MapPost("/api/v1/versions/branches/{id:guid}/resolve", Resolve).RequireAuthorization();
        app.MapPost("/api/v1/versions/branches/{id:guid}/post", Post).RequireAuthorization();
        return app;
    }

    // ------------------------------------------------------------------ read
    private static async Task<IResult> GetFeatures(HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, Guid? branchId, Guid? layerId, string? bbox, CancellationToken ct)
    {
        var reference = await db.ReferenceRevisions.AsNoTracking().FirstAsync(ct);
        Branch? branch = null;
        Dictionary<Guid, FeatureSnapshot> features;
        if (branchId is null)
        {
            features = await LoadDefaultAsync(db, ct);
        }
        else
        {
            branch = await LoadOwnedBranchAsync(db, branchId.Value, ctx.User.UserId(), ct);
            features = await LoadEffectiveAsync(db, branch, ct);
        }
        var activeAreas = await AreasModule.LoadActiveAreasAsync(db, ct);
        var allLayers = await db.Layers.AsNoTracking().OrderBy(l => l.SortOrder).ToListAsync(ct);
        var areaById = activeAreas.ToDictionary(a => a.Id);
        var layerByType = allLayers.GroupBy(l => l.TypeId).ToDictionary(g => g.Key, g => g.First());
        var viewDecisions = await WebGisFeatureAccess.DecideGranularAsync(authz, activeAreas, allLayers, ["View"], ct);
        var coarse = await authz.DecideAsync(["WebGIS.Map.View", "WebGIS.Equipment.View"], ct);
        if (!coarse.GetValueOrDefault("WebGIS.Map.View") && !coarse.GetValueOrDefault("WebGIS.Equipment.View") && !viewDecisions.Values.Any(v => v))
            throw DomainException.Forbidden("مجوز مشاهده نقشه یا تجهیزات به شما داده نشده است", "feature_view_forbidden");
        features = features.Where(kv =>
        {
            if (kv.Value.AreaId is not Guid areaId || !areaById.TryGetValue(areaId, out var area)) return false;
            if (!layerByType.TryGetValue(kv.Value.TypeId, out var layer)) return false;
            return viewDecisions.GetValueOrDefault(WebGisFeatureAccess.Code(area, layer, "View"));
        }).ToDictionary();
        var catalog = await BuildMetaAsync(db, ct);
        if (layerId is not null)
        {
            if (!catalog.LayerTypes.TryGetValue(layerId.Value, out var typeFilter)) return Results.Ok(new { type = "FeatureCollection", referenceRevision = reference.CurrentRevision, branch = BranchDto(branch), features = Array.Empty<object>() });
            features = features.Where(kv => !kv.Value.Deleted && kv.Value.TypeId == typeFilter).ToDictionary();
        }
        Envelope? envelope = null;
        if (!string.IsNullOrWhiteSpace(bbox))
        {
            var parts = bbox.Split(',');
            if (parts.Length != 4 || !parts.All(p => double.TryParse(p, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _)))
                throw DomainException.BadRequest("bbox باید چهار عدد minx,miny,maxx,maxy باشد");
            envelope = new Envelope(double.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture), double.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture), double.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture), double.Parse(parts[3], System.Globalization.CultureInfo.InvariantCulture));
        }
        var list = new List<object>();
        foreach (var state in features.Values.Where(f => !f.Deleted))
        {
            if (state.Geom is null) continue;
            if (envelope is not null && !envelope.Intersects(state.Geom.EnvelopeInternal)) continue;
            list.Add(FeatureDto(state, catalog));
        }
        return Results.Ok(new { type = "FeatureCollection", referenceRevision = reference.CurrentRevision, branch = BranchDto(branch), features = list });
    }

    private static async Task<IResult> GetFeature(Guid id, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, Guid? branchId, CancellationToken ct)
    {
        FeatureSnapshot? state;
        if (branchId is null)
            state = (await LoadDefaultAsync(db, ct)).GetValueOrDefault(id);
        else
        {
            var branch = await LoadOwnedBranchAsync(db, branchId.Value, ctx.User.UserId(), ct);
            state = (await LoadEffectiveAsync(db, branch, ct)).GetValueOrDefault(id);
        }
        if (state is null || state.Deleted || state.AreaId is not Guid areaId) throw DomainException.NotFound("عارضه یافت نشد");
        var catalog = await BuildMetaAsync(db, ct);
        var area = await db.Areas.AsNoTracking().FirstOrDefaultAsync(a => a.Id == areaId && a.IsActive, ct);
        var layer = catalog.FirstLayerByType.GetValueOrDefault(state.TypeId);
        if (area is null || layer is null || !await WebGisFeatureAccess.IsAllowedAsync(authz, area, layer, "View", ct))
            throw DomainException.NotFound("عارضه یافت نشد");
        return Results.Ok(FeatureDto(state, catalog));
    }

    // ------------------------------------------------------------------ edits
    private static async Task<IResult> CreateFeature(FeatureWriteRequest request, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Versioning.EditPrivate", ct);
        if (request.TemplateId is not null) await authz.RequireAsync("WebGIS.Templates.Execute", ct);
        if (request.BranchId is null) throw DomainException.BadRequest("برای ایجاد عارضه باید یک نسخه خصوصی فعال انتخاب شود");
        if (request.TypeId is null) throw DomainException.BadRequest("نوع موجودیت اجباری است");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var branch = await LoadOwnedBranchAsync(db, request.BranchId.Value, ctx.User.UserId(), ct, track: true);
        EnsureOpen(branch);
        var type = await db.EntityTypes.FirstOrDefaultAsync(t => t.Id == request.TypeId.Value, ct) ?? throw DomainException.NotFound("نوع موجودیت یافت نشد");
        var layer = await db.Layers.AsNoTracking().Where(l => l.TypeId == type.Id).OrderBy(l => l.SortOrder).FirstOrDefaultAsync(ct) ?? throw DomainException.Domain("لایه‌ای برای این نوع موجودیت تعریف نشده است", "layer_missing");
        var schemaId = type.CurrentSchemaId ?? throw DomainException.Domain("طرح‌واره نوع موجودیت تعریف نشده است");
        var template = request.TemplateId is not null ? await LoadActiveTemplateAsync(db, request.TemplateId.Value, ct) : null;
        var attrsInput = template is not null ? MergeTemplateDefaults(template, type.Id, request.Attrs) : request.Attrs;
        var attrs = await ValidateAttrsAsync(db, schemaId, attrsInput, ct);
        var geom = ParseGeometry(request.Geometry, type.GeometryKind);
        var code = ValidateBusinessCode(request.BusinessCode);
        var areaId = await ResolveCreateAreaIdAsync(db, authz, request.AreaId, layer, ct);
        var effective = await LoadEffectiveAsync(db, branch, ct, track: true);
        var occupied = effective.Values.Where(f => !f.Deleted).ToList();
        EnsureUniqueBusinessCode(occupied, type.Id, code, null);
        var id = Guid.NewGuid();
        await AppendDeltaAsync(db, branch, ctx.User.UserId(), request.RequestId, new Delta
        {
            BranchId = branch.Id, ObjectId = id, Operation = "Insert", TypeId = type.Id, SchemaId = schemaId, AreaId = areaId,
            BusinessCode = code, State = "Active", AttrsJson = attrs, Geom = geom
        }, ct);
        var state = new FeatureSnapshot { Id = id, TypeId = type.Id, SchemaId = schemaId, AreaId = areaId, BusinessCode = code, State = "Active", Geom = geom, AttrsJson = attrs, IsLocal = true, Revision = 0 };
        occupied.Add(state);
        if (template is not null) await AppendCompositeChildrenAsync(db, authz, branch, ctx.User.UserId(), template, code, geom, areaId, occupied, ct);
        // Compute base hash for traceability: there is no base for inserts.
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Created($"/api/v1/features/{id}?branchId={branch.Id}", FeatureDto(state, await BuildMetaAsync(db, ct)));
    }

    private static async Task<IResult> CreateFeaturesBatch(BatchCreateFeaturesRequest request, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Versioning.EditPrivate", ct);
        if (request.TemplateId is not null) await authz.RequireAsync("WebGIS.Templates.Execute", ct);
        if (request.BranchId is null) throw DomainException.BadRequest("برای درج گروهی باید یک نسخه خصوصی فعال انتخاب شود");
        if (request.TypeId is null) throw DomainException.BadRequest("نوع موجودیت اجباری است");
        var items = request.Items;
        if (items is null || items.Count == 0) throw DomainException.BadRequest("حداقل یک عارضه برای درج گروهی لازم است");
        if (items.Count > 500) throw DomainException.BadRequest("حداکثر ۵۰۰ عارضه در هر درج گروهی مجاز است");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var userId = ctx.User.UserId();
        var branch = await LoadOwnedBranchAsync(db, request.BranchId.Value, userId, ct, track: true);
        EnsureOpen(branch);
        var type = await db.EntityTypes.FirstOrDefaultAsync(t => t.Id == request.TypeId.Value, ct) ?? throw DomainException.NotFound("نوع موجودیت یافت نشد");
        var layer = await db.Layers.AsNoTracking().Where(l => l.TypeId == type.Id).OrderBy(l => l.SortOrder).FirstOrDefaultAsync(ct) ?? throw DomainException.Domain("لایه‌ای برای این نوع موجودیت تعریف نشده است", "layer_missing");
        var schemaId = type.CurrentSchemaId ?? throw DomainException.Domain("طرح‌واره نوع موجودیت تعریف نشده است");
        var template = request.TemplateId is not null ? await LoadActiveTemplateAsync(db, request.TemplateId.Value, ct) : null;
        var areaId = await ResolveCreateAreaIdAsync(db, authz, request.AreaId, layer, ct);
        var effective = await LoadEffectiveAsync(db, branch, ct, track: true);
        var occupied = effective.Values.Where(f => !f.Deleted).ToList();
        var now = DateTime.UtcNow;
        var changeSet = new ChangeSet { BranchId = branch.Id, AuthorId = userId, RequestId = Guid.NewGuid(), State = "Applied", CreatedAtUtc = now };
        db.ChangeSets.Add(changeSet);
        var created = new List<FeatureSnapshot>();
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            string attrs; Geometry geom; string code;
            try
            {
                var attrsInput = template is not null ? MergeTemplateDefaults(template, type.Id, item.Attrs) : item.Attrs;
                attrs = await ValidateAttrsAsync(db, schemaId, attrsInput, ct);
                geom = ParseGeometry(item.Geometry, type.GeometryKind);
                code = ValidateBusinessCode(item.BusinessCode);
                EnsureUniqueBusinessCode(occupied, type.Id, code, null);
            }
            catch (DomainException ex)
            {
                var errors = ex.Errors?.ToDictionary(kv => $"items[{i}].{kv.Key}", kv => kv.Value);
                throw new DomainException(ex.StatusCode, ex.Code, $"ردیف {i + 1}: {ex.Message}", errors);
            }
            var id = Guid.NewGuid();
            db.Deltas.Add(new Delta
            {
                BranchId = branch.Id, ChangeSetId = changeSet.Id, ObjectId = id, Operation = "Insert", TypeId = type.Id, SchemaId = schemaId, AreaId = areaId,
                BusinessCode = code, State = "Active", AttrsJson = attrs, Geom = geom, CreatedAtUtc = now.AddMilliseconds(i)
            });
            var snapshot = new FeatureSnapshot
            {
                Id = id, TypeId = type.Id, SchemaId = schemaId, AreaId = areaId, BusinessCode = code, State = "Active", Geom = geom, AttrsJson = attrs,
                Deleted = false, IsLocal = true, Revision = 0
            };
            created.Add(snapshot);
            occupied.Add(snapshot);
            if (template is not null) await AppendCompositeChildrenAsync(db, authz, branch, userId, template, code, geom, areaId, occupied, ct);
        }
        branch.Head += created.Count;
        branch.UpdatedAtUtc = now;
        if (branch.ReconcilePlanId is not null) { branch.ReconcilePlanId = null; branch.ReconcileTargetRevision = null; }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        var meta = await BuildMetaAsync(db, ct);
        return Results.Created("/api/v1/features", new { count = created.Count, items = created.Select(s => FeatureDto(s, meta)) });
    }

    private sealed record CompositeTemplateComponent(Guid TypeId, Geometry RelativeGeometry, string AttrsJson);

    private static async Task<FeatureTemplate> LoadActiveTemplateAsync(WebGisDbContext db, Guid templateId, CancellationToken ct)
    {
        var template = await db.FeatureTemplates.AsNoTracking().FirstOrDefaultAsync(t => t.Id == templateId && t.IsActive, ct)
                       ?? throw DomainException.NotFound("قالب درج فعال یافت نشد", "template_not_found");
        return template;
    }

    private static JsonElement? MergeTemplateDefaults(FeatureTemplate template, Guid typeId, JsonElement? attrs)
    {
        if (template.TypeId != typeId) throw DomainException.Domain("قالب درج با نوع موجودیت انتخاب‌شده سازگار نیست", "template_type_mismatch");
        if (attrs is { ValueKind: not (JsonValueKind.Object or JsonValueKind.Undefined or JsonValueKind.Null) })
            throw DomainException.BadRequest("مقادیر attrs باید یک شیء JSON باشد");
        var merged = new JsonObject();
        try
        {
            if (JsonNode.Parse(template.DefaultsJson) is JsonObject defaults)
                foreach (var kv in defaults) merged[kv.Key] = kv.Value?.DeepClone();
        }
        catch { /* seeded/validated templates are JSON objects */ }
        if (attrs is { ValueKind: JsonValueKind.Object } provided && JsonNode.Parse(provided.GetRawText()) is JsonObject providedObject)
            foreach (var kv in providedObject) merged[kv.Key] = kv.Value?.DeepClone();
        using var doc = JsonDocument.Parse(merged.ToJsonString());
        return doc.RootElement.Clone();
    }

    private static List<CompositeTemplateComponent> ParseCompositeComponents(FeatureTemplate template)
    {
        if (string.IsNullOrWhiteSpace(template.CompositeJson)) return [];
        var result = new List<CompositeTemplateComponent>();
        try
        {
            using var doc = JsonDocument.Parse(template.CompositeJson);
            if (!doc.RootElement.TryGetProperty("components", out var components) || components.ValueKind != JsonValueKind.Array) return result;
            foreach (var component in components.EnumerateArray())
            {
                if (!component.TryGetProperty("typeId", out var typeIdElement) || !typeIdElement.TryGetGuid(out var typeId)) continue;
                if (!component.TryGetProperty("relativeGeometry", out var geometryElement)) continue;
                var relative = GeoReader.Read<Geometry>(geometryElement.GetRawText());
                var attrsJson = component.TryGetProperty("attrs", out var attrsElement) ? attrsElement.GetRawText() : "{}";
                result.Add(new CompositeTemplateComponent(typeId, relative, attrsJson));
            }
        }
        catch (JsonException) { throw DomainException.Domain("ساختار قالب ترکیبی نامعتبر است", "invalid_template"); }
        catch (Exception) { throw DomainException.Domain("هندسه قالب ترکیبی نامعتبر است", "invalid_template"); }
        return result;
    }

    private static async Task AppendCompositeChildrenAsync(
        WebGisDbContext db, WebGisAuthz authz, Branch branch, Guid userId, FeatureTemplate template, string parentCode, Geometry parentGeom,
        Guid areaId, List<FeatureSnapshot> occupied, CancellationToken ct)
    {
        var components = ParseCompositeComponents(template);
        if (components.Count == 0) return;
        var (anchorLon, anchorLat) = AnchorOfGeometry(parentGeom);
        var lonScale = Math.Max(1e-6, 111320.0 * Math.Cos(anchorLat * Math.PI / 180));
        var typeIds = components.Select(c => c.TypeId).Distinct().ToList();
        var types = await db.EntityTypes.AsNoTracking().Where(t => typeIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, ct);
        var index = 0;
        foreach (var component in components)
        {
            index++;
            if (!types.TryGetValue(component.TypeId, out var childType))
                throw DomainException.Domain("نوع یکی از تجهیزات قالب یافت نشد", "template_child_type_missing");
            var childLayer = await db.Layers.AsNoTracking().Where(l => l.TypeId == childType.Id).OrderBy(l => l.SortOrder).FirstOrDefaultAsync(ct)
                ?? throw DomainException.Domain("لایه‌ای برای تجهیز قالب تعریف نشده است", "layer_missing");
            var childArea = await db.Areas.AsNoTracking().FirstOrDefaultAsync(a => a.Id == areaId, ct);
            await WebGisFeatureAccess.RequireAsync(authz, childArea, childLayer, "Create", ct);
            var schemaId = childType.CurrentSchemaId ?? throw DomainException.Domain("طرح‌واره تجهیز قالب تعریف نشده است", "template_child_schema_missing");
            var relativeNode = JsonNode.Parse(GeoWriter.Write(component.RelativeGeometry))
                ?? throw DomainException.Domain("هندسه تجهیز قالب نامعتبر است", "invalid_template");
            if (relativeNode is JsonObject relativeObject && relativeObject["coordinates"] is JsonNode coordinates)
                relativeObject["coordinates"] = ToAbsoluteCoordinates(coordinates, anchorLon, anchorLat, lonScale);
            Geometry childGeom;
            try
            {
                using var geometryDoc = JsonDocument.Parse(relativeNode.ToJsonString());
                childGeom = ParseGeometry(geometryDoc.RootElement.Clone(), childType.GeometryKind);
            }
            catch (DomainException ex)
            {
                throw new DomainException(ex.StatusCode, ex.Code, $"تجهیز قالب «{childType.Title}»: {ex.Message}", ex.Errors);
            }
            string childAttrs;
            try
            {
                using var attrsDoc = JsonDocument.Parse(component.AttrsJson);
                childAttrs = await ValidateAttrsAsync(db, schemaId, attrsDoc.RootElement.Clone(), ct);
            }
            catch (DomainException ex)
            {
                throw new DomainException(ex.StatusCode, ex.Code, $"مقادیر تجهیز قالب «{childType.Title}» نامعتبر است: {ex.Message}", ex.Errors);
            }
            var baseCode = parentCode.Length > 112 ? parentCode[..112] : parentCode;
            baseCode = $"{baseCode}-{index}";
            var code = baseCode;
            var suffix = 1;
            var existingCodes = occupied.Where(f => !f.Deleted && f.TypeId == childType.Id).Select(f => f.BusinessCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
            while (existingCodes.Contains(code)) code = $"{baseCode}-{++suffix}";
            code = ValidateBusinessCode(code);
            var childId = Guid.NewGuid();
            await AppendDeltaAsync(db, branch, userId, null, new Delta
            {
                BranchId = branch.Id, ObjectId = childId, Operation = "Insert", TypeId = childType.Id, SchemaId = schemaId,
                AreaId = areaId, BusinessCode = code, State = "Active", AttrsJson = childAttrs, Geom = childGeom
            }, ct);
            occupied.Add(new FeatureSnapshot
            {
                Id = childId, TypeId = childType.Id, SchemaId = schemaId, AreaId = areaId, BusinessCode = code, State = "Active",
                Geom = childGeom, AttrsJson = childAttrs, Deleted = false, IsLocal = true, Revision = 0
            });
        }
    }

    private static (double Lon, double Lat) AnchorOfGeometry(Geometry geometry)
    {
        var point = geometry is Point p ? p : geometry is Polygon or MultiPolygon ? geometry.InteriorPoint : geometry.Centroid;
        return (point.X, point.Y);
    }

    private static JsonNode? ToAbsoluteCoordinates(JsonNode? node, double anchorLon, double anchorLat, double lonScale)
    {
        const double latScale = 111320.0;
        if (node is JsonArray array)
        {
            if (array.Count >= 2 && TryJsonNumber(array[0], out var x) && TryJsonNumber(array[1], out var y))
                return new JsonArray(anchorLon + x / lonScale, anchorLat + y / latScale);
            var result = new JsonArray();
            foreach (var item in array) result.Add(ToAbsoluteCoordinates(item, anchorLon, anchorLat, lonScale));
            return result;
        }
        return node?.DeepClone();
    }

    private static bool TryJsonNumber(JsonNode? node, out double value)
    {
        value = 0;
        if (node is not JsonValue jsonValue || jsonValue.GetValueKind() != JsonValueKind.Number) return false;
        return double.TryParse(jsonValue.ToJsonString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value);
    }

    private static async Task<IResult> UpdateFeature(Guid id, FeatureUpdateRequest request, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Versioning.EditPrivate", ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var branch = await LoadOwnedBranchAsync(db, request.BranchId, ctx.User.UserId(), ct, track: true);
        EnsureOpen(branch);
        var effective = await LoadEffectiveAsync(db, branch, ct, track: true);
        if (!effective.TryGetValue(id, out var current) || current.Deleted) throw DomainException.NotFound("عارضه در این نسخه یافت نشد");
        var layer = await db.Layers.AsNoTracking().Where(l => l.TypeId == current.TypeId).OrderBy(l => l.SortOrder).FirstOrDefaultAsync(ct) ?? throw DomainException.Domain("لایه‌ای برای این نوع موجودیت تعریف نشده است", "layer_missing");
        var areaId = await ResolveUpdateAreaIdAsync(db, authz, current.AreaId, request.AreaId, layer, "Update", ct);
        var type = await db.EntityTypes.FirstOrDefaultAsync(t => t.Id == current.TypeId, ct) ?? throw DomainException.NotFound("نوع موجودیت یافت نشد");
        var schemaId = type.CurrentSchemaId ?? throw DomainException.Domain("طرح‌واره نوع موجودیت تعریف نشده است");
        var attrs = await ValidateAttrsAsync(db, schemaId, request.Attrs, ct);
        var geom = ParseGeometry(request.Geometry, type.GeometryKind);
        var code = ValidateBusinessCode(request.BusinessCode);
        EnsureUniqueBusinessCode(effective.Values.Where(f => !f.Deleted), type.Id, code, id);
        await AppendDeltaAsync(db, branch, ctx.User.UserId(), request.RequestId, new Delta
        {
            BranchId = branch.Id, ObjectId = id, Operation = "Update", TypeId = type.Id, SchemaId = schemaId, AreaId = areaId,
            BusinessCode = code, State = "Active", AttrsJson = attrs, Geom = geom
        }, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        var state = new FeatureSnapshot { Id = id, TypeId = type.Id, SchemaId = schemaId, AreaId = areaId, BusinessCode = code, State = "Active", Geom = geom, AttrsJson = attrs, IsLocal = true, Revision = current.Revision };
        return Results.Ok(FeatureDto(state, await BuildMetaAsync(db, ct)));
    }

    private static async Task<IResult> DeleteFeature(Guid id, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, Guid? branchId, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Versioning.EditPrivate", ct);
        if (branchId is null) throw DomainException.BadRequest("حذف عارضه فقط در نسخه خصوصی مجاز است");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var branch = await LoadOwnedBranchAsync(db, branchId.Value, ctx.User.UserId(), ct, track: true);
        EnsureOpen(branch);
        var effective = await LoadEffectiveAsync(db, branch, ct, track: true);
        if (!effective.TryGetValue(id, out var current) || current.Deleted) throw DomainException.NotFound("عارضه در این نسخه یافت نشد");
        var layer = await db.Layers.AsNoTracking().Where(l => l.TypeId == current.TypeId).OrderBy(l => l.SortOrder).FirstOrDefaultAsync(ct) ?? throw DomainException.Domain("لایه‌ای برای این نوع موجودیت تعریف نشده است", "layer_missing");
        var areaId = await ResolveUpdateAreaIdAsync(db, authz, current.AreaId, null, layer, "Delete", ct);
        await AppendDeltaAsync(db, branch, ctx.User.UserId(), null, new Delta
        {
            BranchId = branch.Id, ObjectId = id, Operation = "Delete", TypeId = current.TypeId, SchemaId = current.SchemaId, AreaId = areaId,
            BusinessCode = current.BusinessCode, State = "Deleted"
        }, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task AppendDeltaAsync(WebGisDbContext db, Branch branch, Guid authorId, Guid? requestId, Delta delta, CancellationToken ct)
    {
        var changeSet = new ChangeSet { BranchId = branch.Id, AuthorId = authorId, RequestId = requestId ?? Guid.NewGuid(), State = "Applied" };
        if (requestId is not null && await db.ChangeSets.AnyAsync(c => c.RequestId == requestId.Value, ct))
            throw DomainException.Conflict("درخواست تکراری با همان شناسه درخواست قبلاً پردازش شده است", "duplicate_request");
        db.ChangeSets.Add(changeSet);
        delta.ChangeSetId = changeSet.Id;
        delta.CreatedAtUtc = DateTime.UtcNow;
        db.Deltas.Add(delta);
        branch.Head++;
        branch.UpdatedAtUtc = DateTime.UtcNow;
        if (branch.ReconcilePlanId is not null) { branch.ReconcilePlanId = null; branch.ReconcileTargetRevision = null; }
    }

    // ------------------------------------------------------------------ branches / reconcile / post
    private static async Task<IResult> ListBranches(HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAnyAsync(ct, "WebGIS.Map.View", "WebGIS.Versioning.EditPrivate");
        var userId = ctx.User.UserId();
        var branches = await db.Branches.AsNoTracking().Where(b => b.OwnerId == userId && b.State != "Abandoned")
            .OrderByDescending(b => b.UpdatedAtUtc).ToListAsync(ct);
        return Results.Ok(new { items = branches.Select(BranchDto) });
    }

    private static async Task<IResult> CreateBranch(CreateBranchRequest request, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Versioning.EditPrivate", ct);
        var name = (request.Name ?? "").Trim();
        if (string.IsNullOrWhiteSpace(name)) throw DomainException.BadRequest("نام نسخه خصوصی اجباری است");
        if (name.Length > 160) name = name[..160];
        var reference = await db.ReferenceRevisions.AsNoTracking().FirstAsync(ct);
        var branch = new Branch { OwnerId = ctx.User.UserId(), Name = name, BaseRevision = reference.CurrentRevision, Head = 0, State = "Open" };
        db.Branches.Add(branch);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/versions/branches/{branch.Id}", new { branch = BranchDto(branch), referenceRevision = reference.CurrentRevision });
    }

    private static async Task<IResult> AbandonBranch(Guid id, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Versioning.EditPrivate", ct);
        var branch = await LoadOwnedBranchAsync(db, id, ctx.User.UserId(), ct);
        if (branch.State != "Open") throw DomainException.Conflict("فقط نسخه خصوصی باز قابل انصراف است");
        branch.State = "Abandoned";
        branch.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> GetReference(WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAnyAsync(ct, "WebGIS.Map.View", "WebGIS.Versioning.EditPrivate");
        var reference = await db.ReferenceRevisions.AsNoTracking().FirstAsync(ct);
        var recent = await db.FeatureHistories.AsNoTracking().Where(h => h.ValidFromRevision > 1).OrderByDescending(h => h.Id).Take(30)
            .Select(h => new { revision = h.ValidFromRevision, objectId = h.FeatureId, operation = h.Operation, changedAtUtc = h.ChangedAtUtc }).ToListAsync(ct);
        return Results.Ok(new { currentRevision = reference.CurrentRevision, updatedAtUtc = reference.UpdatedAtUtc, recentChanges = recent });
    }

    private static async Task<IResult> Reconcile(Guid id, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Versioning.Reconcile", ct);
        var branch = await LoadOwnedBranchAsync(db, id, ctx.User.UserId(), ct, track: true);
        EnsureOpen(branch);
        await EnsureBranchAreasAccessibleAsync(db, authz, branch, ct);
        var reference = await db.ReferenceRevisions.AsNoTracking().FirstAsync(ct);
        var target = reference.CurrentRevision;
        var conflicts = await ComputeConflictsAsync(db, branch, target, ct);
        if (conflicts.Count > 0)
        {
            branch.ReconcilePlanId = null; branch.ReconcileTargetRevision = null; await db.SaveChangesAsync(ct);
            return Results.Ok(new { planId = (Guid?)null, targetRevision = target, conflicts = conflicts.Select(ConflictDto) });
        }
        branch.BaseRevision = target;
        branch.ReconcilePlanId = Guid.NewGuid();
        branch.ReconcileTargetRevision = target;
        branch.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { planId = branch.ReconcilePlanId, targetRevision = target, conflicts = Array.Empty<object>() });
    }

    private static async Task<IResult> Resolve(Guid id, ResolveConflictsRequest request, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Versioning.Reconcile", ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var branch = await LoadOwnedBranchAsync(db, id, ctx.User.UserId(), ct, track: true);
        EnsureOpen(branch);
        await EnsureBranchAreasAccessibleAsync(db, authz, branch, ct);
        var reference = await db.ReferenceRevisions.AsNoTracking().FirstAsync(ct);
        if (reference.CurrentRevision != request.TargetRevision) throw DomainException.Conflict("مرجع از زمان Reconcile پیشروی کرده است؛ Reconcile را دوباره اجرا کنید", "reference_advanced");
        var conflicts = await ComputeConflictsAsync(db, branch, request.TargetRevision, ct);
        foreach (var conflict in conflicts)
        {
            var resolution = request.Resolutions.FirstOrDefault(r => r.ObjectId.ToString() == conflict.ObjectId);
            if (resolution is null || resolution.Choice is not ("local" or "remote"))
                throw DomainException.Domain($"برای تعارض عارضه {conflict.BusinessCode ?? conflict.ObjectId} باید انتخاب local یا remote ثبت شود");
            if (resolution.Choice == "remote")
            {
                var objectId = Guid.Parse(conflict.ObjectId);
                var deltas = await db.Deltas.Where(d => d.BranchId == branch.Id && d.ObjectId == objectId).ToListAsync(ct);
                db.Deltas.RemoveRange(deltas);
            }
        }
        branch.BaseRevision = request.TargetRevision;
        branch.ReconcilePlanId = Guid.NewGuid();
        branch.ReconcileTargetRevision = request.TargetRevision;
        branch.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { planId = branch.ReconcilePlanId, targetRevision = request.TargetRevision });
    }

    private static async Task<IResult> Post(Guid id, PostBranchRequest request, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Versioning.Post", ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext('webgis:reference'))", ct);
        var reference = await db.ReferenceRevisions.FirstAsync(ct);
        var branch = await LoadOwnedBranchAsync(db, id, ctx.User.UserId(), ct, track: true);
        EnsureOpen(branch);
        await EnsureBranchAreasAccessibleAsync(db, authz, branch, ct);
        if (reference.CurrentRevision != request.TargetRevision || branch.ReconcilePlanId != request.PlanId || branch.ReconcileTargetRevision != request.TargetRevision || branch.BaseRevision != request.TargetRevision)
            throw DomainException.Conflict("برنامه انتشار قدیمی یا نامعتبر است؛ Reconcile را دوباره اجرا کنید", "stale_plan");
        var newRevision = reference.CurrentRevision + 1;
        var deltas = await db.Deltas.Where(d => d.BranchId == branch.Id).OrderBy(d => d.CreatedAtUtc).ThenBy(d => d.Id).ToListAsync(ct);
        var objectIds = deltas.Select(d => d.ObjectId).Distinct().ToList();
        var effective = await LoadEffectiveAsync(db, branch, ct, track: true, onlyIds: objectIds);
        var currentDefault = await LoadDefaultAsync(db, ct, track: false);
        var trackedHeads = await db.FeatureHeads.ToListAsync(ct);
        var headById = trackedHeads.ToDictionary(h => h.Id);
        var types = await db.EntityTypes.AsNoTracking().ToDictionaryAsync(t => t.Id, ct);
        var layers = await db.Layers.AsNoTracking().ToListAsync(ct);
        // Code uniqueness check across the resulting default view.
        var finalCodes = currentDefault.Values.Where(f => !f.Deleted).ToDictionary(f => f.Id, f => (f.TypeId, f.BusinessCode));
        foreach (var state in effective.Values)
        {
            if (state.Deleted) finalCodes.Remove(state.Id);
            else finalCodes[state.Id] = (state.TypeId, state.BusinessCode);
        }
        var duplicate = finalCodes.GroupBy(x => x.Value).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null) throw DomainException.Conflict("پس از انتشار، کد کسب‌وکار تکراری در یک نوع موجودیت ایجاد می‌شود", "duplicate_business_code");

        var affectedTypeIds = new HashSet<Guid>();
        var now = DateTime.UtcNow;
        foreach (var objectId in objectIds)
        {
            if (!effective.TryGetValue(objectId, out var final) || final.Deleted)
            {
                var existing = currentDefault.GetValueOrDefault(objectId);
                if (existing is null) continue;
                await CloseOpenHistoryRowsAsync(db, objectId, newRevision, ct);
                db.FeatureHistories.Add(new FeatureHistory
                {
                    FeatureId = objectId, TypeId = existing.TypeId, SchemaId = existing.SchemaId, AreaId = existing.AreaId, BusinessCode = existing.BusinessCode,
                    State = "Deleted", Geom = null, AttrsJson = null, ValidFromRevision = newRevision, ValidToRevision = null,
                    Deleted = true, Operation = "Delete", ChangedAtUtc = now
                });
                if (headById.TryGetValue(objectId, out var trackedExisting)) db.FeatureHeads.Remove(trackedExisting);
                affectedTypeIds.Add(existing.TypeId);
                continue;
            }
            await CloseOpenHistoryRowsAsync(db, objectId, newRevision, ct);
            headById.TryGetValue(objectId, out var head);
            var existed = head is not null;
            if (head is null)
            {
                head = new FeatureHead { Id = objectId, TypeId = final.TypeId, SchemaId = final.SchemaId, AreaId = final.AreaId, BusinessCode = final.BusinessCode, State = final.State, Geom = final.Geom!, AttrsJson = final.AttrsJson ?? "{}", Revision = newRevision, UpdatedAtUtc = now };
                db.FeatureHeads.Add(head);
            }
            else
            {
                head.TypeId = final.TypeId; head.SchemaId = final.SchemaId; head.AreaId = final.AreaId ?? head.AreaId; head.BusinessCode = final.BusinessCode; head.State = final.State;
                head.Geom = final.Geom!; head.AttrsJson = final.AttrsJson ?? "{}"; head.Revision = newRevision; head.UpdatedAtUtc = now;
            }
            db.FeatureHistories.Add(new FeatureHistory
            {
                FeatureId = objectId, TypeId = final.TypeId, SchemaId = final.SchemaId, AreaId = final.AreaId ?? head.AreaId, BusinessCode = final.BusinessCode, State = final.State,
                Geom = final.Geom, AttrsJson = final.AttrsJson, ValidFromRevision = newRevision, ValidToRevision = null,
                Deleted = false, Operation = existed ? "Update" : "Insert", ChangedAtUtc = now
            });
            affectedTypeIds.Add(final.TypeId);
        }
        reference.CurrentRevision = newRevision;
        reference.UpdatedAtUtc = now;
        branch.State = "Posted";
        branch.Head = newRevision;
        branch.ReconcilePlanId = null;
        branch.ReconcileTargetRevision = null;
        branch.UpdatedAtUtc = now;
        var affectedLayers = layers.Where(l => affectedTypeIds.Contains(l.TypeId)).Select(l => l.Code).Distinct().ToList();
        db.OutboxEvents.Add(new WebGisOutboxEvent
        {
            Type = "RevisionPosted", Revision = newRevision, OccurredAtUtc = now,
            PayloadJson = JsonSerializer.Serialize(new { revision = newRevision, affectedLayers, occurredAtUtc = now }, ApiJson.Options)
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { revision = newRevision, affectedLayers, message = "نسخه خصوصی با موفقیت در نقشه مرجع منتشر شد" });
    }

    // ------------------------------------------------------------------ helpers
    private static async Task<List<Conflict>> ComputeConflictsAsync(WebGisDbContext db, Branch branch, long targetRevision, CancellationToken ct)
    {
        var deltas = await db.Deltas.AsNoTracking().Where(d => d.BranchId == branch.Id).OrderBy(d => d.CreatedAtUtc).ThenBy(d => d.Id).ToListAsync(ct);
        var localIds = deltas.Select(d => d.ObjectId).Distinct().ToList();
        var baseStates = await LoadStatesAtRevisionAsync(db, branch.BaseRevision, ct, localIds);
        var localStates = ApplyDeltas(baseStates, deltas);
        var remoteChangedIds = await db.FeatureHistories.AsNoTracking()
            .Where(h => h.ValidFromRevision > branch.BaseRevision && h.ValidFromRevision <= targetRevision)
            .Select(h => h.FeatureId).Distinct().ToListAsync(ct);
        var allIds = localIds.Concat(remoteChangedIds).Distinct().ToList();
        var remoteStates = await LoadStatesAtRevisionAsync(db, targetRevision, ct, allIds);
        var conflicts = new List<Conflict>();
        foreach (var id in allIds)
        {
            var baseState = baseStates.GetValueOrDefault(id);
            var localDeltaExists = localIds.Contains(id);
            var localState = localDeltaExists ? localStates.GetValueOrDefault(id) : baseState;
            var remoteState = remoteStates.GetValueOrDefault(id);
            var localChanged = localDeltaExists && !Equivalent(baseState, localState);
            var remoteChanged = remoteChangedIds.Contains(id) && !Equivalent(baseState, remoteState);
            if (localChanged && remoteChanged && !Equivalent(localState, remoteState))
            {
                var label = localState?.BusinessCode ?? remoteState?.BusinessCode ?? baseState?.BusinessCode ?? id.ToString();
                var message = (IsAbsent(localState), IsAbsent(remoteState)) switch
                {
                    (true, false) => "عارضه محلی حذف شده اما در مرجع ویرایش شده است",
                    (false, true) => "عارضه در مرجع حذف شده اما در نسخه محلی ویرایش شده است",
                    _ => "عارضه در هر دو طرف تغییر کرده و مقادیر متفاوت است"
                };
                conflicts.Add(new Conflict(id.ToString(), label, message, baseState, localState, remoteState));
            }
        }
        return conflicts;
    }

    private static object ConflictDto(Conflict c) => new Dictionary<string, object?>
    {
        ["objectId"] = c.ObjectId, ["businessCode"] = c.BusinessCode, ["message"] = c.Message,
        ["base"] = SnapshotDto(c.Base), ["local"] = SnapshotDto(c.Local), ["remote"] = SnapshotDto(c.Remote)
    };

    private static object? SnapshotDto(FeatureSnapshot? s)
    {
        if (s is null) return null;
        var dto = new Dictionary<string, object?>
        {
            ["id"] = s.Id, ["typeId"] = s.TypeId, ["areaId"] = s.AreaId, ["businessCode"] = s.BusinessCode, ["deleted"] = s.Deleted, ["revision"] = s.Revision
        };
        if (!s.Deleted && s.Geom is not null)
        {
            dto["geometry"] = JsonDocument.Parse(GeoWriter.Write(s.Geom)).RootElement.Clone();
            try { dto["attrs"] = JsonDocument.Parse(s.AttrsJson ?? "{}").RootElement.Clone(); } catch { dto["attrs"] = new Dictionary<string, object>(); }
        }
        return dto;
    }

    private static object FeatureDto(FeatureSnapshot s, CatalogMeta meta)
    {
        var type = meta.Types.GetValueOrDefault(s.TypeId);
        var layer = meta.FirstLayerByType.GetValueOrDefault(s.TypeId);
        var area = s.AreaId is Guid areaId ? meta.Areas.GetValueOrDefault(areaId) : null;
        JsonElement attrs;
        try { attrs = JsonDocument.Parse(s.AttrsJson ?? "{}").RootElement.Clone(); } catch { attrs = JsonDocument.Parse("{}").RootElement.Clone(); }
        return new
        {
            type = "Feature", id = s.Id,
            geometry = s.Geom is null ? (JsonElement?)null : JsonDocument.Parse(GeoWriter.Write(s.Geom)).RootElement.Clone(),
            properties = new
            {
                id = s.Id, typeId = s.TypeId, typeCode = type?.Code, layerId = layer?.Id, layerCode = layer?.Code,
                areaId = s.AreaId, areaCode = area?.Code, areaTitle = area?.Title,
                businessCode = s.BusinessCode, state = s.State, attrs, revision = s.Revision, isLocal = s.IsLocal, deleted = false
            }
        };
    }

    private sealed class CatalogMeta
    {
        public Dictionary<Guid, CatalogEntityType> Types { get; init; } = new();
        public Dictionary<Guid, CatalogLayer> FirstLayerByType { get; init; } = new();
        public Dictionary<Guid, Guid> LayerTypes { get; init; } = new();
        public Dictionary<Guid, CatalogArea> Areas { get; init; } = new();
    }

    private static async Task<CatalogMeta> BuildMetaAsync(WebGisDbContext db, CancellationToken ct)
    {
        var types = await db.EntityTypes.AsNoTracking().ToDictionaryAsync(t => t.Id, ct);
        var layers = await db.Layers.AsNoTracking().OrderBy(l => l.SortOrder).ToListAsync(ct);
        var areas = await db.Areas.AsNoTracking().ToDictionaryAsync(a => a.Id, ct);
        return new CatalogMeta
        {
            Types = types,
            FirstLayerByType = layers.GroupBy(l => l.TypeId).ToDictionary(g => g.Key, g => g.First()),
            LayerTypes = layers.ToDictionary(l => l.Id, l => l.TypeId),
            Areas = areas
        };
    }

    private sealed class DefaultEntry
    {
        public FeatureSnapshot Snapshot { get; init; } = null!;
        public FeatureHead? Head { get; init; }
    }

    private static async Task<Dictionary<Guid, FeatureSnapshot>> LoadDefaultAsync(WebGisDbContext db, CancellationToken ct, bool track = false)
    {
        var query = track ? db.FeatureHeads.AsQueryable() : db.FeatureHeads.AsNoTracking();
        var heads = await query.ToListAsync(ct);
        return heads.ToDictionary(h => h.Id, h => new FeatureSnapshot
        {
            Id = h.Id, TypeId = h.TypeId, SchemaId = h.SchemaId, AreaId = h.AreaId, BusinessCode = h.BusinessCode, State = h.State,
            Geom = h.Geom, AttrsJson = h.AttrsJson, Deleted = false, IsLocal = false, Revision = h.Revision
        });
    }

    private static async Task<Dictionary<Guid, FeatureSnapshot>> LoadStatesAtRevisionAsync(WebGisDbContext db, long revision, CancellationToken ct, IEnumerable<Guid>? onlyIds = null)
    {
        var query = db.FeatureHistories.AsNoTracking().Where(h => h.ValidFromRevision <= revision && (h.ValidToRevision == null || h.ValidToRevision > revision));
    if (onlyIds is not null)
    {
        var ids = onlyIds.ToList();
        if (ids.Count == 0) return new Dictionary<Guid, FeatureSnapshot>();
        query = query.Where(h => ids.Contains(h.FeatureId));
        }
        var rows = await query.ToListAsync(ct);
        return rows.ToDictionary(h => h.FeatureId, h => new FeatureSnapshot
        {
            Id = h.FeatureId, TypeId = h.TypeId, SchemaId = h.SchemaId, AreaId = h.AreaId, BusinessCode = h.BusinessCode, State = h.State,
            Geom = h.Geom, AttrsJson = h.AttrsJson, Deleted = h.Deleted, IsLocal = false, Revision = h.ValidFromRevision
        });
    }

    private static Dictionary<Guid, FeatureSnapshot> ApplyDeltas(Dictionary<Guid, FeatureSnapshot> baseStates, IEnumerable<Delta> deltas)
    {
        var result = baseStates.ToDictionary(kv => kv.Key, kv => Clone(kv.Value));
        foreach (var delta in deltas.OrderBy(d => d.CreatedAtUtc).ThenBy(d => d.Id))
        {
            result.TryGetValue(delta.ObjectId, out var prev);
            if (delta.Operation == "Delete")
            {
                result[delta.ObjectId] = new FeatureSnapshot
                {
                    Id = delta.ObjectId, TypeId = delta.TypeId ?? prev?.TypeId ?? Guid.Empty, SchemaId = delta.SchemaId ?? prev?.SchemaId ?? Guid.Empty, AreaId = delta.AreaId ?? prev?.AreaId,
                    BusinessCode = delta.BusinessCode ?? prev?.BusinessCode ?? "", State = "Deleted", Geom = null, AttrsJson = null,
                    Deleted = true, IsLocal = true, Revision = prev?.Revision ?? 0
                };
            }
            else
            {
                result[delta.ObjectId] = new FeatureSnapshot
                {
                    Id = delta.ObjectId, TypeId = delta.TypeId ?? prev?.TypeId ?? Guid.Empty, SchemaId = delta.SchemaId ?? prev?.SchemaId ?? Guid.Empty, AreaId = delta.AreaId ?? prev?.AreaId,
                    BusinessCode = delta.BusinessCode ?? "", State = delta.State ?? "Active", Geom = delta.Geom, AttrsJson = delta.AttrsJson ?? "{}",
                    Deleted = false, IsLocal = true, Revision = prev?.Revision ?? 0
                };
            }
        }
        return result;
    }

    private static FeatureSnapshot Clone(FeatureSnapshot s) => new()
    {
        Id = s.Id, TypeId = s.TypeId, SchemaId = s.SchemaId, AreaId = s.AreaId, BusinessCode = s.BusinessCode, State = s.State,
        Geom = s.Geom, AttrsJson = s.AttrsJson, Deleted = s.Deleted, IsLocal = s.IsLocal, Revision = s.Revision
    };

    internal static async Task<Dictionary<Guid, FeatureSnapshot>> LoadEffectiveAsync(WebGisDbContext db, Branch branch, CancellationToken ct, bool track = false, IEnumerable<Guid>? onlyIds = null)
    {
        var deltasQuery = db.Deltas.AsQueryable();
        if (!track) deltasQuery = deltasQuery.AsNoTracking();
        var deltas = await deltasQuery.Where(d => d.BranchId == branch.Id).OrderBy(d => d.CreatedAtUtc).ThenBy(d => d.Id).ToListAsync(ct);
        var ids = onlyIds?.Distinct().ToList() ?? deltas.Select(d => d.ObjectId).Distinct().ToList();
        var baseStates = await LoadStatesAtRevisionAsync(db, branch.BaseRevision, ct, onlyIds is null ? null : ids);
        return ApplyDeltas(baseStates, deltas.Where(d => ids.Contains(d.ObjectId)));
    }

    private static async Task<Branch> LoadOwnedBranchAsync(WebGisDbContext db, Guid branchId, Guid userId, CancellationToken ct, bool track = false)
    {
        var query = track ? db.Branches.AsQueryable() : db.Branches.AsNoTracking();
        var branch = await query.FirstOrDefaultAsync(b => b.Id == branchId, ct);
        if (branch is null || branch.OwnerId != userId) throw DomainException.NotFound("نسخه خصوصی یافت نشد");
        if (branch.State == "Abandoned") throw DomainException.Conflict("این نسخه خصوصی بایگانی/رهاشده است");
        return branch;
    }

    private static async Task<Guid> ResolveCreateAreaIdAsync(WebGisDbContext db, WebGisAuthz authz, Guid? requestedAreaId, CatalogLayer layer, CancellationToken ct)
    {
        var areas = await AreasModule.LoadActiveAreasAsync(db, ct);
        if (areas.Count == 0) throw DomainException.Forbidden("هیچ اموری به حساب شما تخصیص نیافته است", "no_area_access");
        if (requestedAreaId is Guid requested)
        {
            var requestedArea = areas.FirstOrDefault(a => a.Id == requested)
                ?? throw DomainException.Forbidden("به امور انتخاب‌شده دسترسی ندارید", "area_forbidden");
            await WebGisFeatureAccess.RequireAsync(authz, requestedArea, layer, "Create", ct);
            return requested;
        }
        var decisions = await WebGisFeatureAccess.DecideGranularAsync(authz, areas, [layer], ["Create"], ct);
        var allowedArea = areas.FirstOrDefault(a => decisions.GetValueOrDefault(WebGisFeatureAccess.Code(a, layer, "Create")));
        if (allowedArea is null) throw DomainException.Forbidden("مجوز درج در هیچ امور و لایه‌ای برای شما ثبت نشده است", "no_area_access");
        return allowedArea.Id;
    }

    private static async Task<Guid> ResolveUpdateAreaIdAsync(WebGisDbContext db, WebGisAuthz authz, Guid? currentAreaId, Guid? requestedAreaId, CatalogLayer layer, string action, CancellationToken ct)
    {
        var areas = await AreasModule.LoadActiveAreasAsync(db, ct);
        var current = areas.FirstOrDefault(a => a.Id == currentAreaId)
            ?? throw DomainException.NotFound("عارضه در این نسخه یافت نشد");
        await WebGisFeatureAccess.RequireAsync(authz, current, layer, action, ct);
        if (requestedAreaId is Guid requested && requested != current.Id)
        {
            var target = areas.FirstOrDefault(a => a.Id == requested)
                ?? throw DomainException.Forbidden("به امور انتخاب‌شده دسترسی ندارید", "area_forbidden");
            await WebGisFeatureAccess.RequireAsync(authz, target, layer, action == "Delete" ? "Delete" : "Update", ct);
            return target.Id;
        }
        return current.Id;
    }

    /// <summary>Reject branch workflow operations if a queued change targets an area/layer/action without permission.</summary>
    private static async Task EnsureBranchAreasAccessibleAsync(WebGisDbContext db, WebGisAuthz authz, Branch branch, CancellationToken ct)
    {
        var deltas = await db.Deltas.AsNoTracking().Where(d => d.BranchId == branch.Id).ToListAsync(ct);
        if (deltas.Count == 0) return;
        var areas = await db.Areas.AsNoTracking().ToDictionaryAsync(a => a.Id, ct);
        var layers = await db.Layers.AsNoTracking().OrderBy(l => l.SortOrder).ToListAsync(ct);
        var layerByType = layers.GroupBy(l => l.TypeId).ToDictionary(g => g.Key, g => g.First());
        string ActionOf(string op) => op switch { "Insert" => "Create", "Delete" => "Delete", _ => "Update" };
        var needed = deltas.Where(d => d.AreaId is not null)
            .Select(d =>
            {
                CatalogArea? area = null;
                CatalogLayer? layer = null;
                if (d.AreaId is Guid aid) areas.TryGetValue(aid, out area);
                if (d.TypeId is Guid tid) layerByType.TryGetValue(tid, out layer);
                return new { Area = area, Layer = layer, Action = ActionOf(d.Operation) };
            })
            .ToList();
        var codes = needed.Where(x => x.Area is not null && x.Layer is not null).Select(x => WebGisFeatureAccess.Code(x.Area!, x.Layer!, x.Action)).Distinct().ToList();
        var decisions = codes.Count == 0 ? new Dictionary<string, bool>() : await authz.DecideAsync(codes, ct);
        foreach (var item in needed)
        {
            if (item.Area is null || item.Layer is null || !decisions.GetValueOrDefault(WebGisFeatureAccess.Code(item.Area, item.Layer, item.Action)))
                throw DomainException.Forbidden("این نسخه خصوصی شامل تغییراتی در امور یا لایه‌ای است که مجوز آن را ندارید", "layer_area_forbidden");
        }
    }

    private static void EnsureOpen(Branch branch)
    {
        if (branch.State != "Open") throw DomainException.Conflict("این نسخه خصوصی دیگر قابل ویرایش نیست");
    }

    private static object BranchDto(Branch? b) => b is null
        ? new { }
        : new { b.Id, b.Name, b.BaseRevision, b.Head, b.State, b.CreatedAtUtc, b.UpdatedAtUtc, b.ReconcilePlanId, b.ReconcileTargetRevision };

    private static bool IsAbsent(FeatureSnapshot? s) => s is null || s.Deleted;

    private static bool Equivalent(FeatureSnapshot? a, FeatureSnapshot? b)
    {
        if (IsAbsent(a) && IsAbsent(b)) return true;
        if (a is null || b is null || a.Deleted || b.Deleted) return false;
        if (a.TypeId != b.TypeId || a.SchemaId != b.SchemaId || a.BusinessCode != b.BusinessCode || a.State != b.State) return false;
        if (a.Geom is null || b.Geom is null) return a.Geom is null && b.Geom is null;
        if (!a.Geom.EqualsExact(b.Geom, 1e-9)) return false;
        try
        {
            var na = JsonNode.Parse(a.AttrsJson ?? "{}");
            var nb = JsonNode.Parse(b.AttrsJson ?? "{}");
            return JsonNode.DeepEquals(na, nb);
        }
        catch { return a.AttrsJson == b.AttrsJson; }
    }

    private static Geometry ParseGeometry(JsonElement? geometry, string geometryKind)
    {
        if (geometry is null || geometry.Value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            throw DomainException.BadRequest("هندسه عارضه اجباری است");
        Geometry parsed;
        try { parsed = GeoReader.Read<Geometry>(geometry.Value.GetRawText()); }
        catch { throw DomainException.BadRequest("هندسه ارسالی GeoJSON معتبر نیست"); }
        if (parsed is null || parsed.IsEmpty) throw DomainException.BadRequest("هندسه عارضه نباید خالی باشد");
        var actual = parsed.GeometryType;
        if (!string.Equals(actual, geometryKind, StringComparison.OrdinalIgnoreCase))
            throw DomainException.BadRequest($"نوع هندسه باید {geometryKind} باشد اما {actual} ارسال شده است");
        if (!IsFinite(parsed)) throw DomainException.BadRequest("مختصات هندسه معتبر نیست");
        parsed.SRID = 4326;
        if (!parsed.IsValid && geometryKind == "Polygon") throw DomainException.BadRequest("چندضلعی ارسالی معتبر نیست");
        return parsed;
    }

    private static bool IsFinite(Geometry g) => g.Coordinates.All(c => double.IsFinite(c.X) && double.IsFinite(c.Y) && c.X is >= -180 and <= 180 && c.Y is >= -90 and <= 90);

    private static string ValidateBusinessCode(string? input)
    {
        var code = (input ?? "").Trim();
        if (code.Length == 0) throw DomainException.BadRequest("کد مکانی/کد کسب‌وکار عارضه اجباری است");
        if (code.Length > 120) throw DomainException.BadRequest("کد کسب‌وکار حداکثر ۱۲۰ نویسه است");
        return code;
    }

    private static void EnsureUniqueBusinessCode(IEnumerable<FeatureSnapshot> states, Guid typeId, string code, Guid? excludeId)
    {
        if (states.Any(s => !s.Deleted && s.TypeId == typeId && s.Id != excludeId && string.Equals(s.BusinessCode, code, StringComparison.OrdinalIgnoreCase)))
            throw DomainException.Conflict("کد کسب‌وکار در این نوع موجودیت تکراری است", "duplicate_business_code");
    }

    internal static async Task<string> ValidateAttrsAsync(WebGisDbContext db, Guid schemaId, JsonElement? attrsElement, CancellationToken ct, bool enforceRequired = true)
    {
        if (attrsElement is { ValueKind: not (JsonValueKind.Object or JsonValueKind.Undefined or JsonValueKind.Null) })
            throw DomainException.BadRequest("مقادیر attrs باید یک شیء JSON باشد");
        var attrs = attrsElement is { ValueKind: JsonValueKind.Object } obj ? JsonNode.Parse(obj.GetRawText())!.AsObject() : new JsonObject();
        var fields = await db.Fields.AsNoTracking().Where(f => f.SchemaId == schemaId).OrderBy(f => f.SortOrder).ToListAsync(ct);
        var domains = await db.DomainValues.AsNoTracking().Where(d => fields.Select(f => f.Id).Contains(d.FieldId) && d.Enabled).ToListAsync(ct);
        var errors = new Dictionary<string, string[]>();
        var allowedKeys = fields.Select(f => f.StableKey).ToHashSet();
        foreach (var key in attrs.Select(kv => kv.Key))
            if (!allowedKeys.Contains(key)) errors[key] = ["فیلد ناشناخته برای این نوع موجودیت/طرح‌واره مجاز نیست"];
        var normalized = new JsonObject();
        foreach (var f in fields)
        {
            var has = attrs.TryGetPropertyValue(f.StableKey, out var node);
            if ((!has || node is null) && f.Required && enforceRequired) { errors[f.StableKey] = [$"فیلد «{f.Title}» اجباری است"]; continue; }
            if (!has || node is null) continue;
            var ok = true; var msg = $"مقدار فیلد «{f.Title}» معتبر نیست";
            switch (f.DataType)
            {
                case "string":
                case "reference":
                    if (node is not JsonValue jv || jv.GetValueKind() != JsonValueKind.String) ok = false;
                    else if (f.Required && string.IsNullOrWhiteSpace(jv.GetValue<string>())) ok = false;
                    break;
                case "integer":
                    if (node is not JsonValue iv || !iv.TryGetValue<long>(out var longVal) || longVal < (long?)f.MinValue || longVal > (long?)f.MaxValue) ok = false;
                    break;
                case "decimal":
                    if (node is not JsonValue dv || !dv.TryGetValue<decimal>(out var decVal) || decVal < f.MinValue || decVal > f.MaxValue) ok = false;
                    break;
                case "boolean":
                    if (node is not JsonValue bv || bv.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False)) ok = false;
                    break;
                case "date":
                    if (node is not JsonValue dateV || dateV.GetValueKind() != JsonValueKind.String || !DateOnly.TryParse(dateV.GetValue<string>(), out _)) ok = false;
                    break;
                case "enum":
                    if (node is not JsonValue ev || ev.GetValueKind() != JsonValueKind.String || !domains.Any(d => d.FieldId == f.Id && d.Code == ev.GetValue<string>())) { ok = false; msg = $"مقدار فیلد «{f.Title}» باید یکی از مقادیر دامنه مجاز باشد"; }
                    break;
            }
            if (!ok) errors[f.StableKey] = [msg];
            else normalized[f.StableKey] = node.DeepClone();
        }
        if (errors.Count > 0) throw DomainException.BadRequest("پارامتر های ارسالی معتبر نیستند", errors: errors);
        return normalized.ToJsonString();
    }

    private static async Task CloseOpenHistoryRowsAsync(WebGisDbContext db, Guid featureId, long newRevision, CancellationToken ct)
    {
        var open = await db.FeatureHistories.Where(h => h.FeatureId == featureId && h.ValidToRevision == null).ToListAsync(ct);
        foreach (var row in open) row.ValidToRevision = newRevision;
    }

}
