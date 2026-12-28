using NetTopologySuite.Geometries;
using WebGis.Host.Common;
using WebGis.Host.Data;

namespace WebGis.Host.Modules;

public sealed class NetworkGraphDto
{
    public List<NetworkJunctionDto> Junctions { get; set; } = [];
    public List<NetworkGraphEdgeDto> Edges { get; set; } = [];
    public List<NetworkGraphSourceDto> Sources { get; set; } = [];
}

public sealed class NetworkJunctionDto
{
    public string Id { get; set; } = "";
    public string Kind { get; set; } = "equipment"; // equipment | endpoint | source
    public Guid? FeatureId { get; set; }
    public Guid? AreaId { get; set; }
    public string Code { get; set; } = "";
    public string? Title { get; set; }
    public double Lon { get; set; }
    public double Lat { get; set; }
    public int Degree { get; set; }
}

public sealed class NetworkGraphEdgeDto
{
    public Guid FeatureId { get; set; }
    public string BusinessCode { get; set; } = "";
    public string FromJunctionId { get; set; } = "";
    public string ToJunctionId { get; set; } = "";
    public Guid? AreaId { get; set; }
}

public sealed class NetworkGraphSourceDto
{
    public Guid FeatureId { get; set; }
    public string BusinessCode { get; set; } = "";
    public string? Title { get; set; }
    public string GeometryKind { get; set; } = "";
    public string JunctionId { get; set; } = "";
    public Guid? AreaId { get; set; }
}

/// <summary>
/// Builds a geometric network snapshot from GIS equipment: equipment point features touched by line
/// endpoints become junctions, line endpoints without equipment become synthetic junctions, and source
/// equipment (e.g. substations) is attached to the junction it contains/snaps to.
/// </summary>
public static class NetworkGraphBuilder
{
    private const double EarthRadiusMeters = 6_371_000;

    public static NetworkGraphDto Build(
        List<FeatureHead> heads,
        IReadOnlyDictionary<Guid, CatalogEntityType> types,
        IReadOnlyCollection<Guid> sourceTypeIds,
        IReadOnlyCollection<Guid> sourceFeatureIds,
        double toleranceMeters)
    {
        if (toleranceMeters is < 0 or > 10_000) throw DomainException.BadRequest("تلورانس اتصال باید بین ۰ تا ۱۰۰۰۰ متر باشد");
        var typeById = types;
        string KindOf(FeatureHead head) => typeById.TryGetValue(head.TypeId, out var type) ? type.GeometryKind : "";
        string TitleOf(FeatureHead head) => typeById.TryGetValue(head.TypeId, out var type) ? type.Title : "";

        var requestedIds = sourceFeatureIds.ToHashSet();
        var sourceTypeSet = sourceTypeIds.ToHashSet();
        var graph = new NetworkGraphDto();
        var junctionById = new Dictionary<string, NetworkJunctionDto>();
        var syntheticIndex = 0;

        var lines = heads.Where(h => KindOf(h) == "LineString" && h.Geom is LineString line && line.NumPoints >= 2).ToList();
        if (lines.Count == 0) throw DomainException.BadRequest("هیچ خط انتقالی (LineString) برای ساخت شبکه یافت نشد", "no_lines");
        var pointFeatures = heads.Where(h => h.Geom is Point point && !point.IsEmpty).ToList();

        // Source equipment is defined by equipment type (e.g. substation) and/or explicit feature ids.
        var sourceFeatures = heads.Where(h => h.Geom is (Point or Polygon or MultiPolygon) && (requestedIds.Contains(h.Id) || sourceTypeSet.Contains(h.TypeId))).ToList();
        if (sourceFeatures.Count == 0) throw DomainException.BadRequest("هیچ تجهیز منبعی از نوع انتخاب‌شده یافت نشد؛ نوع تجهیزات منبع را بررسی کنید", "no_source_equipment");

        NetworkJunctionDto EquipmentJunction(FeatureHead pointFeature)
        {
            var id = "eq:" + pointFeature.Id.ToString("N");
            if (junctionById.TryGetValue(id, out var existing)) return existing;
            var point = (Point)pointFeature.Geom;
            var junction = new NetworkJunctionDto
            {
                Id = id, Kind = "equipment", FeatureId = pointFeature.Id, AreaId = pointFeature.AreaId,
                Code = pointFeature.BusinessCode, Title = TitleOf(pointFeature), Lon = point.X, Lat = point.Y,
            };
            junctionById[id] = junction;
            graph.Junctions.Add(junction);
            return junction;
        }

        NetworkJunctionDto SyntheticJunction(double lon, double lat, Guid? areaId, string kind, string? title = null)
        {
            syntheticIndex++;
            var junction = new NetworkJunctionDto
            {
                Id = (kind == "source" ? "src:" : "jx:") + syntheticIndex.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Kind = kind, AreaId = areaId, Code = (kind == "source" ? "SRC-" : "J-") + syntheticIndex.ToString("000", System.Globalization.CultureInfo.InvariantCulture),
                Title = title ?? (kind == "source" ? "جانکشن منبع" : "جانکشن انتهای خط"), Lon = lon, Lat = lat,
            };
            junctionById[junction.Id] = junction;
            graph.Junctions.Add(junction);
            return junction;
        }

        NetworkJunctionDto ResolveEndpoint(double lon, double lat, FeatureHead line)
        {
            FeatureHead? nearestPoint = null;
            var nearestDistance = double.MaxValue;
            foreach (var pointFeature in pointFeatures)
            {
                var point = (Point)pointFeature.Geom;
                var distance = DistanceMeters(lon, lat, point.X, point.Y);
                if (distance <= toleranceMeters && distance < nearestDistance) { nearestDistance = distance; nearestPoint = pointFeature; }
            }
            if (nearestPoint is not null) return EquipmentJunction(nearestPoint);
            NetworkJunctionDto? nearestSynthetic = null;
            var nearestSyntheticDistance = double.MaxValue;
            foreach (var junction in graph.Junctions.Where(j => j.Kind != "equipment"))
            {
                var distance = DistanceMeters(lon, lat, junction.Lon, junction.Lat);
                if (distance <= toleranceMeters && distance < nearestSyntheticDistance) { nearestSyntheticDistance = distance; nearestSynthetic = junction; }
            }
            if (nearestSynthetic is not null) return nearestSynthetic;
            return SyntheticJunction(lon, lat, line.AreaId, "endpoint");
        }

        // 1) Lines become edges between endpoint junctions (equipment point or synthetic endpoint).
        foreach (var lineHead in lines)
        {
            var line = (LineString)lineHead.Geom;
            var start = line.StartPoint;
            var end = line.EndPoint;
            var from = ResolveEndpoint(start.X, start.Y, lineHead);
            var to = ResolveEndpoint(end.X, end.Y, lineHead);
            graph.Edges.Add(new NetworkGraphEdgeDto
            {
                FeatureId = lineHead.Id, BusinessCode = lineHead.BusinessCode, FromJunctionId = from.Id, ToJunctionId = to.Id, AreaId = lineHead.AreaId,
            });
            from.Degree++; to.Degree++;
        }

        // 2) Point source equipment is itself a junction; polygon source equipment (substation) attaches
        //    to a junction contained in it, or to the closest junction within tolerance, otherwise a new junction.
        foreach (var sourceHead in sourceFeatures)
        {
            NetworkJunctionDto junction;
            if (sourceHead.Geom is Point sourcePoint)
            {
                junction = EquipmentJunction(sourceHead);
            }
            else
            {
                var polygon = sourceHead.Geom is MultiPolygon multi ? multi.GetGeometryN(0) : sourceHead.Geom;
                var interior = polygon.InteriorPoint;
                var inside = graph.Junctions
                    .Where(j => polygon.Contains(new Point(j.Lon, j.Lat)))
                    .OrderBy(j => DistanceMeters(interior.X, interior.Y, j.Lon, j.Lat))
                    .FirstOrDefault();
                if (inside is not null)
                {
                    junction = inside;
                }
                else
                {
                    var nearest = graph.Junctions
                        .Select(j => new { Junction = j, Distance = DistanceMeters(interior.X, interior.Y, j.Lon, j.Lat) })
                        .Where(x => x.Distance <= toleranceMeters)
                        .OrderBy(x => x.Distance)
                        .Select(x => x.Junction)
                        .FirstOrDefault();
                    junction = nearest ?? SyntheticJunction(interior.X, interior.Y, sourceHead.AreaId, "source");
                }
            }
            graph.Sources.Add(new NetworkGraphSourceDto
            {
                FeatureId = sourceHead.Id, BusinessCode = sourceHead.BusinessCode, Title = TitleOf(sourceHead),
                GeometryKind = KindOf(sourceHead), JunctionId = junction.Id, AreaId = sourceHead.AreaId,
            });
        }

        // Keep deterministic order for display/tests.
        graph.Junctions = graph.Junctions.OrderBy(j => j.Kind == "equipment" ? 0 : 1).ThenBy(j => j.Code).ToList();
        graph.Edges = graph.Edges.OrderBy(e => e.BusinessCode).ToList();
        graph.Sources = graph.Sources.OrderBy(s => s.BusinessCode).ToList();
        return graph;
    }

    public static double DistanceMeters(double lon1, double lat1, double lon2, double lat2)
    {
        var dLat = (lat2 - lat1) * Math.PI / 180;
        var dLon = (lon2 - lon1) * Math.PI / 180;
        var meanLat = (lat1 + lat2) * Math.PI / 360;
        var x = dLon * Math.Cos(meanLat);
        return Math.Sqrt(x * x + dLat * dLat) * EarthRadiusMeters;
    }
}
