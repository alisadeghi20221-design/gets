using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO;
using WebGis.Host.Common;
using WebGis.Host.Data;
using WebGis.Host.Gateway;

namespace WebGis.Host.Modules;

public sealed record TemplateWriteRequest(Guid TypeId, string? Name, string? Description, JsonElement? Defaults, bool IsActive = true);
public sealed record TemplateFromBranchRequest(Guid BranchId, Guid ParentFeatureId, List<Guid>? ChildFeatureIds, string? Name, string? Description);

public static class TemplatesModule
{
    public static IEndpointRouteBuilder MapTemplatesEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/templates").RequireAuthorization();
        g.MapGet("", List);
        g.MapPost("", Create);
        g.MapPost("/from-branch", CreateFromBranch);
        g.MapPut("/{id:guid}", Update);
        g.MapDelete("/{id:guid}", Delete);
        return app;
    }

    private static JsonElement ParseDefaults(string json)
    {
        try { return JsonDocument.Parse(json).RootElement.Clone(); }
        catch { return JsonDocument.Parse("{}").RootElement.Clone(); }
    }

    private static JsonElement? ParseComposite(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonDocument.Parse(json).RootElement.Clone(); }
        catch { return null; }
    }

    private static object Dto(FeatureTemplate template, string? typeCode) => new
    {
        template.Id, template.TypeId, typeCode, template.Name, template.Description,
        defaults = ParseDefaults(template.DefaultsJson), composite = ParseComposite(template.CompositeJson),
        template.IsActive, template.CreatedAtUtc, template.UpdatedAtUtc
    };

    private static async Task<IResult> List(Guid? typeId, bool? includeInactive, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Templates.Execute", ct);
        if (includeInactive == true) await authz.RequireAsync("WebGIS.Templates.Manage", ct);
        var query = db.FeatureTemplates.AsNoTracking();
        if (typeId is not null) query = query.Where(t => t.TypeId == typeId.Value);
        if (includeInactive != true) query = query.Where(t => t.IsActive);
        var rows = await query.OrderBy(t => t.Name).ToListAsync(ct);
        var types = await db.EntityTypes.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Code, ct);
        return Results.Ok(new { items = rows.Select(t => Dto(t, types.GetValueOrDefault(t.TypeId))) });
    }

    private static async Task<IResult> Create(TemplateWriteRequest request, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Templates.Manage", ct);
        var type = await db.EntityTypes.FirstOrDefaultAsync(t => t.Id == request.TypeId, ct) ?? throw DomainException.NotFound("نوع موجودیت یافت نشد");
        var name = ValidateName(request.Name);
        if (await db.FeatureTemplates.AnyAsync(t => t.TypeId == request.TypeId && t.Name == name, ct))
            throw DomainException.Conflict("قالبی با این نام برای این نوع موجودیت از قبل وجود دارد", "duplicate_template");
        var defaults = await ValidateDefaultsAsync(db, type, request.Defaults, ct);
        var now = DateTime.UtcNow;
        var template = new FeatureTemplate
        {
            TypeId = type.Id, Name = name, Description = (request.Description ?? "").Trim(), DefaultsJson = defaults,
            IsActive = request.IsActive, CreatedByUserId = ctx.User.UserId(), UpdatedByUserId = ctx.User.UserId(), CreatedAtUtc = now, UpdatedAtUtc = now
        };
        db.FeatureTemplates.Add(template);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/templates/{template.Id}", Dto(template, type.Code));
    }

    private static async Task<IResult> Update(Guid id, TemplateWriteRequest request, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Templates.Manage", ct);
        var template = await db.FeatureTemplates.FirstOrDefaultAsync(t => t.Id == id, ct) ?? throw DomainException.NotFound("قالب درج یافت نشد");
        var type = await db.EntityTypes.FirstOrDefaultAsync(t => t.Id == request.TypeId, ct) ?? throw DomainException.NotFound("نوع موجودیت یافت نشد");
        var name = ValidateName(request.Name);
        if (await db.FeatureTemplates.AnyAsync(t => t.Id != id && t.TypeId == request.TypeId && t.Name == name, ct))
            throw DomainException.Conflict("قالبی با این نام برای این نوع موجودیت از قبل وجود دارد", "duplicate_template");
        template.DefaultsJson = await ValidateDefaultsAsync(db, type, request.Defaults, ct);
        template.TypeId = type.Id; template.Name = name; template.Description = (request.Description ?? "").Trim();
        template.IsActive = request.IsActive; template.UpdatedByUserId = ctx.User.UserId(); template.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return Results.Ok(Dto(template, type.Code));
    }

    private static async Task<IResult> CreateFromBranch(TemplateFromBranchRequest request, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Templates.Execute", ct);
        await authz.RequireAsync("WebGIS.Versioning.EditPrivate", ct);
        var userId = ctx.User.UserId();
        var branch = await db.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == request.BranchId && b.OwnerId == userId && b.State == "Open", ct)
            ?? throw DomainException.NotFound("نسخه خصوصی فعال یافت نشد", "branch_not_found");
        var effective = await VersioningModule.LoadEffectiveAsync(db, branch, ct);
        if (!effective.TryGetValue(request.ParentFeatureId, out var parent) || parent.Deleted || parent.Geom is null)
            throw DomainException.NotFound("تجهیز والد در این نسخه یافت نشد", "template_parent_not_found");
        var types = await db.EntityTypes.AsNoTracking().ToDictionaryAsync(t => t.Id, ct);
        if (!types.TryGetValue(parent.TypeId, out var parentType)) throw DomainException.NotFound("نوع تجهیز والد یافت نشد");
        var name = ValidateName(request.Name);
        if (await db.FeatureTemplates.AnyAsync(t => t.TypeId == parent.TypeId && t.Name == name, ct))
            throw DomainException.Conflict("قالبی با این نام برای این نوع موجودیت از قبل وجود دارد", "duplicate_template");
        var childIds = (request.ChildFeatureIds ?? []).Where(id => id != request.ParentFeatureId).Distinct().ToList();
        if (childIds.Count == 0) throw DomainException.BadRequest("حداقل یک تجهیز فرزند برای ساخت قالب انتخاب کنید");
        if (childIds.Count > 100) throw DomainException.BadRequest("حداکثر ۱۰۰ تجهیز فرزند در هر قالب مجاز است");

        var areas = await db.Areas.AsNoTracking().ToDictionaryAsync(a => a.Id, ct);
        var layerByType = (await db.Layers.AsNoTracking().OrderBy(l => l.SortOrder).ToListAsync(ct)).GroupBy(l => l.TypeId).ToDictionary(g => g.Key, g => g.First());
        await WebGisFeatureAccess.RequireAsync(authz, parent.AreaId is Guid parentAreaId ? areas.GetValueOrDefault(parentAreaId) : null, layerByType.GetValueOrDefault(parent.TypeId), "Create", ct);

        var (anchorLon, anchorLat) = AnchorOf(parent.Geom);
        var lonScale = Math.Max(1e-6, 111320.0 * Math.Cos(anchorLat * Math.PI / 180));
        var components = new JsonArray();
        foreach (var childId in childIds)
        {
            if (!effective.TryGetValue(childId, out var child) || child.Deleted || child.Geom is null)
                throw DomainException.BadRequest("یکی از تجهیزات فرزند انتخاب‌شده در این نسخه خصوصی یافت نشد");
            if (!types.TryGetValue(child.TypeId, out var childType)) throw DomainException.NotFound("نوع تجهیز فرزند یافت نشد");
            await WebGisFeatureAccess.RequireAsync(authz, child.AreaId is Guid childAreaId ? areas.GetValueOrDefault(childAreaId) : null, layerByType.GetValueOrDefault(child.TypeId), "Create", ct);
            JsonNode attrs;
            try { attrs = JsonNode.Parse(child.AttrsJson ?? "{}")?.DeepClone() ?? new JsonObject(); }
            catch { attrs = new JsonObject(); }
            components.Add(new JsonObject
            {
                ["typeId"] = child.TypeId.ToString(), ["typeCode"] = childType.Code, ["typeTitle"] = childType.Title,
                ["relativeGeometry"] = RelativeGeometry(child.Geom, anchorLon, anchorLat, lonScale), ["attrs"] = attrs,
            });
        }
        var composite = new JsonObject { ["version"] = 1, ["components"] = components };
        string defaults;
        using (var parentAttrsDoc = JsonDocument.Parse(parent.AttrsJson ?? "{}"))
            defaults = await ValidateDefaultsAsync(db, parentType, parentAttrsDoc.RootElement.Clone(), ct);
        var now = DateTime.UtcNow;
        var template = new FeatureTemplate
        {
            TypeId = parent.TypeId, Name = name, Description = (request.Description ?? "").Trim(), DefaultsJson = defaults,
            CompositeJson = composite.ToJsonString(), IsActive = true, CreatedByUserId = userId, UpdatedByUserId = userId,
            CreatedAtUtc = now, UpdatedAtUtc = now
        };
        db.FeatureTemplates.Add(template);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/templates/{template.Id}", Dto(template, parentType.Code));
    }

    private static (double Lon, double Lat) AnchorOf(Geometry geometry)
    {
        var point = geometry is Point p ? p : geometry is Polygon or MultiPolygon ? geometry.InteriorPoint : geometry.Centroid;
        if (point is null || point.IsEmpty) throw DomainException.BadRequest("هندسه تجهیز والد معتبر نیست");
        return (point.X, point.Y);
    }

    private static JsonNode RelativeGeometry(Geometry geometry, double anchorLon, double anchorLat, double lonScale)
    {
        var node = JsonNode.Parse(GeoWriter.Write(geometry)) ?? throw DomainException.BadRequest("هندسه تجهیز فرزند نامعتبر است");
        if (node is JsonObject obj && obj["coordinates"] is JsonNode coords)
            obj["coordinates"] = ToRelativeCoordinates(coords, anchorLon, anchorLat, lonScale);
        return node;
    }

    private static JsonNode? ToRelativeCoordinates(JsonNode? node, double anchorLon, double anchorLat, double lonScale)
    {
        const double latScale = 111320.0;
        if (node is JsonArray array)
        {
            if (array.Count >= 2 && TryNumber(array[0], out var lon) && TryNumber(array[1], out var lat))
                return new JsonArray((lon - anchorLon) * lonScale, (lat - anchorLat) * latScale);
            var result = new JsonArray();
            foreach (var item in array) result.Add(ToRelativeCoordinates(item, anchorLon, anchorLat, lonScale));
            return result;
        }
        return node?.DeepClone();
    }

    private static bool TryNumber(JsonNode? node, out double value)
    {
        value = 0;
        if (node is not JsonValue jsonValue || jsonValue.GetValueKind() != JsonValueKind.Number) return false;
        return double.TryParse(jsonValue.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private static readonly GeoJsonWriter GeoWriter = new();

    private static async Task<IResult> Delete(Guid id, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Templates.Manage", ct);
        var template = await db.FeatureTemplates.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (template is not null) { db.FeatureTemplates.Remove(template); await db.SaveChangesAsync(ct); }
        return Results.NoContent();
    }

    private static string ValidateName(string? input)
    {
        var name = (input ?? "").Trim();
        if (name.Length == 0) throw DomainException.BadRequest("نام قالب درج اجباری است");
        if (name.Length > 200) throw DomainException.BadRequest("نام قالب حداکثر ۲۰۰ نویسه است");
        return name;
    }

    private static async Task<string> ValidateDefaultsAsync(WebGisDbContext db, CatalogEntityType type, JsonElement? defaults, CancellationToken ct)
    {
        if (defaults is { ValueKind: not (JsonValueKind.Object or JsonValueKind.Undefined or JsonValueKind.Null) })
            throw DomainException.BadRequest("مقادیر پیش‌فرض قالب باید یک شیء JSON باشد");
        if (defaults is null || defaults.Value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            return "{}";
        var schemaId = type.CurrentSchemaId ?? throw DomainException.Domain("نوع موجودیت طرح‌واره ندارد");
        // Templates may intentionally prefill only part of the attributes (for example geometry-derived values are entered later).
        return await VersioningModule.ValidateAttrsAsync(db, schemaId, defaults, ct, enforceRequired: false);
    }
}
