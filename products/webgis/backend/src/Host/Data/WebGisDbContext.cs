using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace WebGis.Host.Data;

public sealed class WebGisDbContext(DbContextOptions<WebGisDbContext> options) : DbContext(options)
{
    public DbSet<CatalogEntityType> EntityTypes => Set<CatalogEntityType>();
    public DbSet<CatalogSchemaVersion> SchemaVersions => Set<CatalogSchemaVersion>();
    public DbSet<CatalogField> Fields => Set<CatalogField>();
    public DbSet<CatalogDomainValue> DomainValues => Set<CatalogDomainValue>();
    public DbSet<CatalogLayer> Layers => Set<CatalogLayer>();
    public DbSet<CatalogLayerGroup> LayerGroups => Set<CatalogLayerGroup>();
    public DbSet<Basemap> Basemaps => Set<Basemap>();
    public DbSet<CatalogArea> Areas => Set<CatalogArea>();
    public DbSet<FeatureHead> FeatureHeads => Set<FeatureHead>();
    public DbSet<FeatureHistory> FeatureHistories => Set<FeatureHistory>();
    public DbSet<ReferenceRevision> ReferenceRevisions => Set<ReferenceRevision>();
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<ChangeSet> ChangeSets => Set<ChangeSet>();
    public DbSet<Delta> Deltas => Set<Delta>();
    public DbSet<MapProfile> Profiles => Set<MapProfile>();
    public DbSet<FeatureTemplate> FeatureTemplates => Set<FeatureTemplate>();
    public DbSet<ReportDefinition> ReportDefinitions => Set<ReportDefinition>();
    public DbSet<DashboardCategory> DashboardCategories => Set<DashboardCategory>();
    public DbSet<DashboardItem> Dashboards => Set<DashboardItem>();
    public DbSet<DeviceRecord> Devices => Set<DeviceRecord>();
    public DbSet<NetworkDefinition> NetworkDefinitions => Set<NetworkDefinition>();
    public DbSet<NetworkMember> NetworkMembers => Set<NetworkMember>();
    public DbSet<NetworkFlowResult> NetworkFlowResults => Set<NetworkFlowResult>();
    public DbSet<NetworkBuildResult> NetworkBuildResults => Set<NetworkBuildResult>();
    public DbSet<WebGisOutboxEvent> OutboxEvents => Set<WebGisOutboxEvent>();
    public DbSet<BasemapSource> BasemapSources => Set<BasemapSource>();
    public DbSet<BasemapRevision> BasemapRevisions => Set<BasemapRevision>();
    public DbSet<BasemapDraft> BasemapDrafts => Set<BasemapDraft>();
    public DbSet<BasemapAudit> BasemapAudits => Set<BasemapAudit>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        b.HasPostgresExtension("postgis");

        b.Entity<CatalogEntityType>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Code).HasMaxLength(80).IsRequired();
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.Property(x => x.GeometryKind).HasMaxLength(24);
            e.Property(x => x.State).HasMaxLength(24);
            e.HasIndex(x => x.Code).IsUnique();
        });
        b.Entity<CatalogSchemaVersion>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasOne<CatalogEntityType>().WithMany().HasForeignKey(x => x.TypeId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.TypeId, x.Number }).IsUnique();
            e.Property(x => x.State).HasMaxLength(24);
        });
        b.Entity<CatalogField>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasOne<CatalogSchemaVersion>().WithMany().HasForeignKey(x => x.SchemaId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.StableKey).HasMaxLength(80).IsRequired();
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.Property(x => x.DataType).HasMaxLength(24);
            e.Property(x => x.Unit).HasMaxLength(60);
            e.Property(x => x.MinValue).HasPrecision(18, 4);
            e.Property(x => x.MaxValue).HasPrecision(18, 4);
            e.HasIndex(x => new { x.SchemaId, x.StableKey }).IsUnique();
        });
        b.Entity<CatalogDomainValue>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasOne<CatalogField>().WithMany().HasForeignKey(x => x.FieldId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Code).HasMaxLength(80).IsRequired();
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.HasIndex(x => new { x.FieldId, x.Code }).IsUnique();
        });
        b.Entity<CatalogLayerGroup>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Code).HasMaxLength(80).IsRequired();
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.HasIndex(x => x.Code).IsUnique();
            e.HasOne<CatalogLayerGroup>().WithMany().HasForeignKey(x => x.ParentGroupId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<CatalogLayer>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasOne<CatalogEntityType>().WithMany().HasForeignKey(x => x.TypeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CatalogLayerGroup>().WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.SetNull);
            e.Property(x => x.Code).HasMaxLength(80).IsRequired();
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.Property(x => x.StyleJson).HasColumnType("jsonb");
            e.HasIndex(x => x.Code).IsUnique();
        });
        b.Entity<Basemap>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Code).HasMaxLength(80).IsRequired();
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.Property(x => x.Kind).HasMaxLength(24);
            e.Property(x => x.Url).HasMaxLength(1000);
            e.Property(x => x.Projection).HasMaxLength(40);
            e.Property(x => x.Attribution).HasMaxLength(500);
            e.Property(x => x.Status).HasMaxLength(24);
            e.HasIndex(x => x.Code).IsUnique();
        });
        b.Entity<CatalogArea>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Code).HasMaxLength(60).IsRequired();
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.Property(x => x.ActivityCode).HasMaxLength(160).IsRequired();
            e.Property(x => x.Description).HasMaxLength(1000);
            e.HasIndex(x => x.Code).IsUnique();
            e.HasIndex(x => x.ActivityCode).IsUnique();
            e.HasOne<CatalogArea>().WithMany().HasForeignKey(x => x.ParentAreaId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<FeatureHead>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasOne<CatalogEntityType>().WithMany().HasForeignKey(x => x.TypeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CatalogArea>().WithMany().HasForeignKey(x => x.AreaId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.BusinessCode).HasMaxLength(120).IsRequired();
            e.Property(x => x.State).HasMaxLength(24);
            e.Property(x => x.AttrsJson).HasColumnType("jsonb");
            e.Property(x => x.Geom).HasColumnType("geometry (Geometry,4326)").IsRequired();
            e.HasIndex(x => new { x.TypeId, x.BusinessCode }).IsUnique().HasFilter("state = 'Active'");
            e.HasIndex(x => x.Geom).HasMethod("gist");
        });
        b.Entity<FeatureHistory>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).UseIdentityByDefaultColumn();
            e.Property(x => x.BusinessCode).HasMaxLength(120);
            e.HasOne<CatalogArea>().WithMany().HasForeignKey(x => x.AreaId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.State).HasMaxLength(24);
            e.Property(x => x.Operation).HasMaxLength(24);
            e.Property(x => x.AttrsJson).HasColumnType("jsonb");
            e.Property(x => x.Geom).HasColumnType("geometry (Geometry,4326)");
            e.HasIndex(x => new { x.FeatureId, x.ValidFromRevision });
            e.HasIndex(x => x.ValidToRevision);
        });
        b.Entity<ReferenceRevision>(e =>
        {
            e.HasKey(x => x.Id);
            e.ToTable(t => t.HasCheckConstraint("ck_reference_singleton", "id = 1"));
        });
        b.Entity<Branch>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(160).IsRequired();
            e.Property(x => x.State).HasMaxLength(24);
            e.HasIndex(x => new { x.OwnerId, x.State });
        });
        b.Entity<ChangeSet>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.State).HasMaxLength(24);
            e.HasIndex(x => x.RequestId).IsUnique();
        });
        b.Entity<Delta>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<ChangeSet>().WithMany().HasForeignKey(x => x.ChangeSetId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<CatalogArea>().WithMany().HasForeignKey(x => x.AreaId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Operation).HasMaxLength(24);
            e.Property(x => x.BusinessCode).HasMaxLength(120);
            e.Property(x => x.State).HasMaxLength(24);
            e.Property(x => x.AttrsJson).HasColumnType("jsonb");
            e.Property(x => x.Geom).HasColumnType("geometry (Geometry,4326)");
            e.HasIndex(x => new { x.BranchId, x.CreatedAtUtc });
        });
        b.Entity<MapProfile>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.ContentJson).HasColumnType("jsonb");
            e.HasIndex(x => x.OwnerId);
            e.HasIndex(x => x.OwnerId).IsUnique().HasFilter("is_default AND owner_id IS NOT NULL AND NOT is_system").HasDatabaseName("ux_profiles_one_default_per_owner");
        });
        b.Entity<ReportDefinition>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Code).HasMaxLength(80).IsRequired();
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.Property(x => x.Description).HasMaxLength(1000);
            e.HasIndex(x => x.Code).IsUnique();
        });
        b.Entity<FeatureTemplate>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasOne<CatalogEntityType>().WithMany().HasForeignKey(x => x.TypeId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.DefaultsJson).HasColumnType("jsonb");
            e.HasIndex(x => new { x.TypeId, x.Name }).IsUnique();
        });
        b.Entity<DashboardCategory>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Key).HasMaxLength(100).IsRequired();
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.HasIndex(x => x.Key).IsUnique();
        });
        b.Entity<DashboardItem>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasOne<DashboardCategory>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Key).HasMaxLength(100).IsRequired();
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.BiDashboardId).HasMaxLength(200).IsRequired();
            e.HasIndex(x => x.Key).IsUnique();
            e.HasIndex(x => x.BiDashboardId).IsUnique();
        });
        b.Entity<DeviceRecord>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(x => x.Username).HasMaxLength(150).IsRequired();
            e.Property(x => x.HardwareId).HasMaxLength(200).IsRequired();
            e.Property(x => x.CredentialHash).HasMaxLength(128).IsRequired();
            e.HasIndex(x => x.HardwareId).IsUnique();
        });
        b.Entity<NetworkDefinition>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Code).HasMaxLength(80).IsRequired();
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.HasIndex(x => x.Code).IsUnique();
        });
        b.Entity<NetworkMember>(e =>
        {
            e.HasKey(x => new { x.FeatureId, x.NetworkId });
            e.HasOne<NetworkDefinition>().WithMany().HasForeignKey(x => x.NetworkId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Role).HasMaxLength(16);
        });
        b.Entity<NetworkFlowResult>(e => e.HasKey(x => x.NetworkId));
        b.Entity<NetworkBuildResult>(e => e.HasKey(x => x.NetworkId));
        b.Entity<WebGisOutboxEvent>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.PayloadJson).HasColumnType("jsonb");
            e.HasIndex(x => new { x.Type, x.Revision });
        });

        b.Entity<BasemapSource>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.State).HasMaxLength(16).IsRequired();
            e.Property(x => x.RowVersion).IsConcurrencyToken();
            e.HasOne<BasemapRevision>()
                .WithMany()
                .HasForeignKey(x => new { x.Id, x.PublishedRevision })
                .HasPrincipalKey(r => new { r.SourceId, r.Revision })
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_basemap_source_published_revision");
            e.ToTable(t => t.HasCheckConstraint("ck_basemap_source_active_revision", "state <> 'active' OR published_revision IS NOT NULL"));
            e.HasIndex(x => x.State);
            e.HasIndex(x => new { x.State, x.PublishedRevision });
        });
        b.Entity<BasemapRevision>(e =>
        {
            e.HasKey(x => new { x.SourceId, x.Revision });
            e.HasOne<BasemapSource>().WithMany().HasForeignKey(x => x.SourceId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_basemap_revision_source");
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.Property(x => x.Protocol).HasMaxLength(16).IsRequired();
            e.Property(x => x.ConnectionKey).HasMaxLength(100).IsRequired();
            e.Property(x => x.ConnectionVersion).HasMaxLength(80).IsRequired();
            e.Property(x => x.ServiceKind).HasMaxLength(24).IsRequired();
            e.Property(x => x.Crs).HasMaxLength(32).IsRequired();
            e.Property(x => x.Extent).HasColumnType("double precision[]").IsRequired();
            e.Property(x => x.GridJson).HasColumnType("jsonb").IsRequired();
            e.Property(x => x.OptionsJson).HasColumnType("jsonb").IsRequired();
            e.Property(x => x.Attribution).HasMaxLength(500).IsRequired();
            e.Property(x => x.PolicyKey).HasMaxLength(100).IsRequired();
            e.Property(x => x.Fingerprint).HasMaxLength(64).IsRequired();
            e.HasIndex(x => x.ConnectionKey);
            e.HasIndex(x => x.Fingerprint);
            e.ToTable(t => t.HasCheckConstraint("ck_basemap_revision_extent", "array_length(extent, 1) = 4 AND extent[1] <= extent[3] AND extent[2] <= extent[4]"));
        });
        b.Entity<BasemapDraft>(e =>
        {
            e.HasKey(x => x.SourceId);
            e.HasOne<BasemapSource>().WithOne().HasForeignKey<BasemapDraft>(x => x.SourceId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_basemap_draft_source");
            e.HasOne<BasemapRevision>()
                .WithMany()
                .HasForeignKey(x => new { x.SourceId, x.ProposedRevision })
                .HasPrincipalKey(r => new { r.SourceId, r.Revision })
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("fk_basemap_draft_proposed_revision");
            e.Property(x => x.LastTestCode).HasMaxLength(80);
            e.Property(x => x.LastTestDetail).HasMaxLength(500);
        });
        b.Entity<BasemapAudit>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Operation).HasMaxLength(60).IsRequired();
            e.Property(x => x.Result).HasMaxLength(16).IsRequired();
            e.Property(x => x.Code).HasMaxLength(80);
            e.Property(x => x.Detail).HasMaxLength(500);
            e.Property(x => x.CorrelationId).HasMaxLength(120).IsRequired();
            e.HasIndex(x => new { x.SourceId, x.OccurredAtUtc });
            e.HasIndex(x => x.CorrelationId);
        });

        foreach (var entityType in b.Model.GetEntityTypes())
            foreach (var property in entityType.GetProperties())
                property.SetColumnName(ToSnakeCase(property.Name));
    }

    public static string ToSnakeCase(string value) =>
        Regex.Replace(value, "(?<!^)(?=[A-Z])", "_").ToLowerInvariant();
}
