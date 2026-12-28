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
        app.MapGet("/api/v1/export/network", ExportNetwork).RequireAuthorization();
        app.MapPost("/api/v1/export/polygon/preview", PreviewPolygonExport).RequireAuthorization();
        app.MapPost("/api/v1/export/polygon", ExportPolygon).RequireAuthorization();
        app.MapPost("/api/v1/import/layers", ImportLayer).RequireAuthorization();
        return app;
    }

    // ------------------------------------------------------------------ export
    private sealed record PolygonExportRequest(JsonElement? Geometry, List<Guid>? LayerIds = null, string? Format = null);
    private sealed record ExportSelection(
        List<CatalogLayer> Layers,
        Dictionary<Guid, List<FeatureHead>> HeadsByLayer,
        Dictionary<Guid, CatalogArea> Areas,
        Dictionary<Guid, CatalogEntityType> Types)
    {
        public int Total => HeadsByLayer.Values.Sum(items => items.Count);
    }

    private static string NormalizeExportFormat(string? format)
    {
        var fmt = (format ?? "geojson").Trim().ToLowerInvariant();
        if (fmt == "mdb")
            throw DomainException.BadRequest("خروجی MDB پشتیبانی نمی‌شود؛ برای خروجی از File Geodatabase (GDB) یا Shapefile استفاده کنید", "export_format_unsupported");
        if (fmt is not ("shp" or "shapefile" or "kml" or "kmz" or "gdb" or "geojson" or "json"))
            throw DomainException.BadRequest("فرمت خروجی پشتیبانی نمی‌شود (shp، kml، kmz، gdb، geojson)", "export_format_unsupported");
        return fmt switch { "json" => "geojson", "shapefile" => "shp", _ => fmt };
    }

    private static List<Guid>? ParseLayerIds(string? layerIds)
    {
        if (string.IsNullOrWhiteSpace(layerIds)) return null;
        var result = new List<Guid>();
        foreach (var part in layerIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!Guid.TryParse(part, out var id)) throw DomainException.BadRequest("شناسه لایه در پارامتر layerIds معتبر نیست");
            result.Add(id);
        }
        return result.Count == 0 ? null : result;
    }

    /// <summary>
    /// Collects the published features that the caller may export: only areas allowed by UAMS, optionally
    /// narrowed to a set of layers and/or by a spatial predicate (the drawn polygon). No branch data is read.
    /// </summary>
    private static async Task<ExportSelection> SelectExportFeaturesAsync(
        WebGisDbContext db, WebGisAuthz authz, IReadOnlyCollection<Guid>? requestedLayerIds, Func<Geometry, bool>? geometryFilter, CancellationToken ct)
    {
        var accessibleAreas = await AreasModule.AccessibleAreaIdsAsync(db, authz, ct);
        if (accessibleAreas.Count == 0) throw DomainException.Forbidden("به هیچ اموری دسترسی ندارید", "no_area_access");
        var areas = await db.Areas.AsNoTracking().Where(a => accessibleAreas.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        var allLayers = await db.Layers.AsNoTracking().OrderBy(l => l.SortOrder).ThenBy(l => l.Code).ToListAsync(ct);
        var layers = allLayers;
        if (requestedLayerIds is { Count: > 0 })
        {
            var known = allLayers.Select(l => l.Id).ToHashSet();
            if (requestedLayerIds.Any(id => !known.Contains(id))) throw DomainException.BadRequest("یک یا چند لایه انتخاب‌شده یافت نشد", "layer_not_found");
            var wanted = requestedLayerIds.ToHashSet();
            layers = allLayers.Where(l => wanted.Contains(l.Id)).ToList();
        }
        var typeIds = layers.Select(l => l.TypeId).Distinct().ToList();
        var types = typeIds.Count == 0
            ? new Dictionary<Guid, CatalogEntityType>()
            : await db.EntityTypes.AsNoTracking().Where(t => typeIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, ct);
        var heads = typeIds.Count == 0
            ? new List<FeatureHead>()
            : await db.FeatureHeads.AsNoTracking()
                .Where(h => h.AreaId != null && accessibleAreas.Contains(h.AreaId.Value) && typeIds.Contains(h.TypeId))
                .OrderBy(h => h.BusinessCode).ThenBy(h => h.Id).ToListAsync(ct);
        var byLayer = new Dictionary<Guid, List<FeatureHead>>();
        foreach (var layer in layers)
        {
            var layerHeads = new List<FeatureHead>();
            foreach (var head in heads)
            {
                if (head.TypeId != layer.TypeId) continue;
                if (head.Geom is null || head.Geom.IsEmpty) continue;
                if (geometryFilter is not null && !geometryFilter(head.Geom)) continue;
                layerHeads.Add(head);
            }
            if (layerHeads.Count > 0) byLayer[layer.Id] = layerHeads;
        }
        return new ExportSelection(layers, byLayer, areas, types);
    }

    private static JsonObject? BuildFeature(FeatureHead head, CatalogLayer layer, CatalogEntityType? type, CatalogArea? area, bool includeLayerInfo)
    {
        if (head.Geom is null || head.Geom.IsEmpty) return null;
        JsonObject attrs;
        try { attrs = JsonNode.Parse(head.AttrsJson ?? "{}") as JsonObject ?? new JsonObject(); }
        catch { attrs = new JsonObject(); }
        var props = new JsonObject { ["business_code"] = head.BusinessCode };
        if (includeLayerInfo)
        {
            props["layer_code"] = layer.Code;
            props["layer_title"] = layer.Title;
            if (type is not null)
            {
                props["type_code"] = type.Code;
                props["type_title"] = type.Title;
            }
        }
        if (area is not null)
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
        if (geomNode is null) return null;
        return new JsonObject
        {
            ["type"] = "Feature",
            ["geometry"] = geomNode,
            ["properties"] = props,
        };
    }

    private static string BuildGeoJson(ExportSelection selection, IReadOnlyList<CatalogLayer> layers, bool includeLayerInfo)
    {
        var features = new JsonArray();
        foreach (var layer in layers)
        {
            if (!selection.HeadsByLayer.TryGetValue(layer.Id, out var layerHeads)) continue;
            selection.Types.TryGetValue(layer.TypeId, out var type);
            foreach (var head in layerHeads)
            {
                var area = head.AreaId is Guid areaId && selection.Areas.TryGetValue(areaId, out var matched) ? matched : null;
                var feature = BuildFeature(head, layer, type, area, includeLayerInfo);
                if (feature is not null) features.Add(feature);
            }
        }
        return new JsonObject { ["type"] = "FeatureCollection", ["features"] = features }.ToJsonString();
    }

    private static string SafeDatasetName(string value, string fallback)
    {
        var chars = value.Select(c => char.IsLetterOrDigit(c) || c is '_' or '-' ? c : '_').ToArray();
        var name = new string(chars).Trim('_');
        if (name.Length == 0) name = fallback;
        return name.Length > 60 ? name[..60] : name;
    }

    /// <summary>
    /// Writes the selected layers in the requested format. A single-layer export keeps the legacy one-file
    /// layout; a multi-layer export writes one dataset layer per catalog layer (GDB), one shapefile per
    /// layer inside the ZIP (shp) or a single mixed-geometry collection (geojson/kml/kmz).
    /// </summary>
    private static async Task<IResult> WriteExportAsync(
        string baseName, string format, ExportSelection selection, IReadOnlyList<CatalogLayer> layers, bool includeLayerInfo, CancellationToken ct)
    {
        var work = Path.Combine(Path.GetTempPath(), "webgis-export-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            switch (format)
            {
                case "geojson":
                {
                    var geojson = BuildGeoJson(selection, layers, includeLayerInfo);
                    return Results.File(Encoding.UTF8.GetBytes(geojson), "application/geo+json; charset=utf-8", $"{baseName}.geojson");
                }
                case "kml":
                case "kmz":
                {
                    var geojson = BuildGeoJson(selection, layers, includeLayerInfo);
                    var source = Path.Combine(work, "features.geojson");
                    await File.WriteAllTextAsync(source, geojson, new UTF8Encoding(false), ct);
                    var mixed = layers.Select(l => selection.Types.TryGetValue(l.TypeId, out var t) ? t.GeometryKind : "Point").Distinct().Count() > 1;
                    var output = Path.Combine(work, format == "kml" ? "output.kml" : "output.kmz");
                    var args = new List<string> { "-f", format == "kml" ? "KML" : "LIBKML", output, source };
                    if (mixed) { args.Add("-nlt"); args.Add("GEOMETRY"); }
                    await RunOgr2OgrAsync(work, args, ct);
                    var contentType = format == "kml" ? "application/vnd.google-earth.kml+xml" : "application/vnd.google-earth.kmz";
                    return Results.File(await File.ReadAllBytesAsync(output, ct), contentType, $"{baseName}.{format}");
                }
                case "shp":
                {
                    var multiple = layers.Count > 1;
                    var root = Path.Combine(work, "shapefiles");
                    Directory.CreateDirectory(root);
                    var index = 0;
                    foreach (var layer in layers)
                    {
                        index++;
                        var source = Path.Combine(work, $"layer-{index}.geojson");
                        await File.WriteAllTextAsync(source, BuildGeoJson(selection, [layer], includeLayerInfo), new UTF8Encoding(false), ct);
                        var dir = multiple ? Path.Combine(root, $"{index:00}_{SafeDatasetName(layer.Code, "layer")}") : root;
                        Directory.CreateDirectory(dir);
                        await RunOgr2OgrAsync(work, ["-f", "ESRI Shapefile", dir, source, "-nln", layer.Code, "-lco", "ENCODING=UTF-8"], ct);
                    }
                    var zip = Path.Combine(work, "shapefile.zip");
                    ZipFile.CreateFromDirectory(root, zip, CompressionLevel.Fastest, includeBaseDirectory: false);
                    return Results.File(await File.ReadAllBytesAsync(zip, ct), "application/zip", $"{baseName}_shp.zip");
                }
                case "gdb":
                {
                    var gdbName = SafeDatasetName(baseName, "network");
                    var gdb = Path.Combine(work, gdbName + ".gdb");
                    var index = 0;
                    foreach (var layer in layers)
                    {
                        index++;
                        var source = Path.Combine(work, $"layer-{index}.geojson");
                        await File.WriteAllTextAsync(source, BuildGeoJson(selection, [layer], includeLayerInfo), new UTF8Encoding(false), ct);
                        var args = index == 1
                            ? new List<string> { "-f", "OpenFileGDB", gdb, source, "-nln", layer.Code }
                            : new List<string> { "-f", "OpenFileGDB", "-update", gdb, source, "-nln", layer.Code };
                        await RunOgr2OgrAsync(work, args, ct);
                    }
                    var zip = Path.Combine(work, "gdb.zip");
                    ZipFile.CreateFromDirectory(gdb, zip, CompressionLevel.Fastest, includeBaseDirectory: true);
                    return Results.File(await File.ReadAllBytesAsync(zip, ct), "application/zip", $"{baseName}_gdb.zip");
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

    private static Polygon ParseExportPolygon(JsonElement? element)
    {
        if (element is null || element.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            throw DomainException.BadRequest("هندسه پلیگون برای خروجی ارسال نشده است", "polygon_required");
        Geometry geometry;
        try { geometry = GeoReader.Read<Geometry>(element.Value.GetRawText()); }
        catch { throw DomainException.BadRequest("هندسه پلیگون ارسالی معتبر نیست", "polygon_invalid"); }
        var polygon = geometry switch
        {
            Polygon single => single,
            MultiPolygon multi when multi.NumGeometries == 1 => (Polygon)multi.GetGeometryN(0),
            _ => null
        };
        if (polygon is null) throw DomainException.BadRequest("فقط هندسه Polygon برای محدوده خروجی مجاز است", "polygon_invalid");
        if (polygon.IsEmpty || polygon.Area <= 0) throw DomainException.BadRequest("پلیگون ارسالی خالی است", "polygon_empty");
        if (!polygon.IsValid) throw DomainException.BadRequest("پلیگون ارسالی معتبر نیست", "polygon_invalid");
        if (polygon.NumPoints > 20_000) throw DomainException.BadRequest("تعداد نقاط پلیگون بیش از حد مجاز است", "polygon_too_large");
        foreach (var coordinate in polygon.Coordinates)
            if (!double.IsFinite(coordinate.X) || !double.IsFinite(coordinate.Y) || coordinate.X is < -180 or > 180 || coordinate.Y is < -90 or > 90)
                throw DomainException.BadRequest("مختصات پلیگون باید در محدوده WGS84 باشد (طول جغرافیایی ۱۸۰±، عرض جغرافیایی ۹۰±)", "polygon_invalid");
        polygon.SRID = 4326;
        return polygon;
    }

    private static async Task<IResult> ExportLayer(Guid layerId, string? format, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAnyAsync(ct, "WebGIS.Map.View", "WebGIS.Equipment.View");
        var fmt = NormalizeExportFormat(format);
        var layer = await db.Layers.AsNoTracking().FirstOrDefaultAsync(l => l.Id == layerId, ct) ?? throw DomainException.NotFound("لایه یافت نشد");
        var selection = await SelectExportFeaturesAsync(db, authz, [layerId], null, ct);
        if (selection.Total == 0) throw DomainException.Domain("برای این لایه در امور قابل دسترسی شما عارضه‌ای برای خروجی وجود ندارد", "empty_layer");
        return await WriteExportAsync(layer.Code, fmt, selection, [layer], includeLayerInfo: false, ct);
    }

    private static async Task<IResult> ExportNetwork(string? format, string? layerIds, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAnyAsync(ct, "WebGIS.Map.View", "WebGIS.Equipment.View");
        var fmt = NormalizeExportFormat(format);
        var selection = await SelectExportFeaturesAsync(db, authz, ParseLayerIds(layerIds), null, ct);
        if (selection.Total == 0) throw DomainException.Domain("هیچ تجهیزی برای خروجی در امور قابل دسترسی شما وجود ندارد", "empty_network");
        var layers = selection.Layers.Where(l => selection.HeadsByLayer.ContainsKey(l.Id)).ToList();
        return await WriteExportAsync("network", fmt, selection, layers, includeLayerInfo: true, ct);
    }

    private static async Task<IResult> ExportPolygon(PolygonExportRequest request, string? format, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAnyAsync(ct, "WebGIS.Map.View", "WebGIS.Equipment.View");
        var fmt = NormalizeExportFormat(format ?? request.Format);
        var polygon = ParseExportPolygon(request.Geometry);
        var selection = await SelectExportFeaturesAsync(db, authz, request.LayerIds, polygon.Intersects, ct);
        if (selection.Total == 0) throw DomainException.Domain("در محدوده ترسیم‌شده هیچ تجهیزی در امور قابل دسترسی شما یافت نشد", "empty_selection");
        var layers = selection.Layers.Where(l => selection.HeadsByLayer.ContainsKey(l.Id)).ToList();
        return await WriteExportAsync("network_selection", fmt, selection, layers, includeLayerInfo: true, ct);
    }

    private static async Task<IResult> PreviewPolygonExport(PolygonExportRequest request, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAnyAsync(ct, "WebGIS.Map.View", "WebGIS.Equipment.View");
        var polygon = ParseExportPolygon(request.Geometry);
        var selection = await SelectExportFeaturesAsync(db, authz, request.LayerIds, polygon.Intersects, ct);
        var layers = selection.Layers
            .Where(l => selection.HeadsByLayer.ContainsKey(l.Id))
            .Select(l =>
            {
                selection.Types.TryGetValue(l.TypeId, out var type);
                return new
                {
                    layerId = l.Id,
                    layerCode = l.Code,
                    layerTitle = l.Title,
                    geometryKind = type?.GeometryKind ?? "Point",
                    count = selection.HeadsByLayer[l.Id].Count,
                };
            })
            .ToList();
        return Results.Ok(new { total = layers.Sum(item => item.count), layers });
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
