using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using WebGis.Host.Modules.Basemap;

namespace WebGis.Host.Data;

public static class Seeder
{
    private static readonly GeometryFactory Gf = new(new PrecisionModel(), 4326);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly (Guid Id, string Code, string Title, string ActivityCode, int SortOrder, string Description)[] AreaSeeds =
    [
        (Guid.Parse("a0000000-0000-4000-8000-000000000001"), "AM-01", "امور مرکزی تهران", "WebGIS.Areas.AM-01", 1, "امور مرکزی تهران — تجهیزات هسته مرکزی شبکه"),
        (Guid.Parse("a0000000-0000-4000-8000-000000000002"), "AM-02", "امور شرق تهران", "WebGIS.Areas.AM-02", 2, "امور شرق تهران — تجهیزات شرق شبکه"),
        (Guid.Parse("a0000000-0000-4000-8000-000000000003"), "AM-03", "امور غرب تهران", "WebGIS.Areas.AM-03", 3, "امور غرب تهران — تجهیزات غرب شبکه")
    ];
    private static readonly (Guid Id, string Code, string Title, int SortOrder)[] LayerGroupSeeds =
    [
        (Guid.Parse("b0000000-0000-4000-8000-000000000001"), "line-equipment", "تجهیزات خط", 1),
        (Guid.Parse("b0000000-0000-4000-8000-000000000002"), "substation-equipment", "تجهیزات پست", 2)
    ];

    private static readonly Dictionary<string, (double Lon, double Lat)> BaseTowerCoordinates = new()
    {
        ["T-001"] = (51.35, 35.70), ["T-002"] = (51.40, 35.71), ["T-003"] = (51.45, 35.72), ["T-004"] = (51.50, 35.70),
    };
    // Expanded demo grid: substations are sources; towers sitting on line endpoints become junctions.
    private static readonly (string Code, string Area, double Lon, double Lat, decimal Height, string Material, int Voltage)[] ExpandedTowerSeeds =
    [
        ("T-101", "AM-03", 51.315, 35.692, 38.5m, "steel", 230), ("T-102", "AM-03", 51.330, 35.725, 44.0m, "concrete", 230),
        ("T-103", "AM-03", 51.325, 35.655, 36.0m, "steel", 230), ("T-104", "AM-03", 51.365, 35.685, 47.5m, "steel", 230),
        ("T-105", "AM-03", 51.355, 35.748, 41.0m, "concrete", 230), ("T-106", "AM-03", 51.345, 35.665, 34.5m, "steel", 230),
        ("T-107", "AM-01", 51.380, 35.735, 49.0m, "steel", 230), ("T-108", "AM-01", 51.385, 35.675, 40.0m, "concrete", 230),
        ("T-109", "AM-01", 51.415, 35.685, 45.0m, "steel", 230), ("T-110", "AM-01", 51.425, 35.745, 52.0m, "concrete", 230),
        ("T-111", "AM-01", 51.432, 35.655, 39.5m, "steel", 230), ("T-112", "AM-01", 51.410, 35.732, 43.0m, "concrete", 230),
        ("T-113", "AM-01", 51.452, 35.688, 46.0m, "steel", 230), ("T-114", "AM-01", 51.447, 35.665, 37.5m, "steel", 230),
        ("T-115", "AM-02", 51.472, 35.712, 41.5m, "concrete", 230), ("T-116", "AM-02", 51.488, 35.735, 50.0m, "steel", 230),
        ("T-117", "AM-02", 51.482, 35.668, 36.5m, "concrete", 230), ("T-118", "AM-02", 51.512, 35.725, 48.0m, "steel", 230),
        ("T-119", "AM-02", 51.518, 35.678, 42.5m, "steel", 230), ("T-120", "AM-02", 51.532, 35.695, 54.0m, "concrete", 230),
        ("T-121", "AM-02", 51.535, 35.722, 39.0m, "steel", 230),
    ];
    private static readonly (string Code, string Area, string From, string To, int Voltage, string Conductor)[] ExpandedLineSeeds =
    [
        ("L-101", "AM-03", "T-001", "T-101", 230, "ACSR 400"), ("L-102", "AM-03", "T-001", "T-104", 230, "ACSR 500"),
        ("L-103", "AM-03", "T-101", "T-102", 230, "ACSR 400"), ("L-104", "AM-03", "T-102", "T-105", 230, "ACSR 315"),
        ("L-105", "AM-03", "T-102", "T-104", 230, "ACSR 400"), ("L-106", "AM-03", "T-101", "T-103", 230, "ACSR 315"),
        ("L-107", "AM-03", "T-103", "T-106", 230, "ACSR 315"), ("L-108", "AM-03", "T-106", "T-104", 230, "ACSR 400"),
        ("L-109", "AM-03", "T-104", "T-107", 230, "ACSR 400"), ("L-110", "AM-03", "T-105", "T-107", 230, "ACSR 500"),
        ("L-111", "AM-03", "T-106", "T-001", 230, "ACSR 400"), ("L-112", "AM-03", "T-104", "T-002", 230, "ACSR 500"),
        ("L-113", "AM-01", "T-002", "T-112", 230, "ACSR 500"), ("L-114", "AM-01", "T-002", "T-109", 230, "ACSR 400"),
        ("L-115", "AM-01", "T-002", "T-108", 230, "ACSR 400"), ("L-116", "AM-01", "T-107", "T-110", 230, "ACSR 315"),
        ("L-117", "AM-01", "T-107", "T-108", 230, "ACSR 400"), ("L-118", "AM-01", "T-108", "T-109", 230, "ACSR 400"),
        ("L-119", "AM-01", "T-109", "T-111", 230, "ACSR 315"), ("L-120", "AM-01", "T-111", "T-114", 230, "ACSR 400"),
        ("L-121", "AM-01", "T-109", "T-112", 230, "ACSR 500"), ("L-122", "AM-01", "T-112", "T-110", 230, "ACSR 500"),
        ("L-123", "AM-01", "T-110", "T-003", 230, "ACSR 500"), ("L-124", "AM-01", "T-112", "T-003", 230, "ACSR 500"),
        ("L-125", "AM-01", "T-003", "T-113", 230, "ACSR 400"), ("L-126", "AM-01", "T-114", "T-113", 230, "ACSR 315"),
        ("L-127", "AM-01", "T-108", "T-106", 230, "ACSR 400"), ("L-128", "AM-01", "T-003", "T-115", 230, "ACSR 500"),
        ("L-129", "AM-01", "T-113", "T-115", 230, "ACSR 400"), ("L-130", "AM-02", "T-004", "T-115", 230, "ACSR 400"),
        ("L-131", "AM-02", "T-004", "T-118", 230, "ACSR 500"), ("L-132", "AM-02", "T-115", "T-116", 230, "ACSR 400"),
        ("L-133", "AM-02", "T-116", "T-118", 230, "ACSR 500"), ("L-134", "AM-02", "T-118", "T-121", 230, "ACSR 400"),
        ("L-135", "AM-02", "T-121", "T-120", 230, "ACSR 315"), ("L-136", "AM-02", "T-120", "T-119", 230, "ACSR 400"),
        ("L-137", "AM-02", "T-119", "T-117", 230, "ACSR 315"), ("L-138", "AM-02", "T-117", "T-004", 230, "ACSR 400"),
        ("L-139", "AM-02", "T-117", "T-113", 230, "ACSR 400"),
    ];
    private static readonly (string Code, string Area, double Lon, double Lat, int Voltage, decimal Capacity, string Ownership)[] ExpandedSubstationSeeds =
    [
        ("S-002", "AM-03", 51.330, 35.725, 230, 160m, "regional"), ("S-003", "AM-01", 51.410, 35.732, 230, 400m, "regional"),
        ("S-004", "AM-01", 51.415, 35.685, 230, 315m, "regional"), ("S-005", "AM-02", 51.488, 35.735, 230, 400m, "regional"),
        ("S-006", "AM-02", 51.518, 35.678, 230, 200m, "private"),
    ];
    private static readonly (string Code, string Area, double Lon, double Lat, decimal Capacity, int Voltage, string Cooling)[] ExpandedTransformerSeeds =
    [
        ("TR-001", "AM-03", 51.3535, 35.702, 160m, 230, "onan"), ("TR-002", "AM-03", 51.3465, 35.698, 160m, 230, "onaf"),
        ("TR-003", "AM-03", 51.333, 35.728, 80m, 230, "onan"), ("TR-004", "AM-01", 51.4135, 35.734, 200m, 230, "onaf"),
        ("TR-005", "AM-01", 51.4065, 35.730, 200m, 230, "onaf"), ("TR-006", "AM-01", 51.418, 35.688, 160m, 230, "onan"),
        ("TR-007", "AM-02", 51.4935, 35.738, 200m, 230, "onaf"), ("TR-008", "AM-02", 51.522, 35.681, 100m, 230, "onan"),
    ];

    public static async Task SeedAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WebGisDbContext>();
        if (!await db.ReferenceRevisions.AnyAsync())
        {
            db.ReferenceRevisions.Add(new ReferenceRevision { Id = 1, CurrentRevision = 1, UpdatedAtUtc = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        await EnsureAreasAsync(db);
        await EnsureLayerGroupsAsync(db);
        await BasemapFixtureSeeder.EnsureAsync(db, scope.ServiceProvider);
        if (await db.EntityTypes.AnyAsync())
        {
            await EnsureSystemExtrasAsync(db);
            await db.SaveChangesAsync();
            return;
        }

        // ---- Dynamic catalog metadata (relational metadata + typed values in attrs jsonb) ----
        var tower = new CatalogEntityType { Code = "tower", Title = "دکل انتقال", GeometryKind = "Point" };
        var line = new CatalogEntityType { Code = "line", Title = "خط انتقال هوایی", GeometryKind = "LineString" };
        var substation = new CatalogEntityType { Code = "substation", Title = "پست انتقال", GeometryKind = "Polygon" };
        db.EntityTypes.AddRange(tower, line, substation);
        await db.SaveChangesAsync();

        var towerSchema = new CatalogSchemaVersion { TypeId = tower.Id, Number = 1 };
        var lineSchema = new CatalogSchemaVersion { TypeId = line.Id, Number = 1 };
        var substationSchema = new CatalogSchemaVersion { TypeId = substation.Id, Number = 1 };
        db.SchemaVersions.AddRange(towerSchema, lineSchema, substationSchema);
        await db.SaveChangesAsync();
        tower.CurrentSchemaId = towerSchema.Id; line.CurrentSchemaId = lineSchema.Id; substation.CurrentSchemaId = substationSchema.Id;

        var fTowerHeight = new CatalogField { SchemaId = towerSchema.Id, StableKey = "height_m", Title = "ارتفاع دکل", DataType = "decimal", Required = true, Unit = "متر", MinValue = 1, MaxValue = 250, SortOrder = 1 };
        var fTowerMaterial = new CatalogField { SchemaId = towerSchema.Id, StableKey = "material", Title = "جنس دکل", DataType = "enum", Required = true, SortOrder = 2 };
        var fTowerVoltage = new CatalogField { SchemaId = towerSchema.Id, StableKey = "voltage_kv", Title = "سطح ولتاژ", DataType = "integer", Required = true, Unit = "کیلوولت", MinValue = 1, MaxValue = 1000, SortOrder = 3 };
        var fLineVoltage = new CatalogField { SchemaId = lineSchema.Id, StableKey = "voltage_kv", Title = "سطح ولتاژ", DataType = "integer", Required = true, Unit = "کیلوولت", MinValue = 1, MaxValue = 1000, SortOrder = 1 };
        var fLineLength = new CatalogField { SchemaId = lineSchema.Id, StableKey = "length_km", Title = "طول خط", DataType = "decimal", Required = true, Unit = "کیلومتر", MinValue = 0, MaxValue = 10000, SortOrder = 2 };
        var fLineConductor = new CatalogField { SchemaId = lineSchema.Id, StableKey = "conductor", Title = "نوع هادی", DataType = "string", Required = true, SortOrder = 3 };
        var fSubVoltage = new CatalogField { SchemaId = substationSchema.Id, StableKey = "voltage_kv", Title = "سطح ولتاژ", DataType = "integer", Required = true, Unit = "کیلوولت", MinValue = 1, MaxValue = 1000, SortOrder = 1 };
        var fSubCapacity = new CatalogField { SchemaId = substationSchema.Id, StableKey = "capacity_mva", Title = "ظرفیت پست", DataType = "decimal", Required = true, Unit = "مگاولت‌آمپر", MinValue = 0, SortOrder = 2 };
        var fSubOwnership = new CatalogField { SchemaId = substationSchema.Id, StableKey = "ownership", Title = "نوع مالکیت", DataType = "enum", Required = true, SortOrder = 3 };
        db.Fields.AddRange(fTowerHeight, fTowerMaterial, fTowerVoltage, fLineVoltage, fLineLength, fLineConductor, fSubVoltage, fSubCapacity, fSubOwnership);
        await db.SaveChangesAsync();
        db.DomainValues.AddRange(
            new CatalogDomainValue { FieldId = fTowerMaterial.Id, Code = "steel", Title = "فولادی", SortOrder = 1 },
            new CatalogDomainValue { FieldId = fTowerMaterial.Id, Code = "concrete", Title = "بتنی", SortOrder = 2 },
            new CatalogDomainValue { FieldId = fSubOwnership.Id, Code = "regional", Title = "شرکت برق منطقه‌ای", SortOrder = 1 },
            new CatalogDomainValue { FieldId = fSubOwnership.Id, Code = "private", Title = "بخش خصوصی", SortOrder = 2 });

        var layerTowers = new CatalogLayer
        {
            TypeId = tower.Id, GroupId = LayerGroupSeeds[0].Id, Code = "towers", Title = "دکل‌های انتقال", SortOrder = 1,
            StyleJson = JsonSerializer.Serialize(new { color = "#0b6272", strokeColor = "#084b58", fillColor = "#0b6272", fillOpacity = 0.9, strokeWidth = 2, radius = 9, markerShape = "triangle", lineDash = "solid" }, JsonOptions)
        };
        var layerLines = new CatalogLayer
        {
            TypeId = line.Id, GroupId = LayerGroupSeeds[0].Id, Code = "lines", Title = "خطوط انتقال هوایی", SortOrder = 2,
            StyleJson = JsonSerializer.Serialize(new { color = "#c0392b", strokeColor = "#c0392b", fillColor = "#c0392b", fillOpacity = 0.2, strokeWidth = 4, radius = 5, markerShape = "circle", lineDash = "solid" }, JsonOptions)
        };
        var layerSubs = new CatalogLayer
        {
            TypeId = substation.Id, GroupId = LayerGroupSeeds[1].Id, Code = "substations", Title = "پست‌های انتقال", SortOrder = 3,
            StyleJson = JsonSerializer.Serialize(new { color = "#b7791f", strokeColor = "#8a5a12", fillColor = "#e7b75b", fillOpacity = 0.4, strokeWidth = 2, radius = 6, markerShape = "circle", lineDash = "solid" }, JsonOptions)
        };
        db.Layers.AddRange(layerTowers, layerLines, layerSubs);
        await db.SaveChangesAsync();

        // ---- Sample transmission network features, revision 1 ----
        FeatureHead AddFeature(CatalogEntityType type, CatalogSchemaVersion schema, Guid areaId, string code, Geometry geom, object attrs)
        {
            var now = DateTime.UtcNow;
            var head = new FeatureHead { Id = Guid.NewGuid(), TypeId = type.Id, SchemaId = schema.Id, AreaId = areaId, BusinessCode = code, State = "Active", Geom = geom, AttrsJson = JsonSerializer.Serialize(attrs, JsonOptions), Revision = 1, UpdatedAtUtc = now };
            db.FeatureHeads.Add(head);
            db.FeatureHistories.Add(new FeatureHistory { FeatureId = head.Id, TypeId = type.Id, SchemaId = schema.Id, AreaId = areaId, BusinessCode = code, State = "Active", Geom = geom, AttrsJson = head.AttrsJson, ValidFromRevision = 1, ValidToRevision = null, Deleted = false, Operation = "Insert", ChangedAtUtc = now });
            return head;
        }
        var central = AreaSeeds[0].Id; var east = AreaSeeds[1].Id; var west = AreaSeeds[2].Id;
        var t1 = AddFeature(tower, towerSchema, west, "T-001", Point(51.35, 35.70), new { height_m = 45.5m, material = "steel", voltage_kv = 230 });
        var t2 = AddFeature(tower, towerSchema, central, "T-002", Point(51.40, 35.71), new { height_m = 42m, material = "concrete", voltage_kv = 230 });
        var t3 = AddFeature(tower, towerSchema, central, "T-003", Point(51.45, 35.72), new { height_m = 48m, material = "steel", voltage_kv = 230 });
        var t4 = AddFeature(tower, towerSchema, east, "T-004", Point(51.50, 35.70), new { height_m = 40m, material = "steel", voltage_kv = 230 });
        var l1 = AddFeature(line, lineSchema, west, "L-001", Line((51.35, 35.70), (51.40, 35.71)), new { voltage_kv = 230, length_km = 4.5m, conductor = "ACSR 400" });
        var l2 = AddFeature(line, lineSchema, central, "L-002", Line((51.40, 35.71), (51.45, 35.72)), new { voltage_kv = 230, length_km = 4.8m, conductor = "ACSR 400" });
        var l3 = AddFeature(line, lineSchema, east, "L-003", Line((51.45, 35.72), (51.50, 35.70)), new { voltage_kv = 230, length_km = 4.9m, conductor = "ACSR 400" });
        var s1 = AddFeature(substation, substationSchema, west, "S-001", Polygon((51.34, 35.695), (51.36, 35.695), (51.36, 35.705), (51.34, 35.705)), new { voltage_kv = 230, capacity_mva = 320m, ownership = "regional" });
        await db.SaveChangesAsync();

        var (transformer, transformerSchema) = await EnsureTransformerCatalogAsync(db);
        await AddExpandedFeaturesAsync(db, 1, tower, towerSchema, line, lineSchema, substation, substationSchema, transformer, transformerSchema);

        var network = new NetworkDefinition { Code = "transmission-230", Title = "شبکه ۲۳۰ کیلوولت نمونه", Description = "شبکه نمونه چهار دکلی برای آزمون جهت جریان و تحلیل اتصال" };
        db.NetworkDefinitions.Add(network);
        await db.SaveChangesAsync();
        db.NetworkMembers.AddRange(
            new NetworkMember { NetworkId = network.Id, FeatureId = t1.Id, Role = "Source", Enabled = true },
            new NetworkMember { NetworkId = network.Id, FeatureId = t2.Id, Role = "None", Enabled = true },
            new NetworkMember { NetworkId = network.Id, FeatureId = t3.Id, Role = "None", Enabled = true },
            new NetworkMember { NetworkId = network.Id, FeatureId = t4.Id, Role = "Sink", Enabled = true },
            new NetworkMember { NetworkId = network.Id, FeatureId = l1.Id, Role = "Edge", Enabled = true, FromNodeFeatureId = t1.Id, ToNodeFeatureId = t2.Id },
            new NetworkMember { NetworkId = network.Id, FeatureId = l2.Id, Role = "Edge", Enabled = true, FromNodeFeatureId = t2.Id, ToNodeFeatureId = t3.Id },
            new NetworkMember { NetworkId = network.Id, FeatureId = l3.Id, Role = "Edge", Enabled = true, FromNodeFeatureId = t3.Id, ToNodeFeatureId = t4.Id });

        await EnsureSystemExtrasAsync(db);
        await db.SaveChangesAsync();
    }

    private static async Task EnsureSystemExtrasAsync(WebGisDbContext db)
    {
        await EnsureAreasAsync(db);
        await EnsureLayerGroupsAsync(db);
        await EnsureLayerSymbologyAsync(db);
        await EnsureTransformerCatalogAsync(db);
        await EnsureExpandedDemoDataAsync(db);
        if (!await db.Profiles.AnyAsync(x => x.IsSystem))
        {
            var layers = await db.Layers.OrderBy(x => x.SortOrder).Select(x => x.Id).ToListAsync();
            var basemap = await db.BasemapSources.AsNoTracking()
                .Where(x => x.State == "active" && x.PublishedRevision != null)
                .OrderBy(x => x.CreatedAtUtc).Select(x => (Guid?)x.Id).FirstOrDefaultAsync();
            var content = new
            {
                version = 1, extent = new[] { 51.30, 35.64, 51.55, 35.78 }, basemapId = basemap,
                layerIds = layers,
                visibility = layers.ToDictionary(id => id.ToString(), _ => true),
                opacity = layers.ToDictionary(id => id.ToString(), _ => 1.0),
                filters = new Dictionary<string, object>(), style = new Dictionary<string, object>(), labels = new Dictionary<string, bool>()
            };
            db.Profiles.Add(new MapProfile
            {
                Id = Guid.NewGuid(), OwnerId = null, Name = "پروفایل پیش فرض سیستم", Description = "چیدمان سازمانی مشترک نقشه",
                IsSystem = true, IsDefault = false, ContentJson = JsonSerializer.Serialize(content, JsonOptions)
            });
        }
        if (!await db.ReportDefinitions.AnyAsync())
        {
            db.ReportDefinitions.AddRange(
                new ReportDefinition { Code = "overall", Title = "گزارش کلی", Description = "شمارش تجهیزات و جمع شاخص‌های اصلی هر لایه", SortOrder = 1 },
                new ReportDefinition { Code = "layer", Title = "گزارش لایه", Description = "توزیع مقادیر یک فیلد انتخابی در لایه", SortOrder = 2 });
        }
        if (!await db.FeatureTemplates.AnyAsync())
        {
            var types = await db.EntityTypes.AsNoTracking().ToDictionaryAsync(t => t.Code, t => t.Id);
            void AddTemplate(string typeCode, string name, string description, object defaults)
            {
                if (types.TryGetValue(typeCode, out var typeId))
                    db.FeatureTemplates.Add(new FeatureTemplate
                    {
                        TypeId = typeId, Name = name, Description = description,
                        DefaultsJson = JsonSerializer.Serialize(defaults, JsonOptions)
                    });
            }
            AddTemplate("tower", "دکل فولادی ۲۳۰ کیلوولت", "قالب پیش‌فرض دکل فولادی شبکه ۲۳۰ کیلوولت", new { height_m = 45m, material = "steel", voltage_kv = 230 });
            AddTemplate("tower", "دکل بتنی ۲۳۰ کیلوولت", "قالب پیش‌فرض دکل بتنی شبکه ۲۳۰ کیلوولت", new { height_m = 42m, material = "concrete", voltage_kv = 230 });
            AddTemplate("line", "خط هوایی ACSR 400", "قالب خط ۲۳۰ کیلوولت با هادی ACSR 400 (طول اولیه ۴.۵ کیلومتر)", new { voltage_kv = 230, length_km = 4.5m, conductor = "ACSR 400" });
            AddTemplate("substation", "پست ۲۳۰ کیلوولت منطقه‌ای", "قالب پست انتقال ۲۳۰ کیلوولت با مالکیت شرکت برق منطقه‌ای", new { voltage_kv = 230, capacity_mva = 320m, ownership = "regional" });
        }
        await EnsureCompositeDemoTemplateAsync(db);
    }

    private static async Task<Dictionary<string, Guid>> EnsureAreasAsync(WebGisDbContext db)
    {
        var existing = await db.Areas.ToListAsync();
        foreach (var seed in AreaSeeds)
        {
            if (existing.Any(a => a.Code == seed.Code)) continue;
            var area = new CatalogArea
            {
                Id = seed.Id, Code = seed.Code, Title = seed.Title, ActivityCode = seed.ActivityCode,
                Description = seed.Description, SortOrder = seed.SortOrder, IsActive = true
            };
            db.Areas.Add(area);
            existing.Add(area);
        }
        var defaultArea = existing.First(a => a.Code == "AM-01").Id;
        // Upgrade rows created before the areas feature existed; every equipment must belong to an امور.
        var legacyHeads = await db.FeatureHeads.Where(f => f.AreaId == null).ToListAsync();
        foreach (var head in legacyHeads) head.AreaId = defaultArea;
        var legacyHistory = await db.FeatureHistories.Where(h => h.AreaId == null).ToListAsync();
        foreach (var history in legacyHistory) history.AreaId = defaultArea;
        var legacyDeltas = await db.Deltas.Where(d => d.AreaId == null).ToListAsync();
        foreach (var delta in legacyDeltas) delta.AreaId = defaultArea;
        await db.SaveChangesAsync();
        return existing.ToDictionary(a => a.Code, a => a.Id);
    }

    private static async Task EnsureLayerGroupsAsync(WebGisDbContext db)
    {
        var existing = await db.LayerGroups.ToListAsync();
        foreach (var seed in LayerGroupSeeds)
        {
            if (existing.Any(g => g.Code == seed.Code)) continue;
            var group = new CatalogLayerGroup { Id = seed.Id, Code = seed.Code, Title = seed.Title, SortOrder = seed.SortOrder };
            db.LayerGroups.Add(group);
            existing.Add(group);
        }
        await db.SaveChangesAsync();
        var lineGroup = existing.First(g => g.Code == "line-equipment").Id;
        var substationGroup = existing.First(g => g.Code == "substation-equipment").Id;
        var ungrouped = await db.Layers.Where(l => l.GroupId == null).ToListAsync();
        foreach (var layer in ungrouped)
        {
            if (layer.Code is "towers" or "lines") layer.GroupId = lineGroup;
            else if (layer.Code == "substations") layer.GroupId = substationGroup;
        }
        await db.SaveChangesAsync();
    }

    private static async Task EnsureLayerSymbologyAsync(WebGisDbContext db)
    {
        var layers = await db.Layers.ToListAsync();
        var changed = false;
        foreach (var layer in layers)
        {
            var layerChanged = false;
            var style = new Dictionary<string, object?>();
            try
            {
                using var doc = JsonDocument.Parse(layer.StyleJson);
                foreach (var property in doc.RootElement.EnumerateObject())
                    style[property.Name] = JsonSerializer.Deserialize<object?>(property.Value.GetRawText());
            }
            catch { /* malformed legacy style is normalised below */ }
            if (!style.ContainsKey("markerShape"))
            {
                style["markerShape"] = layer.Code == "towers" ? "triangle" : "circle";
                layerChanged = true;
            }
            if (!style.ContainsKey("lineDash"))
            {
                style["lineDash"] = "solid";
                layerChanged = true;
            }
            if (!style.ContainsKey("hatchPattern"))
            {
                style["hatchPattern"] = layer.Code == "substations" ? "diagonal" : "none";
                layerChanged = true;
            }
            if (!style.ContainsKey("hatchColor"))
            {
                style["hatchColor"] = layer.Code == "substations" ? "#8a5a12" : "#084b58";
                layerChanged = true;
            }
            if (!style.ContainsKey("hatchOpacity"))
            {
                style["hatchOpacity"] = 0.65;
                layerChanged = true;
            }
            if (!style.ContainsKey("hatchSpacing"))
            {
                style["hatchSpacing"] = 8;
                layerChanged = true;
            }
            var radiusTooSmall = style.TryGetValue("radius", out var radiusValue) && radiusValue switch
            {
                JsonElement element when element.ValueKind == JsonValueKind.Number => element.GetDouble() <= 7,
                double number => number <= 7,
                _ => false
            };
            if (layer.Code == "towers" && radiusTooSmall)
            {
                style["radius"] = 9;
                layerChanged = true;
            }
            if (layerChanged) { layer.StyleJson = JsonSerializer.Serialize(style, JsonOptions); changed = true; }
        }
        if (changed) await db.SaveChangesAsync();
    }

    private static async Task EnsureCompositeDemoTemplateAsync(WebGisDbContext db)
    {
        var substation = await db.EntityTypes.FirstOrDefaultAsync(t => t.Code == "substation");
        var transformer = await db.EntityTypes.FirstOrDefaultAsync(t => t.Code == "transformer");
        if (substation is null || transformer is null) return;
        const string name = "پست ۲۳۰ کیلوولت با دو ترانسفورماتور قدرت";
        if (await db.FeatureTemplates.AnyAsync(t => t.TypeId == substation.Id && t.Name == name)) return;
        var components = new JsonArray(
            new JsonObject
            {
                ["typeId"] = transformer.Id.ToString(), ["typeCode"] = "transformer", ["typeTitle"] = "ترانسفورماتور قدرت",
                ["relativeGeometry"] = new JsonObject { ["type"] = "Point", ["coordinates"] = new JsonArray(25, 15) },
                ["attrs"] = new JsonObject { ["capacity_mva"] = 160m, ["voltage_kv"] = 230, ["cooling"] = "onan" }
            },
            new JsonObject
            {
                ["typeId"] = transformer.Id.ToString(), ["typeCode"] = "transformer", ["typeTitle"] = "ترانسفورماتور قدرت",
                ["relativeGeometry"] = new JsonObject { ["type"] = "Point", ["coordinates"] = new JsonArray(-25, -15) },
                ["attrs"] = new JsonObject { ["capacity_mva"] = 160m, ["voltage_kv"] = 230, ["cooling"] = "onaf" }
            });
        var composite = new JsonObject { ["version"] = 1, ["components"] = components };
        var now = DateTime.UtcNow;
        db.FeatureTemplates.Add(new FeatureTemplate
        {
            TypeId = substation.Id, Name = name,
            Description = "قالب نمونه: با رسم چندضلعی پست، دو ترانسفورماتور قدرت داخل آن درج می‌شوند",
            DefaultsJson = "{\"voltage_kv\":230,\"capacity_mva\":320,\"ownership\":\"regional\"}",
            CompositeJson = composite.ToJsonString(), IsActive = true, CreatedAtUtc = now, UpdatedAtUtc = now
        });
        await db.SaveChangesAsync();
    }

    private static async Task<(CatalogEntityType Type, CatalogSchemaVersion Schema)> EnsureTransformerCatalogAsync(WebGisDbContext db)
    {
        var type = await db.EntityTypes.FirstOrDefaultAsync(t => t.Code == "transformer");
        CatalogSchemaVersion schema;
        if (type is null)
        {
            type = new CatalogEntityType { Code = "transformer", Title = "ترانسفورماتور قدرت", GeometryKind = "Point", State = "Published" };
            db.EntityTypes.Add(type);
            await db.SaveChangesAsync();
            schema = new CatalogSchemaVersion { TypeId = type.Id, Number = 1, State = "Published" };
            db.SchemaVersions.Add(schema);
            await db.SaveChangesAsync();
            type.CurrentSchemaId = schema.Id;
            var capacityField = new CatalogField { SchemaId = schema.Id, StableKey = "capacity_mva", Title = "ظرفیت نامی", DataType = "decimal", Required = true, Unit = "مگاولت‌آمپر", MinValue = 0, MaxValue = 2000, SortOrder = 1 };
            var voltageField = new CatalogField { SchemaId = schema.Id, StableKey = "voltage_kv", Title = "سطح ولتاژ", DataType = "integer", Required = true, Unit = "کیلوولت", MinValue = 1, MaxValue = 1000, SortOrder = 2 };
            var coolingField = new CatalogField { SchemaId = schema.Id, StableKey = "cooling", Title = "نوع خنک‌کننده", DataType = "enum", Required = true, SortOrder = 3 };
            db.Fields.AddRange(capacityField, voltageField, coolingField);
            await db.SaveChangesAsync();
            db.DomainValues.AddRange(
                new CatalogDomainValue { FieldId = coolingField.Id, Code = "onan", Title = "روغن طبیعی - هوای طبیعی (ONAN)", SortOrder = 1 },
                new CatalogDomainValue { FieldId = coolingField.Id, Code = "onaf", Title = "روغن طبیعی - هوای اجباری (ONAF)", SortOrder = 2 },
                new CatalogDomainValue { FieldId = coolingField.Id, Code = "ofaf", Title = "روغن اجباری - هوای اجباری (OFAF)", SortOrder = 3 });
            await db.SaveChangesAsync();
        }
        else
        {
            schema = type.CurrentSchemaId is Guid schemaId
                ? await db.SchemaVersions.FirstAsync(s => s.Id == schemaId)
                : await db.SchemaVersions.Where(s => s.TypeId == type.Id).OrderByDescending(s => s.Number).FirstAsync();
        }
        if (!await db.Layers.AnyAsync(l => l.Code == "transformers"))
        {
            var groupId = await db.LayerGroups.Where(g => g.Code == "substation-equipment").Select(g => (Guid?)g.Id).FirstOrDefaultAsync();
            var styleJson = JsonSerializer.Serialize(new
            {
                color = "#6d28d9", strokeColor = "#4c1d95", fillColor = "#8b5cf6", fillOpacity = 0.85, strokeWidth = 2, radius = 7,
                markerShape = "diamond", lineDash = "solid", hatchPattern = "none", hatchColor = "#4c1d95", hatchOpacity = 0.65, hatchSpacing = 8
            }, JsonOptions);
            db.Layers.Add(new CatalogLayer { TypeId = type.Id, GroupId = groupId, Code = "transformers", Title = "ترانسفورماتورهای قدرت", SortOrder = 4, IsVisible = true, StyleJson = styleJson });
            await db.SaveChangesAsync();
        }
        return (type, schema);
    }

    private static async Task EnsureExpandedDemoDataAsync(WebGisDbContext db)
    {
        var expectedCodes = ExpandedTowerSeeds.Select(s => s.Code)
            .Concat(ExpandedLineSeeds.Select(s => s.Code))
            .Concat(ExpandedSubstationSeeds.Select(s => s.Code))
            .Concat(ExpandedTransformerSeeds.Select(s => s.Code))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var existingCodes = (await db.FeatureHeads.Select(h => h.BusinessCode).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (expectedCodes.All(existingCodes.Contains)) return;
        var tower = await db.EntityTypes.FirstAsync(t => t.Code == "tower");
        var line = await db.EntityTypes.FirstAsync(t => t.Code == "line");
        var substation = await db.EntityTypes.FirstAsync(t => t.Code == "substation");
        var transformer = await db.EntityTypes.FirstAsync(t => t.Code == "transformer");
        var towerSchema = await db.SchemaVersions.FirstAsync(s => s.Id == tower.CurrentSchemaId);
        var lineSchema = await db.SchemaVersions.FirstAsync(s => s.Id == line.CurrentSchemaId);
        var substationSchema = await db.SchemaVersions.FirstAsync(s => s.Id == substation.CurrentSchemaId);
        var transformerSchema = await db.SchemaVersions.FirstAsync(s => s.Id == transformer.CurrentSchemaId);
        var reference = await db.ReferenceRevisions.FirstAsync();
        var revision = reference.CurrentRevision + 1;
        var added = await AddExpandedFeaturesAsync(db, revision, tower, towerSchema, line, lineSchema, substation, substationSchema, transformer, transformerSchema);
        if (added > 0)
        {
            reference.CurrentRevision = revision;
            reference.UpdatedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
    }

    private static async Task<int> AddExpandedFeaturesAsync(
        WebGisDbContext db, long revision,
        CatalogEntityType tower, CatalogSchemaVersion towerSchema,
        CatalogEntityType line, CatalogSchemaVersion lineSchema,
        CatalogEntityType substation, CatalogSchemaVersion substationSchema,
        CatalogEntityType transformer, CatalogSchemaVersion transformerSchema)
    {
        var existingCodes = (await db.FeatureHeads.Select(h => h.BusinessCode).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var areaIds = await db.Areas.AsNoTracking().ToDictionaryAsync(a => a.Code, a => a.Id);
        var towerCoordinates = new Dictionary<string, (double Lon, double Lat)>(BaseTowerCoordinates);
        foreach (var seed in ExpandedTowerSeeds) towerCoordinates[seed.Code] = (seed.Lon, seed.Lat);
        var now = DateTime.UtcNow;
        var added = 0;

        void Add(CatalogEntityType type, CatalogSchemaVersion schema, string areaCode, string code, Geometry geom, object attrs)
        {
            if (!existingCodes.Add(code)) return;
            var areaId = areaIds[areaCode];
            var attrsJson = JsonSerializer.Serialize(attrs, JsonOptions);
            var head = new FeatureHead
            {
                Id = Guid.NewGuid(), TypeId = type.Id, SchemaId = schema.Id, AreaId = areaId, BusinessCode = code, State = "Active",
                Geom = geom, AttrsJson = attrsJson, Revision = revision, UpdatedAtUtc = now
            };
            db.FeatureHeads.Add(head);
            db.FeatureHistories.Add(new FeatureHistory
            {
                FeatureId = head.Id, TypeId = type.Id, SchemaId = schema.Id, AreaId = areaId, BusinessCode = code, State = "Active",
                Geom = geom, AttrsJson = attrsJson, ValidFromRevision = revision, ValidToRevision = null,
                Deleted = false, Operation = "Insert", ChangedAtUtc = now
            });
            added++;
        }

        foreach (var seed in ExpandedTowerSeeds)
            Add(tower, towerSchema, seed.Area, seed.Code, Point(seed.Lon, seed.Lat), new { height_m = seed.Height, material = seed.Material, voltage_kv = seed.Voltage });

        foreach (var seed in ExpandedLineSeeds)
        {
            var from = towerCoordinates[seed.From];
            var to = towerCoordinates[seed.To];
            Add(line, lineSchema, seed.Area, seed.Code, Line((from.Lon, from.Lat), (to.Lon, to.Lat)),
                new { voltage_kv = seed.Voltage, length_km = Math.Round(GeoLengthKm(from.Lon, from.Lat, to.Lon, to.Lat), 1), conductor = seed.Conductor });
        }

        foreach (var seed in ExpandedSubstationSeeds)
        {
            const double halfLon = 0.009, halfLat = 0.006;
            var ring = Polygon(
                (seed.Lon - halfLon, seed.Lat - halfLat), (seed.Lon + halfLon, seed.Lat - halfLat),
                (seed.Lon + halfLon, seed.Lat + halfLat), (seed.Lon - halfLon, seed.Lat + halfLat));
            Add(substation, substationSchema, seed.Area, seed.Code, ring, new { voltage_kv = seed.Voltage, capacity_mva = seed.Capacity, ownership = seed.Ownership });
        }

        foreach (var seed in ExpandedTransformerSeeds)
            Add(transformer, transformerSchema, seed.Area, seed.Code, Point(seed.Lon, seed.Lat), new { capacity_mva = seed.Capacity, voltage_kv = seed.Voltage, cooling = seed.Cooling });

        if (added > 0) await db.SaveChangesAsync();
        return added;
    }

    private static double GeoLengthKm(double lon1, double lat1, double lon2, double lat2)
    {
        var dLat = (lat2 - lat1) * Math.PI / 180;
        var dLon = (lon2 - lon1) * Math.PI / 180;
        var meanLat = (lat1 + lat2) * Math.PI / 360;
        var x = dLon * Math.Cos(meanLat);
        return Math.Sqrt(x * x + dLat * dLat) * 6371.0;
    }

    private static Point Point(double lon, double lat) => new(new Coordinate(lon, lat)) { SRID = 4326 };
    private static LineString Line(params (double Lon, double Lat)[] points) => new(points.Select(p => new Coordinate(p.Lon, p.Lat)).ToArray()) { SRID = 4326 };
    private static Polygon Polygon(params (double Lon, double Lat)[] ring)
    {
        var coords = ring.Select(p => new Coordinate(p.Lon, p.Lat)).ToList();
        coords.Add(new Coordinate(coords[0]));
        return new Polygon(new LinearRing(coords.ToArray())) { SRID = 4326 };
    }

    public static GeometryFactory GeometryFactory => Gf;
}
