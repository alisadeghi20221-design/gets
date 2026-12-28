using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NetTopologySuite.Geometries;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace WebGis.Host.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "catalog");

            migrationBuilder.EnsureSchema(
                name: "versions");

            migrationBuilder.EnsureSchema(
                name: "operations");

            migrationBuilder.EnsureSchema(
                name: "network");

            migrationBuilder.EnsureSchema(
                name: "asset");

            migrationBuilder.EnsureSchema(
                name: "integration");

            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:postgis", ",,");

            migrationBuilder.CreateTable(
                name: "basemaps",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    kind = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    url = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    projection = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    attribution = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    is_default = table.Column<bool>(type: "boolean", nullable: false),
                    min_zoom = table.Column<int>(type: "integer", nullable: false),
                    max_zoom = table.Column<int>(type: "integer", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_basemaps", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "branch",
                schema: "versions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    base_revision = table.Column<long>(type: "bigint", nullable: false),
                    head = table.Column<long>(type: "bigint", nullable: false),
                    state = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    reconcile_plan_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reconcile_target_revision = table.Column<long>(type: "bigint", nullable: true),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_branch", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "dashboard_categories",
                schema: "operations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_dashboard_categories", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "definitions",
                schema: "network",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "text", nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_definitions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "devices",
                schema: "operations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    username = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    hardware_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    credential_hash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_devices", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "entity_types",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    geometry_kind = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    state = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    current_schema_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_entity_types", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "feature_history",
                schema: "asset",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    feature_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type_id = table.Column<Guid>(type: "uuid", nullable: false),
                    schema_id = table.Column<Guid>(type: "uuid", nullable: false),
                    business_code = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    state = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    geom = table.Column<Geometry>(type: "geometry (Geometry,4326)", nullable: true),
                    attrs_json = table.Column<string>(type: "jsonb", nullable: true),
                    valid_from_revision = table.Column<long>(type: "bigint", nullable: false),
                    valid_to_revision = table.Column<long>(type: "bigint", nullable: true),
                    deleted = table.Column<bool>(type: "boolean", nullable: false),
                    operation = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    changed_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_feature_history", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "flow_results",
                schema: "network",
                columns: table => new
                {
                    network_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reference_revision = table.Column<long>(type: "bigint", nullable: false),
                    computed_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    directions_json = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_flow_results", x => x.network_id);
                });

            migrationBuilder.CreateTable(
                name: "outbox_events",
                schema: "integration",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "text", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false),
                    occurred_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    payload_json = table.Column<string>(type: "jsonb", nullable: false),
                    published_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_outbox_events", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "profiles",
                schema: "operations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_id = table.Column<Guid>(type: "uuid", nullable: true),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    is_system = table.Column<bool>(type: "boolean", nullable: false),
                    is_default = table.Column<bool>(type: "boolean", nullable: false),
                    content_json = table.Column<string>(type: "jsonb", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_profiles", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "reference_revision",
                schema: "versions",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    current_revision = table.Column<long>(type: "bigint", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reference_revision", x => x.id);
                    table.CheckConstraint("ck_reference_singleton", "id = 1");
                });

            migrationBuilder.CreateTable(
                name: "report_definitions",
                schema: "operations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_report_definitions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "change_set",
                schema: "versions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    author_id = table.Column<Guid>(type: "uuid", nullable: false),
                    request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    state = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_change_set", x => x.id);
                    table.ForeignKey(
                        name: "FK_change_set_branch_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "versions",
                        principalTable: "branch",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "dashboards",
                schema: "operations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    bi_dashboard_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    show_title = table.Column<bool>(type: "boolean", nullable: false),
                    show_border = table.Column<bool>(type: "boolean", nullable: false),
                    show_native_date_filter = table.Column<bool>(type: "boolean", nullable: false),
                    show_manual_date_filter = table.Column<bool>(type: "boolean", nullable: false),
                    refresh_seconds = table.Column<int>(type: "integer", nullable: true),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_dashboards", x => x.id);
                    table.ForeignKey(
                        name: "FK_dashboards_dashboard_categories_category_id",
                        column: x => x.category_id,
                        principalSchema: "operations",
                        principalTable: "dashboard_categories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "members",
                schema: "network",
                columns: table => new
                {
                    feature_id = table.Column<Guid>(type: "uuid", nullable: false),
                    network_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    from_node_feature_id = table.Column<Guid>(type: "uuid", nullable: true),
                    to_node_feature_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_members", x => new { x.feature_id, x.network_id });
                    table.ForeignKey(
                        name: "FK_members_definitions_network_id",
                        column: x => x.network_id,
                        principalSchema: "network",
                        principalTable: "definitions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "feature_head",
                schema: "asset",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    type_id = table.Column<Guid>(type: "uuid", nullable: false),
                    schema_id = table.Column<Guid>(type: "uuid", nullable: false),
                    business_code = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    state = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    geom = table.Column<Geometry>(type: "geometry (Geometry,4326)", nullable: false),
                    attrs_json = table.Column<string>(type: "jsonb", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_feature_head", x => x.id);
                    table.ForeignKey(
                        name: "FK_feature_head_entity_types_type_id",
                        column: x => x.type_id,
                        principalSchema: "catalog",
                        principalTable: "entity_types",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "layers",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    type_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    is_visible = table.Column<bool>(type: "boolean", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    min_zoom = table.Column<int>(type: "integer", nullable: false),
                    max_zoom = table.Column<int>(type: "integer", nullable: false),
                    style_json = table.Column<string>(type: "jsonb", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_layers", x => x.id);
                    table.ForeignKey(
                        name: "FK_layers_entity_types_type_id",
                        column: x => x.type_id,
                        principalSchema: "catalog",
                        principalTable: "entity_types",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "schema_versions",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    type_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    state = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    published_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_schema_versions", x => x.id);
                    table.ForeignKey(
                        name: "FK_schema_versions_entity_types_type_id",
                        column: x => x.type_id,
                        principalSchema: "catalog",
                        principalTable: "entity_types",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "delta",
                schema: "versions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    change_set_id = table.Column<Guid>(type: "uuid", nullable: false),
                    object_kind = table.Column<string>(type: "text", nullable: false),
                    object_id = table.Column<Guid>(type: "uuid", nullable: false),
                    operation = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    base_hash = table.Column<string>(type: "text", nullable: true),
                    type_id = table.Column<Guid>(type: "uuid", nullable: true),
                    schema_id = table.Column<Guid>(type: "uuid", nullable: true),
                    business_code = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    state = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: true),
                    attrs_json = table.Column<string>(type: "jsonb", nullable: true),
                    geom = table.Column<Geometry>(type: "geometry (Geometry,4326)", nullable: true),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_delta", x => x.id);
                    table.ForeignKey(
                        name: "FK_delta_branch_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "versions",
                        principalTable: "branch",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_delta_change_set_change_set_id",
                        column: x => x.change_set_id,
                        principalSchema: "versions",
                        principalTable: "change_set",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "fields",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    schema_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stable_key = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    data_type = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    required = table.Column<bool>(type: "boolean", nullable: false),
                    unit = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    min_value = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    max_value = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    sort_order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_fields", x => x.id);
                    table.ForeignKey(
                        name: "FK_fields_schema_versions_schema_id",
                        column: x => x.schema_id,
                        principalSchema: "catalog",
                        principalTable: "schema_versions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "domain_values",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    field_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_domain_values", x => x.id);
                    table.ForeignKey(
                        name: "FK_domain_values_fields_field_id",
                        column: x => x.field_id,
                        principalSchema: "catalog",
                        principalTable: "fields",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_basemaps_code",
                schema: "catalog",
                table: "basemaps",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_branch_owner_id_state",
                schema: "versions",
                table: "branch",
                columns: new[] { "owner_id", "state" });

            migrationBuilder.CreateIndex(
                name: "IX_change_set_branch_id",
                schema: "versions",
                table: "change_set",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_change_set_request_id",
                schema: "versions",
                table: "change_set",
                column: "request_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_dashboard_categories_key",
                schema: "operations",
                table: "dashboard_categories",
                column: "key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_dashboards_bi_dashboard_id",
                schema: "operations",
                table: "dashboards",
                column: "bi_dashboard_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_dashboards_category_id",
                schema: "operations",
                table: "dashboards",
                column: "category_id");

            migrationBuilder.CreateIndex(
                name: "IX_dashboards_key",
                schema: "operations",
                table: "dashboards",
                column: "key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_definitions_code",
                schema: "network",
                table: "definitions",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_delta_branch_id_created_at_utc",
                schema: "versions",
                table: "delta",
                columns: new[] { "branch_id", "created_at_utc" });

            migrationBuilder.CreateIndex(
                name: "IX_delta_change_set_id",
                schema: "versions",
                table: "delta",
                column: "change_set_id");

            migrationBuilder.CreateIndex(
                name: "IX_devices_hardware_id",
                schema: "operations",
                table: "devices",
                column: "hardware_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_domain_values_field_id_code",
                schema: "catalog",
                table: "domain_values",
                columns: new[] { "field_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_entity_types_code",
                schema: "catalog",
                table: "entity_types",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_feature_head_geom",
                schema: "asset",
                table: "feature_head",
                column: "geom")
                .Annotation("Npgsql:IndexMethod", "gist");

            migrationBuilder.CreateIndex(
                name: "IX_feature_head_type_id_business_code",
                schema: "asset",
                table: "feature_head",
                columns: new[] { "type_id", "business_code" },
                unique: true,
                filter: "state = 'Active'");

            migrationBuilder.CreateIndex(
                name: "IX_feature_history_feature_id_valid_from_revision",
                schema: "asset",
                table: "feature_history",
                columns: new[] { "feature_id", "valid_from_revision" });

            migrationBuilder.CreateIndex(
                name: "IX_feature_history_valid_to_revision",
                schema: "asset",
                table: "feature_history",
                column: "valid_to_revision");

            migrationBuilder.CreateIndex(
                name: "IX_fields_schema_id_stable_key",
                schema: "catalog",
                table: "fields",
                columns: new[] { "schema_id", "stable_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_layers_code",
                schema: "catalog",
                table: "layers",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_layers_type_id",
                schema: "catalog",
                table: "layers",
                column: "type_id");

            migrationBuilder.CreateIndex(
                name: "IX_members_network_id",
                schema: "network",
                table: "members",
                column: "network_id");

            migrationBuilder.CreateIndex(
                name: "IX_outbox_events_type_revision",
                schema: "integration",
                table: "outbox_events",
                columns: new[] { "type", "revision" });

            migrationBuilder.CreateIndex(
                name: "ux_profiles_one_default_per_owner",
                schema: "operations",
                table: "profiles",
                column: "owner_id",
                unique: true,
                filter: "is_default AND owner_id IS NOT NULL AND NOT is_system");

            migrationBuilder.CreateIndex(
                name: "IX_report_definitions_code",
                schema: "operations",
                table: "report_definitions",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_schema_versions_type_id_number",
                schema: "catalog",
                table: "schema_versions",
                columns: new[] { "type_id", "number" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "basemaps",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "dashboards",
                schema: "operations");

            migrationBuilder.DropTable(
                name: "delta",
                schema: "versions");

            migrationBuilder.DropTable(
                name: "devices",
                schema: "operations");

            migrationBuilder.DropTable(
                name: "domain_values",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "feature_head",
                schema: "asset");

            migrationBuilder.DropTable(
                name: "feature_history",
                schema: "asset");

            migrationBuilder.DropTable(
                name: "flow_results",
                schema: "network");

            migrationBuilder.DropTable(
                name: "layers",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "members",
                schema: "network");

            migrationBuilder.DropTable(
                name: "outbox_events",
                schema: "integration");

            migrationBuilder.DropTable(
                name: "profiles",
                schema: "operations");

            migrationBuilder.DropTable(
                name: "reference_revision",
                schema: "versions");

            migrationBuilder.DropTable(
                name: "report_definitions",
                schema: "operations");

            migrationBuilder.DropTable(
                name: "dashboard_categories",
                schema: "operations");

            migrationBuilder.DropTable(
                name: "change_set",
                schema: "versions");

            migrationBuilder.DropTable(
                name: "fields",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "definitions",
                schema: "network");

            migrationBuilder.DropTable(
                name: "branch",
                schema: "versions");

            migrationBuilder.DropTable(
                name: "schema_versions",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "entity_types",
                schema: "catalog");
        }
    }
}
