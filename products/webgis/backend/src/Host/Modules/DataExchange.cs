using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO;
using WebGis.Host.Common;
using WebGis.Host.Data;
using WebGis.Host.Gateway;

namespace WebGis.Host.Modules;

/// <summary>
/// Layer-level GIS data exchange. GDAL/OGR (installed in the WebGIS image) does the format
/// conversion; WebGIS keeps its own authorization, attribute validation and version history.
/// Imports become a new catalog layer in the published reference revision (one new revision).
/// </summary>
public static partial class DataExchangeModule
{
    private const long MaxUploadBytes = 100L * 1024 * 1024;
    private const long MaxExtractedBytes = 200L * 1024 * 1024;
    private const int MaxFeatures = 50_000;
    private static readonly GeoJsonReader GeoReader = new();
    private static readonly GeoJsonWriter GeoWriter = new();
    private static readonly HashSet<string> ReservedProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "business_code", "area_code", "area_title", "state", "revision",
        "id", "tessellate", "extrude", "visibility", "altitudeMode"
    };

    [GeneratedRegex(@"^[a-zA-Z][a-zA-Z0-9_]{0,60}$")]
    private static partial Regex FieldKeyRegex();

    private sealed record FeatureInput(Geometry Geometry, string GeometryKind, JsonObject Properties);
    private sealed record ColumnInput(string SourceName, string Key, string Title, string DataType);
    private sealed record SourceLayer(string Name, long FeatureCount);

    public static IEndpointRouteBuilder MapDataExchangeEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/export/layers/{layerId:guid}", ExportLayer).RequireAuthorization();
        app.MapPost("/api/v1/import/layers", ImportLayer).RequireAuthorization();
        return app;
    }

    // ------------------------------------------------------------------ export
    private static async Task<IResult> ExportLayer(Guid layerId, string? format, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAnyAsync(ct, "WebGIS.Map.View", "WebGIS.Equipment.View");
        var layer = await db.Layers.AsNoTracking().FirstOrDefaultAsync(l => l.Id == layerId, ct) ?? throw DomainException.NotFound("لایه یافت نشد");
        var fmt = (format ?? "geojson").Trim().ToLowerInvariant();
        if (fmt == "mdb")
            throw DomainException.BadRequest("خروجی MDB پشتیبانی نمی‌شود؛ برای خروجی از File Geodatabase (GDB) یا Shapefile استفاده کنید", "export_format_unsupported");
        if (fmt is not ("shp" or "shapefile" or "kml" or "kmz" or "gdb" or "geojson" or "json"))
            throw DomainException.BadRequest("فرمت خروجی پشتیبانی نمی‌شود (shp، kml، kmz، gdb، geojson)", "export_format_unsupported");
        var accessibleAreas = await AreasModule.AccessibleAreaIdsAsync(db, authz, ct);
        if (accessibleAreas.Count == 0) throw DomainException.Forbidden("به هیچ اموری دسترسی ندارید", "no_area_access");
        var areas = await db.Areas.AsNoTracking().Where(a => accessibleAreas.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        var heads = await db.FeatureHeads.AsNoTracking()
            .Where(h => h.TypeId == layer.TypeId && h.AreaId != null && accessibleAreas.Contains(h.AreaId.Value))
            .OrderBy(h => h.BusinessCode).ToListAsync(ct);
        if (heads.Count == 0) throw DomainException.Domain("برای این لایه در امور قابل دسترسی شما عارضه‌ای برای خروجی وجود ندارد", "empty_layer");

        var features = new JsonArray();
        foreach (var head in heads)
        {
            JsonObject attrs;
            try { attrs = JsonNode.Parse(head.AttrsJson ?? "{}") as JsonObject ?? new JsonObject(); }
            catch { attrs = new JsonObject(); }
            var props = new JsonObject { ["business_code"] = head.BusinessCode };
            if (head.AreaId is Guid areaId && areas.TryGetValue(areaId, out var area))
            {
                props["area_code"] = area.Code;
                props["area_title"] = area.Title;
            }
            props["state"] = head.State;
            props["revision"] = head.Revision;
            foreach (var kv in attrs)
                if (!props.ContainsKey(kv.Key)) props[kv.Key] = kv.Value?.DeepClone();
            JsonNode? geomNode;
            try { geomNode = JsonNode.Parse(GeoWriter.Write(head.Geom)); }
            catch { geomNode = null; }
            var feature = new JsonObject
            {
                ["type"] = "Feature",
                ["geometry"] = geomNode,
                ["properties"] = props,
            };
            features.Add(feature);
        }
        var collection = new JsonObject { ["type"] = "FeatureCollection", ["features"] = features };
        var geojson = collection.ToJsonString();
        var work = Path.Combine(Path.GetTempPath(), "webgis-export-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            var source = Path.Combine(work, "features.geojson");
            await File.WriteAllTextAsync(source, geojson, new UTF8Encoding(false), ct);
            var layerName = layer.Code;
            switch (fmt)
            {
                case "geojson":
                case "json":
                    return Results.File(Encoding.UTF8.GetBytes(geojson), "application/geo+json; charset=utf-8", $"{layer.Code}.geojson");
                case "kml":
                {
                    var output = Path.Combine(work, "output.kml");
                    await RunOgr2OgrAsync(work, ["-f", "KML", output, source], ct);
                    return Results.File(await File.ReadAllBytesAsync(output, ct), "application/vnd.google-earth.kml+xml", $"{layer.Code}.kml");
                }
                case "kmz":
                {
                    var output = Path.Combine(work, "output.kmz");
                    await RunOgr2OgrAsync(work, ["-f", "LIBKML", output, source], ct);
                    return Results.File(await File.ReadAllBytesAsync(output, ct), "application/vnd.google-earth.kmz", $"{layer.Code}.kmz");
                }
                case "shp":
                case "shapefile":
                {
                    var dir = Path.Combine(work, "shapefile");
                    Directory.CreateDirectory(dir);
                    await RunOgr2OgrAsync(work, ["-f", "ESRI Shapefile", dir, source, "-nln", layerName, "-lco", "ENCODING=UTF-8"], ct);
                    var zip = Path.Combine(work, "shapefile.zip");
                    ZipFile.CreateFromDirectory(dir, zip, CompressionLevel.Fastest, includeBaseDirectory: false);
                    return Results.File(await File.ReadAllBytesAsync(zip, ct), "application/zip", $"{layer.Code}_shp.zip");
                }
                case "gdb":
                {
                    var gdb = Path.Combine(work, layerName + ".gdb");
                    await RunOgr2OgrAsync(work, ["-f", "OpenFileGDB", gdb, source, "-nln", layerName], ct);
                    var zip = Path.Combine(work, "gdb.zip");
                    ZipFile.CreateFromDirectory(gdb, zip, CompressionLevel.Fastest, includeBaseDirectory: true);
                    return Results.File(await File.ReadAllBytesAsync(zip, ct), "application/zip", $"{layer.Code}_gdb.zip");
                }
                default:
                    throw DomainException.BadRequest("فرمت خروجی پشتیبانی نمی‌شود", "export_format_unsupported");
            }
        }
        finally
        {
            try { Directory.Delete(work, true); } catch { /* best-effort temp cleanup */ }
        }
    }

    // ------------------------------------------------------------------ import
    private static async Task<IResult> ImportLayer(HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Field.Import", ct);
        if (!ctx.Request.HasFormContentType) throw DomainException.BadRequest("درخواست باید از نوع multipart/form-data باشد");
        var form = await ctx.Request.ReadFormAsync(ct);
        var file = form.Files.GetFile("file") ?? throw DomainException.BadRequest("فایل ورودی ارسال نشده است");
        if (file.Length <= 0) throw DomainException.BadRequest("فایل ورودی خالی است");
        if (file.Length > MaxUploadBytes) throw DomainException.BadRequest("حجم فایل ورودی حداکثر ۱۰۰ مگابایت است");
        var originalName = Path.GetFileName(file.FileName ?? "import");
        var ext = Path.GetExtension(originalName).ToLowerInvariant();
        if (ext is not (".zip" or ".kml" or ".kmz" or ".mdb" or ".geojson" or ".json"))
            throw DomainException.BadRequest("فرمت فایل پشتیبانی نمی‌شود؛ مجاز: zip (Shapefile یا FileGDB)، kml، kmz، mdb، geojson");

        var accessibleAreas = await AreasModule.AccessibleAreaIdsAsync(db, authz, ct);
        if (accessibleAreas.Count == 0) throw DomainException.Forbidden("به هیچ اموری دسترسی ندارید", "no_area_access");
        var activeAreas = await db.Areas.AsNoTracking().Where(a => a.IsActive && accessibleAreas.Contains(a.Id)).OrderBy(a => a.SortOrder).ToListAsync(ct);
        var areaInput = form["areaId"].ToString().Trim();
        CatalogArea area;
        if (!string.IsNullOrWhiteSpace(areaInput))
        {
            if (!Guid.TryParse(areaInput, out var requestedAreaId)) throw DomainException.BadRequest("شناسه امور نامعتبر است");
            area = activeAreas.FirstOrDefault(a => a.Id == requestedAreaId) ?? throw DomainException.Forbidden("به امور انتخاب‌شده دسترسی ندارید", "area_forbidden");
        }
        else
        {
            area = activeAreas.FirstOrDefault() ?? throw DomainException.Forbidden("امور فعالی برای تخصیص تجهیزات واردشده وجود ندارد", "no_area_access");
        }

        var titleInput = form["title"].ToString().Trim();
        var sourceLayerInput = form["sourceLayer"].ToString().Trim();
        var work = Path.Combine(Path.GetTempPath(), "webgis-import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            var uploadPath = Path.Combine(work, "upload" + ext);
            await using (var fs = File.Create(uploadPath)) await file.CopyToAsync(fs, ct);
            var sourcePath = uploadPath;
            if (ext == ".zip")
            {
                var extractDir = Path.Combine(work, "extracted");
                Directory.CreateDirectory(extractDir);
                ExtractZipSafe(uploadPath, extractDir);
                var gdbDir = Directory.EnumerateDirectories(extractDir, "*.gdb", SearchOption.AllDirectories).FirstOrDefault();
                if (gdbDir is not null)
                {
                    sourcePath = gdbDir;
                }
                else
                {
                    var shp = Directory.EnumerateFiles(extractDir, "*.shp", SearchOption.AllDirectories).FirstOrDefault();
                    if (shp is null) throw DomainException.BadRequest("فایل ZIP باید شامل یک Shapefile (.shp) یا یک File Geodatabase (.gdb) باشد");
                    sourcePath = shp;
                }
            }

            var layers = await ListSourceLayersAsync(sourcePath, ct);
            if (layers.Count == 0) throw DomainException.BadRequest("هیچ لایه برداری با هندسه در فایل ورودی یافت نشد");
            SourceLayer chosen;
            if (!string.IsNullOrWhiteSpace(sourceLayerInput))
            {
                chosen = layers.FirstOrDefault(l => l.Name.Equals(sourceLayerInput, StringComparison.OrdinalIgnoreCase))
                    ?? throw DomainException.BadRequest($"لایه «{sourceLayerInput}» در فایل یافت نشد. لایه‌های موجود: {string.Join("، ", layers.Select(l => l.Name))}");
            }
            else chosen = layers[0];

            var geoJsonPath = Path.Combine(work, "features.geojson");
            await RunOgr2OgrAsync(work, ["-f", "GeoJSON", "-t_srs", "EPSG:4326", "-nln", "features", geoJsonPath, sourcePath, chosen.Name], ct);
            if (!File.Exists(geoJsonPath)) throw DomainException.BadRequest("تبدیل فایل ورودی به داده مکانی ناموفق بود");
            var (features, geometryKind) = await ParseGeoJsonFeaturesAsync(geoJsonPath, ct);
            if (features.Count == 0) throw DomainException.BadRequest("فایل ورودی هیچ عارضه‌ای ندارد");
            if (features.Count > MaxFeatures) throw DomainException.BadRequest($"حداکثر {MaxFeatures.ToString("N0", CultureInfo.InvariantCulture)} عارضه در هر ورود مجاز است");

            var columns = BuildColumns(features);
            var now = DateTime.UtcNow;
            var suffix = Guid.NewGuid().ToString("N")[..12];
            var layerTitle = string.IsNullOrWhiteSpace(titleInput) ? Path.GetFileNameWithoutExtension(originalName) : titleInput;
            if (string.IsNullOrWhiteSpace(layerTitle)) layerTitle = "لایه واردشده";
            if (layerTitle.Length > 200) layerTitle = layerTitle[..200];
            var layerCode = "imp_" + suffix;
            var usedCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var usedKeys = new HashSet<string>(columns.Select(c => c.Key), StringComparer.OrdinalIgnoreCase);

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext('webgis:reference'))", ct);
            var reference = await db.ReferenceRevisions.FirstAsync(ct);
            var newRevision = reference.CurrentRevision + 1;
            var group = await db.LayerGroups.FirstOrDefaultAsync(g => g.Code == "imported-data", ct);
            if (group is null)
            {
                group = new CatalogLayerGroup { Code = "imported-data", Title = "داده‌های واردشده", SortOrder = 100 };
                db.LayerGroups.Add(group);
            }
            var type = new CatalogEntityType { Code = "imptype_" + suffix, Title = layerTitle, GeometryKind = geometryKind, State = "Published" };
            var schema = new CatalogSchemaVersion { TypeId = type.Id, Number = 1, State = "Published", PublishedAtUtc = now };
            type.CurrentSchemaId = schema.Id;
            var fields = columns.Select((c, index) => new CatalogField
            {
                SchemaId = schema.Id, StableKey = c.Key, Title = c.Title, DataType = c.DataType, Required = false, SortOrder = index + 1
            }).ToList();
            var layer = new CatalogLayer
            {
                TypeId = type.Id, GroupId = group.Id, Code = layerCode, Title = layerTitle, IsVisible = true,
                SortOrder = (await db.Layers.MaxAsync(l => (int?)l.SortOrder, ct) ?? 0) + 1,
                StyleJson = DefaultStyleJson(geometryKind), CreatedAtUtc = now
            };
            db.EntityTypes.Add(type);
            db.SchemaVersions.Add(schema);
            db.Fields.AddRange(fields);
            db.Layers.Add(layer);
            await db.SaveChangesAsync(ct);

            foreach (var feature in features)
            {
                var attrs = new JsonObject();
                foreach (var column in columns)
                {
                    if (!feature.Properties.TryGetPropertyValue(column.SourceName, out var raw) || raw is null) continue;
                    var converted = ConvertValue(raw, column.DataType);
                    if (converted is not null) attrs[column.Key] = converted;
                }
                var attrsJson = attrs.ToJsonString();
                var baseCode = "IMP-" + (usedCodes.Count + 1).ToString("0000", CultureInfo.InvariantCulture);
                if (feature.Properties.TryGetPropertyValue("business_code", out var codeNode) && codeNode is JsonValue codeValue)
                {
                    var sourceCode = codeValue.TryGetValue<string>(out var text) ? text : codeValue.ToJsonString();
                    sourceCode = sourceCode.Trim();
                    if (sourceCode.Length > 0) baseCode = sourceCode.Length > 120 ? sourceCode[..120] : sourceCode;
                }
                var code = UniqueCode(baseCode, usedCodes);
                var id = Guid.NewGuid();
                db.FeatureHeads.Add(new FeatureHead
                {
                    Id = id, TypeId = type.Id, SchemaId = schema.Id, AreaId = area.Id, BusinessCode = code, State = "Active",
                    Geom = feature.Geometry, AttrsJson = attrsJson, Revision = newRevision, UpdatedAtUtc = now
                });
                db.FeatureHistories.Add(new FeatureHistory
                {
                    FeatureId = id, TypeId = type.Id, SchemaId = schema.Id, AreaId = area.Id, BusinessCode = code, State = "Active",
                    Geom = feature.Geometry, AttrsJson = attrsJson, ValidFromRevision = newRevision, ValidToRevision = null,
                    Deleted = false, Operation = "Insert", ChangedAtUtc = now
                });
            }
            reference.CurrentRevision = newRevision;
            reference.UpdatedAtUtc = now;
            db.OutboxEvents.Add(new WebGisOutboxEvent
            {
                Type = "RevisionPosted", Revision = newRevision, OccurredAtUtc = now,
                PayloadJson = JsonSerializer.Serialize(new { revision = newRevision, affectedLayers = new[] { layer.Code }, occurredAtUtc = now, source = "import" }, ApiJson.Options)
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.Created($"/api/v1/layers/{layer.Id}", new
            {
                layerId = layer.Id, layer.Code, title = layer.Title, typeId = type.Id, geometryKind,
                featureCount = features.Count, revision = newRevision, areaId = area.Id, areaTitle = area.Title,
                sourceLayer = chosen.Name, sourceFeatureCount = chosen.FeatureCount,
                fields = fields.Select(f => new { key = f.StableKey, title = f.Title, type = f.DataType })
            });
        }
        finally
        {
            try { Directory.Delete(work, true); } catch { /* best-effort temp cleanup */ }
        }
    }

    private static async Task<(List<FeatureInput> Features, string GeometryKind)> ParseGeoJsonFeaturesAsync(string path, CancellationToken ct)
    {
        var text = await File.ReadAllTextAsync(path, ct);
        using var doc = JsonDocument.Parse(text);
        if (!doc.RootElement.TryGetProperty("features", out var featuresElement) || featuresElement.ValueKind != JsonValueKind.Array)
            throw DomainException.BadRequest("داده مکانی خروجی دارای آرایه features نیست");
        var features = new List<FeatureInput>();
        string? geometryKind = null;
        foreach (var feature in featuresElement.EnumerateArray())
        {
            if (!feature.TryGetProperty("geometry", out var geometryElement) || geometryElement.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                continue;
            Geometry parsed;
            try { parsed = GeoReader.Read<Geometry>(geometryElement.GetRawText()); }
            catch { throw DomainException.BadRequest("هندسه یکی از عارضه‌های فایل ورودی معتبر نیست"); }
            var normalized = NormalizeGeometry(parsed, out var kind);
            geometryKind ??= kind;
            if (!string.Equals(kind, geometryKind, StringComparison.Ordinal))
                throw DomainException.BadRequest("همه عارضه‌های یک فایل باید یک نوع هندسه داشته باشند (نقطه، خط یا چندضلعی)");
            var props = new JsonObject();
            if (feature.TryGetProperty("properties", out var propsElement) && propsElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in propsElement.EnumerateObject())
                {
                    if (string.IsNullOrWhiteSpace(property.Name) || ReservedProperties.Contains(property.Name) && !property.Name.Equals("business_code", StringComparison.OrdinalIgnoreCase)) continue;
                    JsonNode? value;
                    try { value = JsonNode.Parse(property.Value.GetRawText()); } catch { continue; }
                    if (value is JsonValue valueNode && valueNode.GetValueKind() == JsonValueKind.Null) continue;
                    props[property.Name] = value;
                }
            }
            features.Add(new FeatureInput(normalized, kind, props));
            if (features.Count > MaxFeatures) throw DomainException.BadRequest($"حداکثر {MaxFeatures.ToString("N0", CultureInfo.InvariantCulture)} عارضه در هر ورود مجاز است");
        }
        return (features, geometryKind ?? "Point");
    }

    private static Geometry NormalizeGeometry(Geometry geometry, out string kind)
    {
        Geometry current = geometry;
        if (current is MultiPoint or MultiLineString or MultiPolygon)
        {
            if (current.NumGeometries != 1)
                throw DomainException.Domain("هندسه‌های چندبخشی (MultiPoint/MultiLineString/MultiPolygon با بیش از یک بخش) پشتیبانی نمی‌شوند", "multipart_unsupported");
            current = current.GetGeometryN(0);
        }
        kind = current switch { Point => "Point", LineString => "LineString", Polygon => "Polygon", _ => "" };
        if (kind.Length == 0) throw DomainException.Domain("نوع هندسه پشتیبانی نمی‌شود؛ فقط Point، LineString و Polygon مجاز است", "unsupported_geometry");
        if (current.IsEmpty) throw DomainException.BadRequest("هندسه خالی در فایل ورودی وجود دارد");
        if (kind == "Polygon" && !current.IsValid) throw DomainException.BadRequest("چندضلعی نامعتبر در فایل ورودی وجود دارد");
        if (current.Coordinates.Any(c => !double.IsFinite(c.X) || !double.IsFinite(c.Y) || c.X is < -180 or > 180 || c.Y is < -90 or > 90))
            throw DomainException.BadRequest("مختصات هندسه پس از تبدیل به WGS84 معتبر نیست");
        current.SRID = 4326;
        return current;
    }

    private static List<ColumnInput> BuildColumns(List<FeatureInput> features)
    {
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var feature in features)
        {
            foreach (var property in feature.Properties)
            {
                if (property.Key.Equals("business_code", StringComparison.OrdinalIgnoreCase)) continue;
                if (seen.Add(property.Key)) names.Add(property.Key);
            }
        }
        var columns = new List<ColumnInput>();
        var usedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var index = 0;
        foreach (var name in names)
        {
            index++;
            var values = features.Select(f => f.Properties.TryGetPropertyValue(name, out var node) ? node : null).ToList();
            var dataType = InferDataType(values);
            string key;
            if (FieldKeyRegex().IsMatch(name) && !usedKeys.Contains(name)) { key = name; usedKeys.Add(key); }
            else
            {
                do { key = "col_" + (++index).ToString(CultureInfo.InvariantCulture); } while (!usedKeys.Add(key));
            }
            var title = name.Length > 200 ? name[..200] : name;
            columns.Add(new ColumnInput(name, key, title, dataType));
        }
        return columns;
    }

    private static string InferDataType(List<JsonNode?> values)
    {
        var nonNull = values.Where(v => v is not null).ToList();
        if (nonNull.Count == 0) return "string";
        if (nonNull.All(v => v is JsonValue value && value.GetValueKind() == JsonValueKind.True || v is JsonValue b && b.GetValueKind() == JsonValueKind.False)) return "boolean";
        var allNumbers = nonNull.All(v => v is JsonValue value && value.GetValueKind() == JsonValueKind.Number);
        if (allNumbers)
        {
            var allIntegers = nonNull.All(v =>
                decimal.TryParse(((JsonValue)v!).ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
                && number == decimal.Truncate(number) && number >= long.MinValue && number <= long.MaxValue);
            return allIntegers ? "integer" : "decimal";
        }
        return "string";
    }

    private static JsonNode? ConvertValue(JsonNode raw, string dataType)
    {
        if (raw is not JsonValue value) return JsonValue.Create(raw.ToJsonString());
        var kind = value.GetValueKind();
        if (kind == JsonValueKind.Null || kind == JsonValueKind.Undefined) return null;
        switch (dataType)
        {
            case "integer":
                if (value.TryGetValue<long>(out var longValue)) return JsonValue.Create(longValue);
                return decimal.TryParse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var integerValue) ? JsonValue.Create((long)decimal.Truncate(integerValue)) : null;
            case "decimal":
                if (value.TryGetValue<decimal>(out var decimalValue)) return JsonValue.Create(decimalValue);
                return decimal.TryParse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedDecimal) ? JsonValue.Create(parsedDecimal) : null;
            case "boolean":
                if (value.TryGetValue<bool>(out var boolValue)) return JsonValue.Create(boolValue);
                var boolText = (value.TryGetValue<string>(out var boolString) ? boolString : value.ToJsonString()).Trim();
                if (bool.TryParse(boolText, out var parsedBool)) return JsonValue.Create(parsedBool);
                if (boolText is "1" or "بله") return JsonValue.Create(true);
                if (boolText is "0" or "خیر") return JsonValue.Create(false);
                return null;
            default:
                if (value.TryGetValue<string>(out var stringValue)) return JsonValue.Create(stringValue);
                return JsonValue.Create(value.ToJsonString());
        }
    }

    private static string UniqueCode(string baseCode, HashSet<string> used)
    {
        var code = baseCode;
        var suffix = 1;
        while (!used.Add(code)) code = $"{baseCode}-{++suffix}";
        return code;
    }

    private static string DefaultStyleJson(string geometryKind)
    {
        object style = geometryKind switch
        {
            "LineString" => new { color = "#c0392b", strokeColor = "#c0392b", fillColor = "#c0392b", fillOpacity = 0.2, strokeWidth = 3, radius = 5, markerShape = "circle", lineDash = "solid", hatchPattern = "none", hatchColor = "#c0392b", hatchOpacity = 0.65, hatchSpacing = 8 },
            "Polygon" => new { color = "#0b6272", strokeColor = "#084b58", fillColor = "#56b3a7", fillOpacity = 0.3, strokeWidth = 2, radius = 6, markerShape = "circle", lineDash = "solid", hatchPattern = "none", hatchColor = "#084b58", hatchOpacity = 0.65, hatchSpacing = 8 },
            _ => new { color = "#0b6272", strokeColor = "#084b58", fillColor = "#0b6272", fillOpacity = 0.9, strokeWidth = 2, radius = 7, markerShape = "circle", lineDash = "solid", hatchPattern = "none", hatchColor = "#084b58", hatchOpacity = 0.65, hatchSpacing = 8 },
        };
        return JsonSerializer.Serialize(style, ApiJson.Options);
    }

    // ------------------------------------------------------------------ GDAL / zip helpers
    private static async Task<List<SourceLayer>> ListSourceLayersAsync(string sourcePath, CancellationToken ct)
    {
        var (exit, stdout, stderr) = await RunProcessAsync("ogrinfo", ["-json", "-ro", sourcePath], Path.GetDirectoryName(sourcePath)!, ct);
        if (exit != 0) throw DomainException.BadRequest("خواندن فایل ورودی ناموفق بود: " + ShortenError(stderr), "gdal_error");
        var result = new List<SourceLayer>();
        try
        {
            using var doc = JsonDocument.Parse(stdout);
            if (!doc.RootElement.TryGetProperty("layers", out var layers) || layers.ValueKind != JsonValueKind.Array) return result;
            foreach (var layer in layers.EnumerateArray())
            {
                var name = layer.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                if (name.Length == 0) continue;
                var hasGeometry = !layer.TryGetProperty("geometryFields", out var geometryFields) || geometryFields.ValueKind != JsonValueKind.Array || geometryFields.GetArrayLength() > 0;
                if (!hasGeometry) continue;
                var count = layer.TryGetProperty("featureCount", out var c) && c.TryGetInt64(out var countValue) ? countValue : 0;
                result.Add(new SourceLayer(name, count));
            }
        }
        catch (JsonException) { throw DomainException.BadRequest("خروجی اطلاعات لایه‌های فایل ورودی قابل خواندن نبود", "gdal_error"); }
        return result;
    }

    private static async Task RunOgr2OgrAsync(string workingDirectory, IEnumerable<string> args, CancellationToken ct)
    {
        var (exit, _, stderr) = await RunProcessAsync("ogr2ogr", args, workingDirectory, ct);
        if (exit != 0) throw DomainException.BadRequest("تبدیل فرمت فایل ناموفق بود: " + ShortenError(stderr), "gdal_error");
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunProcessAsync(string fileName, IEnumerable<string> args, string workingDirectory, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName, WorkingDirectory = workingDirectory, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true
        };
        foreach (var arg in args) psi.ArgumentList.Add(arg);
        using var process = new Process { StartInfo = psi };
        try { process.Start(); }
        catch (Exception ex) { throw DomainException.Domain("ابزار تبدیل داده‌های مکانی (GDAL) در سرور در دسترس نیست: " + ex.Message, "gdal_unavailable"); }
        var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = process.StandardError.ReadToEndAsync(ct);
        try { await process.WaitForExitAsync(ct); }
        catch (OperationCanceledException)
        {
            try { process.Kill(true); } catch { /* already exited */ }
            throw;
        }
        return (process.ExitCode, await stdoutTask, await stderrTask);
    }

    private static string ShortenError(string text)
    {
        var cleaned = string.Join(" ", text.Split('\n', '\r', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Trim()));
        return cleaned.Length > 500 ? cleaned[..500] : cleaned;
    }

    private static void ExtractZipSafe(string zipPath, string destination)
    {
        var root = Path.GetFullPath(destination).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        using var archive = ZipFile.OpenRead(zipPath);
        long total = 0;
        var entries = 0;
        foreach (var entry in archive.Entries)
        {
            if (++entries > 5000) throw DomainException.BadRequest("تعداد فایل‌های داخل ZIP بیش از حد مجاز است");
            total += entry.Length;
            if (total > MaxExtractedBytes) throw DomainException.BadRequest("حجم استخراج‌شده ZIP بیش از ۲۰۰ مگابایت است");
            var relative = entry.FullName.Replace('\\', '/');
            if (relative.StartsWith('/') || relative.Contains("..", StringComparison.Ordinal)) throw DomainException.BadRequest("ساختار مسیر داخل ZIP نامعتبر است");
            var target = Path.GetFullPath(Path.Combine(destination, relative));
            if (!target.StartsWith(root, StringComparison.Ordinal) && !string.Equals(target, root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.Ordinal))
                throw DomainException.BadRequest("ساختار مسیر داخل ZIP نامعتبر است");
            if (relative.EndsWith('/')) { Directory.CreateDirectory(target); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
        }
    }
}
