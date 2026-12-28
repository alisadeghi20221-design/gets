using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using WebGis.Host.Common;

namespace WebGis.Host.Modules.Basemap;

public sealed class WmtsCapabilitiesDocument
{
    public List<WmtsLayerInfo> Layers { get; set; } = [];
}

public sealed class WmtsLayerInfo
{
    public string Identifier { get; set; } = "";
    public string Title { get; set; } = "";
    public List<WmtsStyleInfo> Styles { get; set; } = [];
    public List<string> Formats { get; set; } = [];
    public List<WmtsMatrixSetInfo> MatrixSets { get; set; } = [];
}

public sealed class WmtsStyleInfo
{
    public string Identifier { get; set; } = "";
    public string Title { get; set; } = "";
    public bool IsDefault { get; set; }
}

public sealed class WmtsMatrixSetInfo
{
    public string Identifier { get; set; } = "";
    public string Crs { get; set; } = "";
    public List<BasemapGridLevel> Levels { get; set; } = [];
}

public static class WmtsCapabilitiesParser
{
    private const string WmtsNamespace = "http://www.opengis.net/wmts/1.0";

    public static WmtsCapabilitiesDocument Parse(string xml, string viewCrs, int maxCharacters = 2 * 1024 * 1024)
    {
        XDocument document;
        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersFromEntities = 0,
                MaxCharactersInDocument = maxCharacters,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true
            };
            using var stringReader = new StringReader(xml);
            using var reader = XmlReader.Create(stringReader, settings);
            document = XDocument.Load(reader, LoadOptions.None);
        }
        catch (Exception ex) when (ex is XmlException or InvalidOperationException or ArgumentException)
        {
            throw Invalid("سند capabilities معتبر نیست");
        }

        var root = document.Root;
        if (root is null || root.Name.LocalName != "Capabilities" || root.Name.NamespaceName != WmtsNamespace)
            throw Invalid("ریشه سند WMTS Capabilities یا namespace آن معتبر نیست");
        var version = root.Attribute("version")?.Value;
        if (!string.IsNullOrWhiteSpace(version) && version != "1.0.0")
            throw Invalid("فقط WMTS 1.0.0 پشتیبانی می‌شود");

        var contents = Child(root, "Contents") ?? throw Invalid("بخش Contents در capabilities وجود ندارد");
        var parsedMatrices = new Dictionary<string, List<BasemapGridLevel>>(StringComparer.Ordinal);
        var matrixSetCrs = new Dictionary<string, string>(StringComparer.Ordinal);
        var layers = new List<WmtsLayerInfo>();

        foreach (var matrixSetElement in Children(contents, "TileMatrixSet"))
        {
            var id = ChildText(matrixSetElement, "Identifier");
            if (string.IsNullOrWhiteSpace(id)) throw Invalid("شناسه TileMatrixSet نامعتبر است");
            var supportedCrs = ChildText(matrixSetElement, "SupportedCRS");
            var crs = BasemapDomain.NormalizeCrs(supportedCrs);
            parsedMatrices[id] = ParseMatrices(matrixSetElement, crs, id);
            matrixSetCrs[id] = crs;
        }

        foreach (var layerElement in Children(contents, "Layer"))
        {
            var id = ChildText(layerElement, "Identifier");
            if (string.IsNullOrWhiteSpace(id)) throw Invalid("شناسه Layer نامعتبر است");
            var layer = new WmtsLayerInfo { Identifier = id.Trim(), Title = ChildText(layerElement, "Title")?.Trim() is { Length: > 0 } title ? title : id.Trim() };

            foreach (var styleElement in Children(layerElement, "Style"))
            {
                var styleId = ChildText(styleElement, "Identifier");
                if (string.IsNullOrWhiteSpace(styleId)) throw Invalid("شناسه Style نامعتبر است");
                var defaultText = ChildText(styleElement, "IsDefault");
                var isDefault = bool.TryParse(defaultText, out var parsedDefault) && parsedDefault;
                layer.Styles.Add(new WmtsStyleInfo
                {
                    Identifier = styleId.Trim(),
                    Title = ChildText(styleElement, "Title")?.Trim() is { Length: > 0 } styleTitle ? styleTitle : styleId.Trim(),
                    IsDefault = isDefault
                });
            }

            foreach (var format in Children(layerElement, "Format").Select(f => BasemapRegistry.NormalizeFormat(f.Value)))
                if (BasemapDomain.AllowedImageFormats.Contains(format) && !layer.Formats.Contains(format, StringComparer.OrdinalIgnoreCase))
                    layer.Formats.Add(format);

            foreach (var link in Children(layerElement, "TileMatrixSetLink"))
            {
                var matrixSetId = ChildText(link, "TileMatrixSet")?.Trim();
                if (string.IsNullOrWhiteSpace(matrixSetId)) throw Invalid("TileMatrixSetLink شناسه معتبر ندارد");
                if (!parsedMatrices.ContainsKey(matrixSetId))
                    throw Invalid($"TileMatrixSet «{matrixSetId}» تعریف نشده است");
                if (layer.MatrixSets.Any(m => m.Identifier == matrixSetId)) continue;
                var limits = ParseLimits(link);
                var allMatrices = parsedMatrices[matrixSetId];
                if (allMatrices.Count == 0) continue;
                var crs = matrixSetCrs[matrixSetId];
                if (crs != BasemapDomain.NormalizeCrs(viewCrs))
                {
                    layer.MatrixSets.Add(new WmtsMatrixSetInfo { Identifier = matrixSetId, Crs = crs, Levels = [] });
                    continue;
                }
                var levels = new List<BasemapGridLevel>();
                foreach (var sourceMatrix in allMatrices)
                {
                    var matrixId = sourceMatrix.MatrixId!;
                    if (limits.TryGetValue(matrixId, out var limit))
                    {
                        if (limit.MinCol < 0 || limit.MinRow < 0 || limit.MinCol > limit.MaxCol || limit.MinRow > limit.MaxRow ||
                            limit.MaxCol >= sourceMatrix.MatrixSize[0] || limit.MaxRow >= sourceMatrix.MatrixSize[1])
                            throw Invalid($"TileMatrixSetLimits برای «{matrixId}» با ابعاد matrix سازگار نیست");
                    }
                    else
                    {
                        limit = (0, 0, sourceMatrix.MatrixSize[0] - 1, sourceMatrix.MatrixSize[1] - 1);
                    }
                    levels.Add(new BasemapGridLevel
                    {
                        Level = levels.Count,
                        Resolution = sourceMatrix.Resolution,
                        Origin = sourceMatrix.Origin.ToArray(),
                        TileSize = sourceMatrix.TileSize.ToArray(),
                        MatrixSize = sourceMatrix.MatrixSize.ToArray(),
                        Limits = [limit.MinCol, limit.MinRow, limit.MaxCol, limit.MaxRow],
                        MatrixId = matrixId
                    });
                }
                layer.MatrixSets.Add(new WmtsMatrixSetInfo { Identifier = matrixSetId, Crs = crs, Levels = levels });
            }

            if (layer.Styles.Count > 0 && layer.Formats.Count > 0 && layer.MatrixSets.Any(m => m.Levels.Count > 0))
                layers.Add(layer);
        }

        return new WmtsCapabilitiesDocument { Layers = layers };
    }

    private static List<BasemapGridLevel> ParseMatrices(XElement matrixSetElement, string crs, string matrixSetId)
    {
        if (crs != "EPSG:3857")
            return [];
        var metersPerUnit = 1.0; // EPSG:3857 metres; unknown CRSs are never guessed.
        var result = new List<(string Id, double Resolution, double[] Origin, int[] TileSize, int[] MatrixSize, int Order)>();
        var order = 0;
        foreach (var matrix in Children(matrixSetElement, "TileMatrix"))
        {
            var id = ChildText(matrix, "Identifier");
            if (string.IsNullOrWhiteSpace(id)) throw Invalid("شناسه TileMatrix نامعتبر است");
            if (!double.TryParse(ChildText(matrix, "ScaleDenominator"), NumberStyles.Float, CultureInfo.InvariantCulture, out var scale) || !double.IsFinite(scale) || scale <= 0)
                throw Invalid($"ScaleDenominator برای «{id}» نامعتبر است");
            var cornerParts = (ChildText(matrix, "TopLeftCorner") ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (cornerParts.Length != 2 ||
                !double.TryParse(cornerParts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ||
                !double.TryParse(cornerParts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y) || !double.IsFinite(x) || !double.IsFinite(y))
                throw Invalid($"TopLeftCorner برای «{id}» نامعتبر است");
            if (!int.TryParse(ChildText(matrix, "TileWidth"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var tileWidth) || tileWidth <= 0 || tileWidth > 4096 ||
                !int.TryParse(ChildText(matrix, "TileHeight"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var tileHeight) || tileHeight <= 0 || tileHeight > 4096 ||
                !int.TryParse(ChildText(matrix, "MatrixWidth"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var matrixWidth) || matrixWidth <= 0 ||
                !int.TryParse(ChildText(matrix, "MatrixHeight"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var matrixHeight) || matrixHeight <= 0)
                throw Invalid($"ابعاد TileMatrix «{id}» نامعتبر است");
            // EPSG:3857 axis order is easting/northing (x,y), so TopLeftCorner stays as x,y.
            var resolution = scale * 0.00028 / metersPerUnit;
            if (!double.IsFinite(resolution) || resolution <= 0) throw Invalid($"resolution برای «{id}» نامعتبر است");
            result.Add((id.Trim(), resolution, [x, y], [tileWidth, tileHeight], [matrixWidth, matrixHeight], order++));
        }
        if (result.Count == 0) throw Invalid($"TileMatrixSet «{matrixSetId}» هیچ TileMatrix معتبری ندارد");
        if (result.Select(r => r.Resolution).Distinct().Count() != result.Count)
            throw Invalid($"resolutionهای تکراری در TileMatrixSet «{matrixSetId}» پشتیبانی نمی‌شود");
        return result.OrderByDescending(r => r.Resolution).ThenBy(r => r.Order).Select((r, index) => new BasemapGridLevel
        {
            Level = index,
            Resolution = r.Resolution,
            Origin = r.Origin,
            TileSize = r.TileSize,
            MatrixSize = r.MatrixSize,
            Limits = [0, 0, r.MatrixSize[0] - 1, r.MatrixSize[1] - 1],
            MatrixId = r.Id
        }).ToList();
    }

    private static Dictionary<string, (long MinCol, long MinRow, long MaxCol, long MaxRow)> ParseLimits(XElement link)
    {
        var result = new Dictionary<string, (long, long, long, long)>(StringComparer.Ordinal);
        var limitsContainer = Child(link, "TileMatrixSetLimits");
        if (limitsContainer is null) return result;
        foreach (var limit in Children(limitsContainer, "TileMatrixLimits"))
        {
            var matrixId = ChildText(limit, "TileMatrix")?.Trim();
            if (string.IsNullOrWhiteSpace(matrixId)) throw Invalid("TileMatrixLimits شناسه matrix ندارد");
            if (!TryLong(ChildText(limit, "MinTileCol"), out var minCol) || !TryLong(ChildText(limit, "MaxTileCol"), out var maxCol) ||
                !TryLong(ChildText(limit, "MinTileRow"), out var minRow) || !TryLong(ChildText(limit, "MaxTileRow"), out var maxRow))
                throw Invalid($"مقادیر limits برای «{matrixId}» نامعتبر است");
            if (result.TryGetValue(matrixId, out var existing) && existing != (minCol, minRow, maxCol, maxRow))
                throw Invalid($"limits تکراری و متناقض برای «{matrixId}»");
            result[matrixId] = (minCol, minRow, maxCol, maxRow);
        }
        return result;
    }

    private static bool TryLong(string? value, out long result) =>
        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out result);

    private static XElement? Child(XElement parent, string localName) =>
        parent.Elements().FirstOrDefault(e => e.Name.LocalName == localName);

    private static IEnumerable<XElement> Children(XElement parent, string localName) =>
        parent.Elements().Where(e => e.Name.LocalName == localName);

    private static string? ChildText(XElement parent, string localName) => Child(parent, localName)?.Value;

    private static BasemapUpstreamException Invalid(string safeMessage) =>
        new(502, "capabilities_invalid", safeMessage);
}
