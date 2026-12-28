using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using WebGis.Host.Common;
using WebGis.Host.Data;

namespace WebGis.Host.Modules.Basemap;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class BasemapWriteRequest
{
    public string? Title { get; set; }
    public int SortOrder { get; set; }
    public string? Protocol { get; set; }
    public string? ConnectionKey { get; set; }
    public string? Attribution { get; set; }
    public string? PolicyKey { get; set; }
    public bool AllowCache { get; set; } = true;
    public bool AllowPrint { get; set; } = true;
    public double[]? Extent { get; set; }
    public JsonElement? Options { get; set; }
}

public sealed class BasemapSettingsBuilder(BasemapRegistry registry, BasemapUpstreamClient upstream)
{
    public async Task<BasemapRevision> BuildRevisionAsync(Guid sourceId, long revisionNumber, BasemapWriteRequest request, Guid actorId, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        void Add(string key, string message) => errors[key] = [message];

        var title = (request.Title ?? "").Trim();
        if (title.Length == 0) Add("title", "عنوان فارسی نقشه پایه اجباری است");
        else if (title.Length > 200) Add("title", "عنوان حداکثر ۲۰۰ نویسه است");

        if (request.SortOrder is < 0 or > 1_000_000) Add("sortOrder", "ترتیب نمایش باید عدد صحیح بین ۰ تا ۱۰۰۰۰۰۰ باشد");

        var attribution = (request.Attribution ?? "").Trim();
        if (attribution.Length == 0) Add("attribution", "متن انتساب منبع اجباری است");
        else if (attribution.Length > 500) Add("attribution", "متن انتساب حداکثر ۵۰۰ نویسه است");

        var connection = registry.FindConnection((request.ConnectionKey ?? "").Trim());
        if (connection is null) Add("connectionKey", "اتصال انتخاب‌شده در فهرست aliasهای مجاز سرور وجود ندارد");
        var protocol = (request.Protocol ?? "").Trim().ToLowerInvariant();
        if (connection is not null && !string.Equals(protocol, connection.Protocol, StringComparison.Ordinal))
            Add("protocol", "پروتکل انتخاب‌شده با نوع اتصال سرور سازگار نیست");

        var policyKey = (request.PolicyKey ?? "").Trim();
        if (registry.FindPolicy(policyKey) is null) Add("policyKey", "سیاست دسترسی انتخاب‌شده در پیکربندی سرور موجود نیست");

        var extent = request.Extent;
        if (extent is not null)
        {
            var extentError = BasemapDomain.ValidateExtent(extent, out var extentMessage);
            if (extentError is not null) Add("extent", extentMessage);
        }
        else
        {
            Add("extent", "گستره منبع اجباری است");
        }

        if (connection is null || errors.Count > 0)
            throw DomainException.Domain("پیکربندی نقشه پایه معتبر نیست", "basemap_config_invalid", errors);

        BasemapGridDocument grid;
        object options;
        if (protocol == "xyz")
            (grid, options) = BuildXyz(connection, request.Options, extent!, errors);
        else if (protocol == "wmts")
            (grid, options) = await BuildWmtsAsync(connection, request.Options, extent!, errors, ct);
        else
        {
            Add("protocol", "در این نسخه فقط xyz و wmts پشتیبانی می‌شوند");
            throw DomainException.Domain("پیکربندی نقشه پایه معتبر نیست", "basemap_config_invalid", errors);
        }

        if (errors.Count > 0)
            throw DomainException.Domain("پیکربندی نقشه پایه معتبر نیست", "basemap_config_invalid", errors);

        var gridDocument = grid;
        gridDocument.Crs = registry.ViewCrs;
        var gridError = BasemapDomain.ValidateGrid(gridDocument, extent!, registry.ViewCrs);
        if (gridError is not null) throw DomainException.Domain(gridError, "basemap_grid_invalid", new Dictionary<string, string[]> { ["grid"] = [gridError] });

        var entity = new BasemapRevision
        {
            SourceId = sourceId,
            Revision = revisionNumber,
            Title = title,
            SortOrder = request.SortOrder,
            Protocol = protocol,
            ConnectionKey = connection.Key,
            ConnectionVersion = connection.Version,
            ServiceKind = connection.ServiceKind,
            Crs = registry.ViewCrs,
            Extent = extent!.Select(v => v + 0.0).ToArray(),
            GridJson = JsonSerializer.Serialize(gridDocument, BasemapDomain.StorageJson),
            OptionsJson = JsonSerializer.Serialize(options, options.GetType(), BasemapDomain.StorageJson),
            Attribution = attribution,
            PolicyKey = policyKey,
            AllowCache = request.AllowCache,
            AllowPrint = request.AllowPrint,
            Fingerprint = "",
            CreatedAtUtc = DateTime.UtcNow,
            CreatedBy = actorId
        };
        entity.Fingerprint = ComputeFingerprint(entity, connection);
        return entity;
    }

    private (BasemapGridDocument Grid, object Options) BuildXyz(BasemapConnection connection, JsonElement? rawOptions, double[] extent, Dictionary<string, string[]> errors)
    {
        var expected = new[] { "patternKey", "gridKey", "minZoom", "maxZoom", "tileSize" };
        var options = ReadObject(rawOptions, expected, "options", errors);
        if (options is null) return (new BasemapGridDocument(), new XyzRevisionOptions());

        var patternKey = GetString(options.Value, "patternKey", "options.patternKey", errors);
        var gridKey = GetString(options.Value, "gridKey", "options.gridKey", errors);
        if (!connection.Config.Xyz.Patterns.TryGetValue(patternKey ?? "", out var pattern))
        {
            errors["options.patternKey"] = ["الگوی نام‌گذاری XYZ در پیکربندی سرور یافت نشد"];
            pattern = null;
        }
        if (!connection.Config.Xyz.Grids.TryGetValue(gridKey ?? "", out var gridConfig))
        {
            errors["options.gridKey"] = ["grid انتخاب‌شده در پیکربندی سرور یافت نشد"];
            gridConfig = null;
        }
        if (!TryGetInt(options.Value, "minZoom", "options.minZoom", errors, out var minZoom) ||
            !TryGetInt(options.Value, "maxZoom", "options.maxZoom", errors, out var maxZoom))
            return (new BasemapGridDocument(), new XyzRevisionOptions());
        if (gridConfig is not null)
        {
            if (minZoom < gridConfig.MinZoom || maxZoom > gridConfig.MaxZoom || minZoom > maxZoom)
                errors["options.minZoom"] = ["بازه zoom باید داخل بازه مجاز grid و با minZoom≤maxZoom باشد"];
        }
        var tileSize = GetIntArray(options.Value, "tileSize", "options.tileSize", errors);
        if (tileSize is not { Length: 2 } || gridConfig is null || !gridConfig.TileSizes.Any(s => s.SequenceEqual(tileSize)))
            errors["options.tileSize"] = ["اندازه کاشی انتخاب‌شده برای این grid مجاز نیست"];

        if (pattern is null || gridConfig is null || tileSize is not { Length: 2 } || errors.Count > 0)
            return (new BasemapGridDocument(), new XyzRevisionOptions());

        var levels = new List<BasemapGridLevel>();
        var worldW = gridConfig.WorldExtent[2] - gridConfig.WorldExtent[0];
        var worldH = gridConfig.WorldExtent[3] - gridConfig.WorldExtent[1];
        for (var z = minZoom; z <= maxZoom; z++)
        {
            var resolution = gridConfig.BaseResolution * (256.0 / tileSize[0]) / Math.Pow(2, z);
            if (!double.IsFinite(resolution) || resolution <= 0)
            {
                errors["options.maxZoom"] = ["resolution محاسبه‌شده برای بازه zoom نامعتبر است"];
                break;
            }
            var cols = (int)Math.Ceiling(worldW / (resolution * tileSize[0]) - 1e-9);
            var rows = (int)Math.Ceiling(worldH / (resolution * tileSize[1]) - 1e-9);
            if (cols <= 0 || rows <= 0 || cols > int.MaxValue || rows > int.MaxValue)
            {
                errors["options.minZoom"] = ["ابعاد matrix محاسبه‌شده برای این بازه zoom معتبر نیست"];
                break;
            }
            levels.Add(new BasemapGridLevel
            {
                Level = levels.Count,
                NativeZoom = z,
                Resolution = resolution,
                Origin = gridConfig.Origin.ToArray(),
                TileSize = tileSize,
                MatrixSize = [cols, rows],
                Limits = [0, 0, cols - 1, rows - 1]
            });
        }
        var document = new BasemapGridDocument { SchemaVersion = 1, Crs = registry.ViewCrs, Levels = levels };
        var revisionOptions = new XyzRevisionOptions
        {
            PatternKey = patternKey!, GridKey = gridKey!, MinZoom = minZoom, MaxZoom = maxZoom, TileSize = tileSize, Format = pattern.Format
        };
        return (document, revisionOptions);
    }

    private async Task<(BasemapGridDocument Grid, object Options)> BuildWmtsAsync(
        BasemapConnection connection, JsonElement? rawOptions, double[] extent, Dictionary<string, string[]> errors, CancellationToken ct)
    {
        var expected = new[] { "layer", "style", "format", "matrixSet" };
        var options = ReadObject(rawOptions, expected, "options", errors);
        if (options is null) return (new BasemapGridDocument(), new WmtsRevisionOptions());
        var layer = GetString(options.Value, "layer", "options.layer", errors);
        var style = GetString(options.Value, "style", "options.style", errors);
        var format = BasemapRegistry.NormalizeFormat(GetString(options.Value, "format", "options.format", errors));
        var matrixSet = GetString(options.Value, "matrixSet", "options.matrixSet", errors);
        if (!BasemapDomain.AllowedImageFormats.Contains(format))
            errors["options.format"] = ["فرمت کاشی فقط image/png یا image/jpeg مجاز است"];
        if (errors.Count > 0) return (new BasemapGridDocument(), new WmtsRevisionOptions());

        WmtsCapabilitiesDocument capabilities;
        try
        {
            capabilities = await upstream.GetWmtsCapabilitiesAsync(connection, ct);
        }
        catch (BasemapUpstreamException ex)
        {
            throw new DomainException(ex.StatusCode, ex.Code, ex.SafeMessage);
        }
        var available = capabilities.Layers.FirstOrDefault(l => l.Identifier == layer);
        if (available is null)
        {
            errors["options.layer"] = ["لایه انتخاب‌شده در capabilities معتبر فعلی وجود ندارد"];
            throw DomainException.Domain("گزینه‌های WMTS معتبر نیستند", "basemap_config_invalid", errors);
        }
        if (!available.Styles.Any(s => s.Identifier == style))
            errors["options.style"] = ["style انتخاب‌شده برای این لایه معتبر نیست"];
        if (!available.Formats.Contains(format, StringComparer.OrdinalIgnoreCase))
            errors["options.format"] = ["format انتخاب‌شده برای این لایه معتبر نیست"];
        var gridSource = available.MatrixSets.FirstOrDefault(m => m.Identifier == matrixSet);
        if (gridSource is null)
            errors["options.matrixSet"] = ["matrixSet انتخاب‌شده برای این لایه با CRS نمای مصوب سازگار نیست"];
        if (errors.Count > 0)
            throw DomainException.Domain("گزینه‌های WMTS معتبر نیستند", "basemap_config_invalid", errors);

        var grid = new BasemapGridDocument
        {
            SchemaVersion = 1,
            Crs = registry.ViewCrs,
            Levels = gridSource!.Levels.Select(l => new BasemapGridLevel
            {
                Level = l.Level, Resolution = l.Resolution, Origin = l.Origin.ToArray(), TileSize = l.TileSize.ToArray(),
                MatrixSize = l.MatrixSize.ToArray(), Limits = l.Limits.ToArray(), MatrixId = l.MatrixId
            }).ToList()
        };
        var revisionOptions = new WmtsRevisionOptions { Layer = layer!, Style = style!, Format = format, MatrixSet = matrixSet! };
        return (grid, revisionOptions);
    }

    private static JsonElement? ReadObject(JsonElement? raw, string[] expectedKeys, string errorPrefix, Dictionary<string, string[]> errors)
    {
        if (raw is null || raw.Value.ValueKind != JsonValueKind.Object)
        {
            errors[errorPrefix] = ["options باید یک شیء JSON با کلیدهای مجاز باشد"];
            return null;
        }
        var names = new List<(string Name, JsonElement Value)>();
        foreach (var property in raw.Value.EnumerateObject())
        {
            var match = expectedKeys.FirstOrDefault(k => string.Equals(k, property.Name, StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                errors[$"{errorPrefix}.{property.Name}"] = ["این فیلد در پیکربندی مجاز نیست؛ URL، رمز، هدر و تنظیمات دلخواه پذیرفته نمی‌شوند"];
                continue;
            }
            if (names.Any(n => string.Equals(n.Name, match, StringComparison.OrdinalIgnoreCase)))
            {
                errors[$"{errorPrefix}.{match}"] = ["این فیلد تکراری است"];
                continue;
            }
            names.Add((match, property.Value));
        }
        var clone = JsonDocument.Parse(JsonSerializer.Serialize(names.ToDictionary(n => n.Name, n => n.Value))).RootElement.Clone();
        return clone;
    }

    private static string? GetString(JsonElement obj, string name, string errorKey, Dictionary<string, string[]> errors)
    {
        if (obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
        {
            var text = (value.GetString() ?? "").Trim();
            if (text.Length > 0) return text;
        }
        errors[errorKey] = [$"{name} اجباری است"];
        return null;
    }

    private static bool TryGetInt(JsonElement obj, string name, string errorKey, Dictionary<string, string[]> errors, out int value)
    {
        value = 0;
        if (obj.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out value)) return true;
        errors[errorKey] = [$"{name} باید عدد صحیح باشد"];
        return false;
    }

    private static int[]? GetIntArray(JsonElement obj, string name, string errorKey, Dictionary<string, string[]> errors)
    {
        if (obj.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.Array)
        {
            var list = new List<int>();
            foreach (var item in element.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out var parsed))
                {
                    errors[errorKey] = [$"{name} باید آرایه‌ای از اعداد صحیح باشد"];
                    return null;
                }
                list.Add(parsed);
            }
            return list.ToArray();
        }
        errors[errorKey] = [$"{name} باید آرایه‌ای از اعداد صحیح باشد"];
        return null;
    }

    public static string ComputeFingerprint(BasemapRevision revision, BasemapConnection connection)
    {
        var grid = JsonSerializer.Deserialize<BasemapGridDocument>(revision.GridJson, BasemapDomain.StorageJson);
        object? options = revision.Protocol switch
        {
            "xyz" => JsonSerializer.Deserialize<XyzRevisionOptions>(revision.OptionsJson, BasemapDomain.StorageJson),
            "wmts" => JsonSerializer.Deserialize<WmtsRevisionOptions>(revision.OptionsJson, BasemapDomain.StorageJson),
            _ => revision.OptionsJson
        };
        var payload = new
        {
            title = revision.Title,
            sortOrder = revision.SortOrder,
            protocol = revision.Protocol,
            connectionKey = revision.ConnectionKey,
            connectionVersion = connection.Version,
            connectionFingerprint = connection.Fingerprint,
            serviceKind = connection.ServiceKind,
            crs = revision.Crs,
            extent = revision.Extent,
            grid,
            options,
            attribution = revision.Attribution,
            policyKey = revision.PolicyKey,
            allowCache = revision.AllowCache,
            allowPrint = revision.AllowPrint
        };
        return BasemapDomain.Sha256(BasemapDomain.CanonicalJson(payload));
    }

    public static string FormatFingerprint(double value) => value.ToString("R", CultureInfo.InvariantCulture);
}
