using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using WebGis.Host.Common;
using WebGis.Host.Data;
using WebGis.Host.Gateway;
using WebGis.Host.Modules.Basemap;

namespace WebGis.Host.Modules;

public sealed record CreateEntityTypeRequest(string Code, string Title, string GeometryKind);
public sealed record DomainValueRequest(string Code, string Title);
public sealed record CreateFieldRequest(string Key, string Title, string Type, bool Required = false, string? Unit = null, decimal? Min = null, decimal? Max = null, List<DomainValueRequest>? EnumValues = null);
public sealed record CreateLayerRequest(string Code, string Title, Guid TypeId, object? Style = null, Guid? GroupId = null);
public sealed record LayerGroupWriteRequest(string? Code, string? Title, Guid? ParentGroupId = null, int SortOrder = 0);
public sealed record LayerGroupMoveRequest(Guid? GroupId);
public sealed record LayerStyleRequest(string? Color, string? StrokeColor, string? FillColor, double? StrokeWidth, double? FillOpacity, double? Radius, string? MarkerShape, string? LineDash, string? MarkerImage = null, string? HatchPattern = null, string? HatchColor = null, double? HatchOpacity = null, double? HatchSpacing = null);

public static partial class CatalogModule
{
    [GeneratedRegex(@"^[a-z][a-z0-9_]{1,60}$")]
    private static partial Regex CodeRegex();
    [GeneratedRegex(@"^[a-z][a-z0-9_-]{1,60}$")]
    private static partial Regex GroupCodeRegex();
    [GeneratedRegex(@"^[a-zA-Z][a-zA-Z0-9_]{0,60}$")]
    private static partial Regex FieldKeyRegex();
    [GeneratedRegex(@"^#[0-9a-fA-F]{6}$")]
    private static partial Regex HexColorRegex();
    private static readonly string[] MarkerShapes = ["circle", "triangle", "square", "diamond", "star", "cross"];
    private static readonly string[] LineDashes = ["solid", "dashed", "dotted"];
    private static readonly string[] HatchPatterns = ["none", "diagonal", "cross", "horizontal", "vertical", "dots"];

    public static IEndpointRouteBuilder MapCatalogEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/catalog", GetCatalog).RequireAuthorization();
        app.MapGet("/api/v1/basemaps", GetBasemaps).RequireAuthorization();
        app.MapPost("/api/v1/admin/entity-types", CreateEntityType).RequireAuthorization();
        app.MapPost("/api/v1/admin/entity-types/{typeId:guid}/fields", AddField).RequireAuthorization();
        app.MapPost("/api/v1/admin/layers", CreateLayer).RequireAuthorization();
        app.MapPut("/api/v1/admin/layers/{id:guid}/group", MoveLayer).RequireAuthorization();
        app.MapPut("/api/v1/admin/layers/{id:guid}/style", UpdateLayerStyle).RequireAuthorization();
        app.MapPost("/api/v1/admin/layer-groups", CreateLayerGroup).RequireAuthorization();
        app.MapPut("/api/v1/admin/layer-groups/{id:guid}", UpdateLayerGroup).RequireAuthorization();
        app.MapDelete("/api/v1/admin/layer-groups/{id:guid}", DeleteLayerGroup).RequireAuthorization();
        return app;
    }

    public static async Task<object> BuildCatalogAsync(WebGisDbContext db, IReadOnlyList<BasemapCatalogItem> basemaps, CancellationToken ct)
    {
        var types = await db.EntityTypes.AsNoTracking().OrderBy(t => t.Title).ToListAsync(ct);
        var schemas = await db.SchemaVersions.AsNoTracking().ToListAsync(ct);
        var fields = await db.Fields.AsNoTracking().OrderBy(f => f.SortOrder).ToListAsync(ct);
        var domains = await db.DomainValues.AsNoTracking().Where(d => d.Enabled).OrderBy(d => d.SortOrder).ToListAsync(ct);
        var layers = await db.Layers.AsNoTracking().OrderBy(l => l.SortOrder).ToListAsync(ct);
        var groups = await db.LayerGroups.AsNoTracking().OrderBy(g => g.SortOrder).ThenBy(g => g.Title).ToListAsync(ct);
        var reference = await db.ReferenceRevisions.AsNoTracking().FirstAsync(ct);

        var entityTypes = types.Select(t =>
        {
            var schema = schemas.FirstOrDefault(s => s.Id == t.CurrentSchemaId);
            var schemaFields = schema is null ? new List<CatalogField>() : fields.Where(f => f.SchemaId == schema.Id).ToList();
            return new
            {
                t.Id, t.Code, t.Title, t.GeometryKind, t.State,
                schema = schema is null ? null : new
                {
                    schema.Id, schema.Number, schema.State,
                    fields = schemaFields.Select(f => new
                    {
                        key = f.StableKey, f.Title, type = f.DataType, f.Required, f.Unit, f.MinValue, f.MaxValue,
                        enumValues = domains.Where(d => d.FieldId == f.Id).Select(d => new { d.Code, d.Title })
                    })
                }
            };
        }).ToList();

        var layerDtos = layers.Select(l =>
        {
            var type = types.FirstOrDefault(t => t.Id == l.TypeId);
            JsonElement style;
            try { style = JsonDocument.Parse(l.StyleJson).RootElement.Clone(); }
            catch { style = JsonDocument.Parse("{}").RootElement.Clone(); }
            return new
            {
                l.Id, l.Code, l.Title, l.TypeId, typeCode = type?.Code, geometryKind = type?.GeometryKind, l.IsVisible, l.GroupId,
                l.MinZoom, l.MaxZoom, style, l.SortOrder
            };
        }).ToList();

        var basemapDtos = basemaps.Select(b => new
        {
            b.Id, code = b.Id.ToString(), b.Title, kind = b.Protocol, url = "", projection = b.Crs, b.Attribution,
            isDefault = false, minZoom = 0, maxZoom = b.Levels.Count == 0 ? 0 : b.Levels.Count - 1, b.SortOrder
        }).ToList();
        var groupDtos = groups.Select(g => new { g.Id, g.Code, g.Title, g.ParentGroupId, g.SortOrder }).ToList();
        return new { entityTypes, layers = layerDtos, layerGroups = groupDtos, basemaps = basemapDtos, referenceRevision = reference.CurrentRevision };
    }

    private static async Task<IResult> GetCatalog(HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, BasemapCatalogService basemapCatalog, CancellationToken ct)
    {
        var basemaps = await basemapCatalog.GetAuthorizedAsync(authz, ct);
        return Results.Ok(await BuildCatalogAsync(db, basemaps, ct));
    }

    private static async Task<IResult> GetBasemaps(HttpContext ctx, WebGisAuthz authz, BasemapCatalogService basemapCatalog, CancellationToken ct)
    {
        var basemaps = await basemapCatalog.GetAuthorizedAsync(authz, ct);
        var items = basemaps.Select(b => new
        {
            b.Id, code = b.Id.ToString(), b.Title, kind = b.Protocol, url = "", projection = b.Crs, b.Attribution,
            isDefault = false, minZoom = 0, maxZoom = b.Levels.Count == 0 ? 0 : b.Levels.Count - 1, b.SortOrder
        });
        ctx.Response.Headers.CacheControl = "private, no-store";
        return Results.Ok(new { items });
    }

    private static async Task<IResult> CreateEntityType(CreateEntityTypeRequest request, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Administration.Layers", ct);
        var code = (request.Code ?? "").Trim().ToLowerInvariant();
        var title = (request.Title ?? "").Trim();
        var errors = new Dictionary<string, string[]>();
        if (!CodeRegex().IsMatch(code)) errors["code"] = ["کد نوع موجودیت باید با حرف کوچک لاتین شروع شود و فقط حروف کوچک، رقم و زیرخط داشته باشد"];
        if (string.IsNullOrWhiteSpace(title)) errors["title"] = ["عنوان فارسی نوع موجودیت اجباری است"];
        if (request.GeometryKind is not ("Point" or "LineString" or "Polygon" or "None")) errors["geometryKind"] = ["نوع هندسه باید Point، LineString، Polygon یا None باشد"];
        if (errors.Count > 0) throw DomainException.BadRequest("پارامتر های ارسالی معتبر نیستند", errors: errors);
        if (await db.EntityTypes.AnyAsync(t => t.Code == code, ct)) throw DomainException.Conflict("نوع موجودیتی با این کد از قبل وجود دارد", "duplicate_type");
        var type = new CatalogEntityType { Code = code, Title = title, GeometryKind = request.GeometryKind };
        var schema = new CatalogSchemaVersion { TypeId = type.Id, Number = 1, State = "Published" };
        type.CurrentSchemaId = schema.Id;
        db.EntityTypes.Add(type);
        db.SchemaVersions.Add(schema);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/catalog/types/{type.Id}", new { type.Id, type.Code, type.Title, type.GeometryKind, schema = new { schema.Id, schema.Number, schema.State } });
    }

    private static async Task<IResult> AddField(Guid typeId, CreateFieldRequest request, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Administration.Layers", ct);
        var type = await db.EntityTypes.FirstOrDefaultAsync(t => t.Id == typeId, ct) ?? throw DomainException.NotFound("نوع موجودیت یافت نشد");
        var key = (request.Key ?? "").Trim();
        var title = (request.Title ?? "").Trim();
        var errors = new Dictionary<string, string[]>();
        if (!FieldKeyRegex().IsMatch(key)) errors["key"] = ["کلید فیلد باید با حرف لاتین شروع شود و فقط حروف، رقم و زیرخط داشته باشد"];
        if (string.IsNullOrWhiteSpace(title)) errors["title"] = ["عنوان فیلد اجباری است"];
        if (request.Type is not ("string" or "integer" or "decimal" or "boolean" or "date" or "enum" or "reference")) errors["type"] = ["نوع فیلد پشتیبانی نمی‌شود"];
        if (request.Type == "enum" && (request.EnumValues is null || request.EnumValues.Count == 0)) errors["enumValues"] = ["فیلد انتخابی باید حداقل یک مقدار دامنه داشته باشد"];
        if (request.Min is not null && request.Max is not null && request.Min > request.Max) errors["min"] = ["حداقل نباید بزرگ‌تر از حداکثر باشد"];
        if (errors.Count > 0) throw DomainException.BadRequest("پارامتر های ارسالی معتبر نیستند", errors: errors);
        var current = await db.SchemaVersions.Where(s => s.TypeId == typeId).OrderByDescending(s => s.Number).FirstOrDefaultAsync(ct)
                      ?? throw DomainException.Domain("نوع موجودیت نسخه طرح‌واره ندارد");
        if (await db.Fields.AnyAsync(f => f.SchemaId == current.Id && f.StableKey == key, ct))
            throw DomainException.Conflict("فیلد با این کلید در طرح‌واره فعلی وجود دارد", "duplicate_field");
        // New immutable schema version: copy existing fields and append the new one. Old feature snapshots keep their old schema id.
        var next = new CatalogSchemaVersion { TypeId = typeId, Number = current.Number + 1, State = "Published" };
        db.SchemaVersions.Add(next);
        var existingFields = await db.Fields.Where(f => f.SchemaId == current.Id).ToListAsync(ct);
        var existingDomains = await db.DomainValues.AsNoTracking().Where(d => existingFields.Select(f => f.Id).Contains(d.FieldId)).ToListAsync(ct);
        var fieldMap = new Dictionary<Guid, Guid>();
        foreach (var old in existingFields)
        {
            var copy = new CatalogField { SchemaId = next.Id, StableKey = old.StableKey, Title = old.Title, DataType = old.DataType, Required = old.Required, Unit = old.Unit, MinValue = old.MinValue, MaxValue = old.MaxValue, SortOrder = old.SortOrder };
            fieldMap[old.Id] = copy.Id;
            db.Fields.Add(copy);
            foreach (var dv in existingDomains.Where(d => d.FieldId == old.Id))
                db.DomainValues.Add(new CatalogDomainValue { FieldId = copy.Id, Code = dv.Code, Title = dv.Title, SortOrder = dv.SortOrder, Enabled = dv.Enabled });
        }
        var field = new CatalogField
        {
            SchemaId = next.Id, StableKey = key, Title = title, DataType = request.Type, Required = request.Required,
            Unit = string.IsNullOrWhiteSpace(request.Unit) ? null : request.Unit.Trim(), MinValue = request.Min, MaxValue = request.Max,
            SortOrder = existingFields.Count == 0 ? 1 : existingFields.Max(f => f.SortOrder) + 1
        };
        db.Fields.Add(field);
        var order = 1;
        foreach (var dv in request.EnumValues ?? [])
            db.DomainValues.Add(new CatalogDomainValue { FieldId = field.Id, Code = dv.Code.Trim(), Title = dv.Title.Trim(), SortOrder = order++ });
        type.CurrentSchemaId = next.Id;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { typeId = type.Id, schemaId = next.Id, number = next.Number, fieldKey = field.StableKey });
    }

    private static async Task<IResult> CreateLayer(CreateLayerRequest request, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Administration.Layers", ct);
        var code = (request.Code ?? "").Trim().ToLowerInvariant();
        var title = (request.Title ?? "").Trim();
        if (!CodeRegex().IsMatch(code) || string.IsNullOrWhiteSpace(title)) throw DomainException.BadRequest("کد و عنوان لایه معتبر نیستند");
        if (!await db.EntityTypes.AnyAsync(t => t.Id == request.TypeId, ct)) throw DomainException.NotFound("نوع موجودیت یافت نشد");
        if (await db.Layers.AnyAsync(l => l.Code == code, ct)) throw DomainException.Conflict("لایه‌ای با این کد از قبل وجود دارد", "duplicate_layer");
        if (request.GroupId is not null && !await db.LayerGroups.AnyAsync(g => g.Id == request.GroupId.Value, ct))
            throw DomainException.BadRequest("گروه لایه انتخاب‌شده یافت نشد");
        var style = request.Style is null ? new { color = "#0b6272", strokeColor = "#084b58", fillColor = "#0b6272", fillOpacity = 0.5, strokeWidth = 2, radius = 6 } : request.Style;
        var layer = new CatalogLayer
        {
            TypeId = request.TypeId, Code = code, Title = title, GroupId = request.GroupId,
            StyleJson = JsonSerializer.Serialize(style, ApiJson.Options),
            SortOrder = (await db.Layers.MaxAsync(l => (int?)l.SortOrder, ct) ?? 0) + 1
        };
        db.Layers.Add(layer);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/catalog/layers/{layer.Id}", new { layer.Id, layer.Code, layer.Title, layer.TypeId, layer.GroupId });
    }

    private static async Task<IResult> CreateLayerGroup(LayerGroupWriteRequest request, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Administration.Layers", ct);
        var code = ValidateGroupCode(request.Code);
        var title = ValidateGroupTitle(request.Title);
        if (await db.LayerGroups.AnyAsync(g => g.Code == code, ct)) throw DomainException.Conflict("گروه لایه با این کد از قبل وجود دارد", "duplicate_layer_group");
        await ValidateGroupParentAsync(db, request.ParentGroupId, null, ct);
        var group = new CatalogLayerGroup { Code = code, Title = title, ParentGroupId = request.ParentGroupId, SortOrder = request.SortOrder };
        db.LayerGroups.Add(group);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/catalog/layer-groups/{group.Id}", new { group.Id, group.Code, group.Title, group.ParentGroupId, group.SortOrder });
    }

    private static async Task<IResult> UpdateLayerGroup(Guid id, LayerGroupWriteRequest request, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Administration.Layers", ct);
        var group = await db.LayerGroups.FirstOrDefaultAsync(g => g.Id == id, ct) ?? throw DomainException.NotFound("گروه لایه یافت نشد");
        var code = ValidateGroupCode(request.Code);
        var title = ValidateGroupTitle(request.Title);
        if (await db.LayerGroups.AnyAsync(g => g.Id != id && g.Code == code, ct)) throw DomainException.Conflict("گروه لایه با این کد از قبل وجود دارد", "duplicate_layer_group");
        await ValidateGroupParentAsync(db, request.ParentGroupId, id, ct);
        group.Code = code; group.Title = title; group.ParentGroupId = request.ParentGroupId; group.SortOrder = request.SortOrder;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { group.Id, group.Code, group.Title, group.ParentGroupId, group.SortOrder });
    }

    private static async Task<IResult> DeleteLayerGroup(Guid id, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Administration.Layers", ct);
        var group = await db.LayerGroups.FirstOrDefaultAsync(g => g.Id == id, ct);
        if (group is null) return Results.NoContent();
        if (await db.LayerGroups.AnyAsync(g => g.ParentGroupId == id, ct)) throw DomainException.Conflict("این گروه دارای زیرگروه است و حذف نمی‌شود", "layer_group_in_use");
        if (await db.Layers.AnyAsync(l => l.GroupId == id, ct)) throw DomainException.Conflict("این گروه دارای لایه است؛ ابتدا لایه‌ها را جابه‌جا کنید", "layer_group_in_use");
        db.LayerGroups.Remove(group);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> MoveLayer(Guid id, LayerGroupMoveRequest request, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Administration.Layers", ct);
        var layer = await db.Layers.FirstOrDefaultAsync(l => l.Id == id, ct) ?? throw DomainException.NotFound("لایه یافت نشد");
        if (request.GroupId is not null && !await db.LayerGroups.AnyAsync(g => g.Id == request.GroupId.Value, ct))
            throw DomainException.BadRequest("گروه لایه انتخاب‌شده یافت نشد");
        layer.GroupId = request.GroupId;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { layer.Id, layer.GroupId });
    }

    private static async Task<IResult> UpdateLayerStyle(Guid id, LayerStyleRequest request, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Administration.Layers", ct);
        var layer = await db.Layers.FirstOrDefaultAsync(l => l.Id == id, ct) ?? throw DomainException.NotFound("لایه یافت نشد");
        var style = new Dictionary<string, object?>();
        try
        {
            using var doc = JsonDocument.Parse(layer.StyleJson);
            foreach (var property in doc.RootElement.EnumerateObject())
                style[property.Name] = JsonSerializer.Deserialize<object?>(property.Value.GetRawText());
        }
        catch { /* malformed legacy style is replaced by the submitted values */ }
        if (request.Color is not null) style["color"] = ValidateHexColor(request.Color, "رنگ اصلی");
        if (request.StrokeColor is not null) style["strokeColor"] = ValidateHexColor(request.StrokeColor, "رنگ خط/حاشیه");
        if (request.FillColor is not null) style["fillColor"] = ValidateHexColor(request.FillColor, "رنگ پر");
        if (request.StrokeWidth is double strokeWidth)
        {
            if (strokeWidth < 0.5 || strokeWidth > 20) throw DomainException.BadRequest("ضخامت خط/حاشیه باید بین ۰٫۵ تا ۲۰ باشد");
            style["strokeWidth"] = strokeWidth;
        }
        if (request.FillOpacity is double fillOpacity)
        {
            if (fillOpacity < 0.05 || fillOpacity > 1) throw DomainException.BadRequest("شفافیت پر باید بین ۰٫۰۵ تا ۱ باشد");
            style["fillOpacity"] = fillOpacity;
        }
        if (request.Radius is double radius)
        {
            if (radius < 3 || radius > 30) throw DomainException.BadRequest("اندازه نماد باید بین ۳ تا ۳۰ باشد");
            style["radius"] = radius;
        }
        if (request.MarkerShape is not null)
        {
            var shape = request.MarkerShape.Trim().ToLowerInvariant();
            if (!MarkerShapes.Contains(shape)) throw DomainException.BadRequest("شکل نماد نامعتبر است");
            style["markerShape"] = shape;
        }
        if (request.LineDash is not null)
        {
            var dash = request.LineDash.Trim().ToLowerInvariant();
            if (!LineDashes.Contains(dash)) throw DomainException.BadRequest("نوع خط نامعتبر است");
            style["lineDash"] = dash;
        }
        if (request.MarkerImage is not null)
        {
            var image = request.MarkerImage.Trim();
            if (image.Length == 0) style.Remove("markerImage");
            else
            {
                ValidatePngDataUrl(image);
                style["markerImage"] = image;
            }
        }
        if (request.HatchPattern is not null)
        {
            var hatch = request.HatchPattern.Trim().ToLowerInvariant();
            if (!HatchPatterns.Contains(hatch)) throw DomainException.BadRequest("الگوی هاشور نامعتبر است");
            style["hatchPattern"] = hatch;
        }
        if (request.HatchColor is not null) style["hatchColor"] = ValidateHexColor(request.HatchColor, "رنگ هاشور");
        if (request.HatchOpacity is double hatchOpacity)
        {
            if (hatchOpacity < 0.05 || hatchOpacity > 1) throw DomainException.BadRequest("شفافیت هاشور باید بین ۰٫۰۵ تا ۱ باشد");
            style["hatchOpacity"] = hatchOpacity;
        }
        if (request.HatchSpacing is double hatchSpacing)
        {
            if (hatchSpacing < 3 || hatchSpacing > 24) throw DomainException.BadRequest("فاصله خطوط هاشور باید بین ۳ تا ۲۴ باشد");
            style["hatchSpacing"] = hatchSpacing;
        }
        layer.StyleJson = JsonSerializer.Serialize(style, ApiJson.Options);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { layer.Id, layer.Code, style = JsonSerializer.Deserialize<JsonElement>(layer.StyleJson) });
    }

    private static string ValidateHexColor(string input, string label)
    {
        var value = input.Trim();
        if (!HexColorRegex().IsMatch(value)) throw DomainException.BadRequest($"{label} باید کد رنگ شش‌رقمی مانند #0b6272 باشد");
        return value;
    }

    private static void ValidatePngDataUrl(string image)
    {
        const string prefix = "data:image/png;base64,";
        if (!image.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw DomainException.BadRequest("فقط تصویر PNG با قالب data:image/png;base64 مجاز است");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(image[prefix.Length..]); }
        catch { throw DomainException.BadRequest("محتوای تصویر PNG معتبر نیست"); }
        if (bytes.Length < 24 || bytes.Length > 512 * 1024)
            throw DomainException.BadRequest("حجم تصویر PNG باید حداکثر ۵۱۲ کیلوبایت باشد");
        var signature = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        if (!bytes.AsSpan(0, 8).SequenceEqual(signature))
            throw DomainException.BadRequest("فایل انتخاب‌شده PNG معتبر نیست");
        var width = (bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19];
        var height = (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23];
        if (width <= 0 || height <= 0 || width > 1024 || height > 1024)
            throw DomainException.BadRequest("ابعاد تصویر PNG باید حداکثر ۱۰۲۴×۱۰۲۴ باشد");
    }

    private static string ValidateGroupCode(string? input)
    {
        var code = (input ?? "").Trim().ToLowerInvariant();
        if (!GroupCodeRegex().IsMatch(code)) throw DomainException.BadRequest("کد گروه لایه باید با حرف کوچک لاتین شروع شود و فقط حروف کوچک، رقم، زیرخط یا خط تیره داشته باشد");
        return code;
    }

    private static string ValidateGroupTitle(string? input)
    {
        var title = (input ?? "").Trim();
        if (string.IsNullOrWhiteSpace(title)) throw DomainException.BadRequest("عنوان گروه لایه اجباری است");
        return title;
    }

    private static async Task ValidateGroupParentAsync(WebGisDbContext db, Guid? parentId, Guid? selfId, CancellationToken ct)
    {
        if (parentId is null) return;
        if (parentId == selfId) throw DomainException.Domain("گروه لایه نمی‌تواند والد خودش باشد");
        var parent = await db.LayerGroups.AsNoTracking().FirstOrDefaultAsync(g => g.Id == parentId.Value, ct) ?? throw DomainException.BadRequest("گروه لایه والد یافت نشد");
        var cursor = parent; var guard = 0;
        while (cursor.ParentGroupId is not null && guard++ < 100)
        {
            if (cursor.ParentGroupId == selfId) throw DomainException.Domain("سلسله‌مراتب گروه‌های لایه نمی‌تواند چرخه داشته باشد");
            cursor = await db.LayerGroups.AsNoTracking().FirstOrDefaultAsync(g => g.Id == cursor.ParentGroupId.Value, ct);
            if (cursor is null) break;
        }
    }
}
