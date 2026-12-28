using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using WebGis.Host.Common;

namespace WebGis.Host.Modules.Basemap;

public sealed class BasemapGridDocument
{
    public int SchemaVersion { get; set; } = 1;
    public string Crs { get; set; } = "EPSG:3857";
    public List<BasemapGridLevel> Levels { get; set; } = [];
}

public sealed class BasemapGridLevel
{
    public int Level { get; set; }
    public double Resolution { get; set; }
    public double[] Origin { get; set; } = [];
    public int[] TileSize { get; set; } = [];
    public int[] MatrixSize { get; set; } = [];
    public long[] Limits { get; set; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? NativeZoom { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MatrixId { get; set; }
}

public sealed class WmtsRevisionOptions
{
    public int SchemaVersion { get; set; } = 1;
    public string Layer { get; set; } = "";
    public string Style { get; set; } = "";
    public string Format { get; set; } = "image/png";
    public string MatrixSet { get; set; } = "";
}

public sealed class XyzRevisionOptions
{
    public int SchemaVersion { get; set; } = 1;
    public string PatternKey { get; set; } = "";
    public string GridKey { get; set; } = "";
    public int MinZoom { get; set; }
    public int MaxZoom { get; set; }
    public int[] TileSize { get; set; } = [];
    public string Format { get; set; } = "image/png";
}

public sealed record VisitedTileBounds(double MinX, double MinY, double MaxX, double MaxY);

public static class BasemapDomain
{
    public static readonly string[] AllowedImageFormats = ["image/png", "image/jpeg"];

    public static readonly JsonSerializerOptions StorageJson = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string NormalizeCrs(string? value)
    {
        var text = (value ?? "").Trim();
        if (text.Length == 0) return "";
        if (text.StartsWith("EPSG:", StringComparison.OrdinalIgnoreCase)) return "EPSG:" + text[5..].Trim();
        if (text.StartsWith("urn:ogc:def:crs:EPSG::", StringComparison.OrdinalIgnoreCase)) return "EPSG:" + text[22..].Trim();
        if (text.StartsWith("urn:ogc:def:crs:EPSG:", StringComparison.OrdinalIgnoreCase))
        {
            var code = text[(text.LastIndexOf(':') + 1)..];
            return "EPSG:" + code;
        }
        if (Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.AbsoluteUri.Contains("/def/crs/EPSG/", StringComparison.OrdinalIgnoreCase))
        {
            var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length > 0) return "EPSG:" + segments[^1];
        }
        return text.ToUpperInvariant();
    }

    public static string CanonicalJson(object value)
    {
        var element = JsonSerializer.SerializeToElement(value, StorageJson);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            WriteCanonical(writer, element);
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteCanonical(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteCanonical(writer, property.Value);
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray()) WriteCanonical(writer, item);
                writer.WriteEndArray();
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }

    public static string Sha256(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    public static string? ValidateExtent(double[]? extent, out string message)
    {
        message = "";
        if (extent is null || extent.Length != 4) { message = "گستره منبع باید دقیقاً چهار مقدار [minX,minY,maxX,maxY] داشته باشد"; return null; }
        if (extent.Any(v => !double.IsFinite(v))) { message = "مقادیر گستره منبع باید متناهی باشند"; return null; }
        if (extent[0] >= extent[2] || extent[1] >= extent[3]) { message = "گستره منبع باید minX<maxX و minY<maxY داشته باشد"; return null; }
        return null;
    }

    public static string? ValidateGrid(BasemapGridDocument? grid, double[] extent, string viewCrs)
    {
        if (grid is null) return "grid سرویس تعریف نشده است";
        if (grid.SchemaVersion != 1) return "نسخه schema سرویس پشتیبانی نمی‌شود";
        if (NormalizeCrs(grid.Crs) != NormalizeCrs(viewCrs)) return "CRS سرویس با CRS نمای مصوب سازگار نیست";
        if (grid.Levels is null || grid.Levels.Count == 0) return "سرویس حداقل یک سطح کاشی معتبر نیاز دارد";
        if (grid.Levels.Count > 80) return "تعداد سطوح کاشی سرویس بیش از حد مجاز است";
        double? previousResolution = null;
        for (var i = 0; i < grid.Levels.Count; i++)
        {
            var level = grid.Levels[i];
            if (level.Level != i) return $"اندیس سطح {i} باید محلی و صفرمبنا باشد";
            if (!double.IsFinite(level.Resolution) || level.Resolution <= 0) return $"resolution سطح {i} نامعتبر است";
            if (previousResolution is not null && level.Resolution >= previousResolution) return "resolution سطوح باید از درشت به ریز نزولی باشد";
            previousResolution = level.Resolution;
            if (level.Origin is not { Length: 2 } || level.Origin.Any(v => !double.IsFinite(v))) return $"مبدأ سطح {i} نامعتبر است";
            if (level.TileSize is not { Length: 2 } || level.TileSize.Any(v => v <= 0 || v > 4096)) return $"اندازه کاشی سطح {i} نامعتبر است";
            if (level.MatrixSize is not { Length: 2 } || level.MatrixSize.Any(v => v <= 0)) return $"ابعاد matrix سطح {i} نامعتبر است";
            if (level.Limits is not { Length: 4 }) return $"محدوده‌های سطح {i} نامعتبر است";
            var (minCol, minRow, maxCol, maxRow) = (level.Limits[0], level.Limits[1], level.Limits[2], level.Limits[3]);
            if (minCol < 0 || minRow < 0 || minCol > maxCol || minRow > maxRow || maxCol >= level.MatrixSize[0] || maxRow >= level.MatrixSize[1])
                return $"limits سطح {i} با matrixSize سازگار نیست";
            var allowed = LimitsWorldBounds(level);
            if (!(allowed.MinX < extent[2] && allowed.MaxX > extent[0] && allowed.MinY < extent[3] && allowed.MaxY > extent[1]))
                return $"سطح {i} با گستره منبع تقاطع معتبر ندارد";
        }
        return null;
    }

    public static VisitedTileBounds TileWorldBounds(BasemapGridLevel level, long col, long row)
    {
        var tileW = level.Resolution * level.TileSize[0];
        var tileH = level.Resolution * level.TileSize[1];
        return new(
            level.Origin[0] + col * tileW,
            level.Origin[1] - (row + 1) * tileH,
            level.Origin[0] + (col + 1) * tileW,
            level.Origin[1] - row * tileH);
    }

    private static VisitedTileBounds LimitsWorldBounds(BasemapGridLevel level)
    {
        var tileW = level.Resolution * level.TileSize[0];
        var tileH = level.Resolution * level.TileSize[1];
        return new(
            level.Origin[0] + level.Limits[0] * tileW,
            level.Origin[1] - (level.Limits[3] + 1) * tileH,
            level.Origin[0] + (level.Limits[2] + 1) * tileW,
            level.Origin[1] - level.Limits[1] * tileH);
    }

    public static bool TryGetAllowedTile(BasemapGridDocument grid, double[] extent, long levelIndex, long col, long row)
    {
        if (levelIndex < 0 || levelIndex >= grid.Levels.Count) return false;
        var level = grid.Levels[(int)levelIndex];
        if (col < level.Limits[0] || col > level.Limits[2] || row < level.Limits[1] || row > level.Limits[3]) return false;
        var bounds = TileWorldBounds(level, col, row);
        return bounds.MinX < extent[2] && bounds.MaxX > extent[0] && bounds.MinY < extent[3] && bounds.MaxY > extent[1];
    }

    public static bool TryParseStrictLong(string? text, out long value)
    {
        value = 0;
        if (string.IsNullOrEmpty(text)) return false;
        foreach (var ch in text) if (ch is < '0' or > '9') return false;
        return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    public static string FormatLong(long value) => value.ToString(CultureInfo.InvariantCulture);
}
