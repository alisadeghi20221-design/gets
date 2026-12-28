using System.ComponentModel.DataAnnotations.Schema;
using NetTopologySuite.Geometries;

namespace WebGis.Host.Data;

[Table("entity_types", Schema = "catalog")]
public sealed class CatalogEntityType
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public string GeometryKind { get; set; } = "Point"; // Point | LineString | Polygon | None
    public string State { get; set; } = "Published";
    public Guid? CurrentSchemaId { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("schema_versions", Schema = "catalog")]
public sealed class CatalogSchemaVersion
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TypeId { get; set; }
    public int Number { get; set; }
    public string State { get; set; } = "Published";
    public DateTime PublishedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("fields", Schema = "catalog")]
public sealed class CatalogField
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SchemaId { get; set; }
    public string StableKey { get; set; } = "";
    public string Title { get; set; } = "";
    public string DataType { get; set; } = "string";
    public bool Required { get; set; }
    public string? Unit { get; set; }
    public decimal? MinValue { get; set; }
    public decimal? MaxValue { get; set; }
    public int SortOrder { get; set; }
}

[Table("domain_values", Schema = "catalog")]
public sealed class CatalogDomainValue
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FieldId { get; set; }
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public int SortOrder { get; set; }
    public bool Enabled { get; set; } = true;
}

[Table("layers", Schema = "catalog")]
public sealed class CatalogLayer
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TypeId { get; set; }
    public Guid? GroupId { get; set; }
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public bool IsVisible { get; set; } = true;
    public int SortOrder { get; set; }
    public int MinZoom { get; set; }
    public int MaxZoom { get; set; } = 24;
    public string StyleJson { get; set; } = "{}";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("layer_groups", Schema = "catalog")]
public sealed class CatalogLayerGroup
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? ParentGroupId { get; set; }
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public int SortOrder { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("basemaps", Schema = "catalog")]
public sealed class Basemap
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public string Kind { get; set; } = "grid"; // grid | xyz | wmts
    public string Url { get; set; } = "";
    public string Projection { get; set; } = "EPSG:3857";
    public string Attribution { get; set; } = "";
    public bool IsDefault { get; set; }
    public int MinZoom { get; set; }
    public int MaxZoom { get; set; } = 22;
    public int SortOrder { get; set; }
    public string Status { get; set; } = "Active";
}

[Table("areas", Schema = "catalog")]
public sealed class CatalogArea
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    /// <summary>UAMS activity code whose grant controls access to this امور and every equipment assigned to it.</summary>
    public string ActivityCode { get; set; } = "";
    public Guid? ParentAreaId { get; set; }
    public string Description { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("feature_head", Schema = "asset")]
public sealed class FeatureHead
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TypeId { get; set; }
    public Guid SchemaId { get; set; }
    public Guid? AreaId { get; set; }
    public string BusinessCode { get; set; } = "";
    public string State { get; set; } = "Active";
    public Geometry Geom { get; set; } = null!;
    public string AttrsJson { get; set; } = "{}";
    public long Revision { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("feature_history", Schema = "asset")]
public sealed class FeatureHistory
{
    public long Id { get; set; }
    public Guid FeatureId { get; set; }
    public Guid TypeId { get; set; }
    public Guid SchemaId { get; set; }
    public Guid? AreaId { get; set; }
    public string BusinessCode { get; set; } = "";
    public string State { get; set; } = "Active";
    public Geometry? Geom { get; set; }
    public string? AttrsJson { get; set; }
    public long ValidFromRevision { get; set; }
    public long? ValidToRevision { get; set; }
    public bool Deleted { get; set; }
    public string Operation { get; set; } = "Insert";
    public DateTime ChangedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("reference_revision", Schema = "versions")]
public sealed class ReferenceRevision
{
    public int Id { get; set; } = 1;
    public long CurrentRevision { get; set; } = 1;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("branch", Schema = "versions")]
public sealed class Branch
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OwnerId { get; set; }
    public string Name { get; set; } = "";
    public long BaseRevision { get; set; }
    public long Head { get; set; }
    public string State { get; set; } = "Open"; // Open | Posted | Abandoned
    public Guid? ReconcilePlanId { get; set; }
    public long? ReconcileTargetRevision { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("change_set", Schema = "versions")]
public sealed class ChangeSet
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid BranchId { get; set; }
    public Guid AuthorId { get; set; }
    public Guid RequestId { get; set; } = Guid.NewGuid();
    public string State { get; set; } = "Applied";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("delta", Schema = "versions")]
public sealed class Delta
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid BranchId { get; set; }
    public Guid ChangeSetId { get; set; }
    public string ObjectKind { get; set; } = "feature";
    public Guid ObjectId { get; set; }
    public string Operation { get; set; } = "Update"; // Insert | Update | Delete
    public string? BaseHash { get; set; }
    public Guid? TypeId { get; set; }
    public Guid? SchemaId { get; set; }
    public Guid? AreaId { get; set; }
    public string? BusinessCode { get; set; }
    public string? State { get; set; }
    public string? AttrsJson { get; set; }
    public Geometry? Geom { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("profiles", Schema = "operations")]
public sealed class MapProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? OwnerId { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public bool IsSystem { get; set; }
    public bool IsDefault { get; set; }
    public string ContentJson { get; set; } = "{}";
    public long Version { get; set; } = 1;
    public Guid? CreatedByUserId { get; set; }
    public Guid? UpdatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("feature_templates", Schema = "operations")]
public sealed class FeatureTemplate
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TypeId { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string DefaultsJson { get; set; } = "{}";
    public string? CompositeJson { get; set; }
    public bool IsActive { get; set; } = true;
    public Guid? CreatedByUserId { get; set; }
    public Guid? UpdatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("report_definitions", Schema = "operations")]
public sealed class ReportDefinition
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public int SortOrder { get; set; }
    public bool Enabled { get; set; } = true;
}

[Table("dashboard_categories", Schema = "operations")]
public sealed class DashboardCategory
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Key { get; set; } = "";
    public string Title { get; set; } = "";
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("dashboards", Schema = "operations")]
public sealed class DashboardItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CategoryId { get; set; }
    public string Key { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string BiDashboardId { get; set; } = "";
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public bool ShowTitle { get; set; }
    public bool ShowBorder { get; set; }
    public bool ShowNativeDateFilter { get; set; }
    public bool ShowManualDateFilter { get; set; }
    public int? RefreshSeconds { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("devices", Schema = "operations")]
public sealed class DeviceRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Username { get; set; } = "";
    public string HardwareId { get; set; } = "";
    public string CredentialHash { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("definitions", Schema = "network")]
public sealed class NetworkDefinition
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("members", Schema = "network")]
public sealed class NetworkMember
{
    public Guid FeatureId { get; set; }
    public Guid NetworkId { get; set; }
    public string Role { get; set; } = "None"; // Source | Sink | None (junction) | Edge
    public bool Enabled { get; set; } = true;
    public Guid? FromNodeFeatureId { get; set; }
    public Guid? ToNodeFeatureId { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

[Table("flow_results", Schema = "network")]
public sealed class NetworkFlowResult
{
    public Guid NetworkId { get; set; }
    public long ReferenceRevision { get; set; }
    public DateTime ComputedAtUtc { get; set; } = DateTime.UtcNow;
    public string DirectionsJson { get; set; } = "{}";
    public string? SourceFeatureIdsJson { get; set; }
}

[Table("build_results", Schema = "network")]
public sealed class NetworkBuildResult
{
    public Guid NetworkId { get; set; }
    public long ReferenceRevision { get; set; }
    public DateTime BuiltAtUtc { get; set; } = DateTime.UtcNow;
    public string GraphJson { get; set; } = "{}";
    public string SourceTypeIdsJson { get; set; } = "[]";
    public double SnapToleranceMeters { get; set; } = 150;
}

[Table("outbox_events", Schema = "integration")]
public sealed class WebGisOutboxEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Type { get; set; } = "";
    public long Revision { get; set; }
    public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;
    public string PayloadJson { get; set; } = "{}";
    public DateTime? PublishedAtUtc { get; set; }
}

// ---- Basemap Management Module (BASEMAP.md) --------------------------------

[Table("basemap_source", Schema = "basemap")]
public sealed class BasemapSource
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string State { get; set; } = "draft"; // draft | active | disabled | archived
    public long? PublishedRevision { get; set; }
    public long RowVersion { get; set; } = 1;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public Guid CreatedBy { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public Guid UpdatedBy { get; set; }
}

[Table("basemap_revision", Schema = "basemap")]
public sealed class BasemapRevision
{
    public Guid SourceId { get; set; }
    public long Revision { get; set; }
    public string Title { get; set; } = "";
    public int SortOrder { get; set; }
    public string Protocol { get; set; } = "xyz"; // xyz | wmts
    public string ConnectionKey { get; set; } = "";
    public string ConnectionVersion { get; set; } = "";
    public string ServiceKind { get; set; } = "organization"; // organization | operational
    public string Crs { get; set; } = "EPSG:3857";
    public double[] Extent { get; set; } = [];
    public string GridJson { get; set; } = "{}";
    public string OptionsJson { get; set; } = "{}";
    public string Attribution { get; set; } = "";
    public string PolicyKey { get; set; } = "standard";
    public bool AllowCache { get; set; } = true;
    public bool AllowPrint { get; set; } = true;
    public string Fingerprint { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public Guid CreatedBy { get; set; }
}

[Table("basemap_draft", Schema = "basemap")]
public sealed class BasemapDraft
{
    public Guid SourceId { get; set; }
    public long? ProposedRevision { get; set; }
    public string? LastTestFingerprint { get; set; }
    public string? LastTestConnectionVersion { get; set; }
    public DateTime? LastTestAtUtc { get; set; }
    public Guid? LastTestBy { get; set; }
    public bool? LastTestPassed { get; set; }
    public string? LastTestCode { get; set; }
    public string? LastTestDetail { get; set; }
    public string? LastPreviewFingerprint { get; set; }
    public DateTime? LastPreviewAtUtc { get; set; }
    public Guid? LastPreviewBy { get; set; }
}

[Table("basemap_audit", Schema = "basemap")]
public sealed class BasemapAudit
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;
    public Guid? ActorId { get; set; }
    public Guid? SourceId { get; set; }
    public long? Revision { get; set; }
    public string Operation { get; set; } = "";
    public string Result { get; set; } = "success"; // success | failure
    public string? Code { get; set; }
    public string? Detail { get; set; }
    public string CorrelationId { get; set; } = "";
}
