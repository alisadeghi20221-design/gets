using System; // Basemap Management Module
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WebGis.Host.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddBasemapManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "basemap");

            migrationBuilder.CreateTable(
                name: "basemap_audit",
                schema: "basemap",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    occurred_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: true),
                    source_id = table.Column<Guid>(type: "uuid", nullable: true),
                    revision = table.Column<long>(type: "bigint", nullable: true),
                    operation = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    result = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    code = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    detail = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    correlation_id = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_basemap_audit", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "basemap_draft",
                schema: "basemap",
                columns: table => new
                {
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    proposed_revision = table.Column<long>(type: "bigint", nullable: true),
                    last_test_fingerprint = table.Column<string>(type: "text", nullable: true),
                    last_test_connection_version = table.Column<string>(type: "text", nullable: true),
                    last_test_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    last_test_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_test_passed = table.Column<bool>(type: "boolean", nullable: true),
                    last_test_code = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    last_test_detail = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    last_preview_fingerprint = table.Column<string>(type: "text", nullable: true),
                    last_preview_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    last_preview_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_basemap_draft", x => x.source_id);
                });

            migrationBuilder.CreateTable(
                name: "basemap_revision",
                schema: "basemap",
                columns: table => new
                {
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    protocol = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    connection_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    connection_version = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    service_kind = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    crs = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    extent = table.Column<double[]>(type: "double precision[]", nullable: false),
                    grid_json = table.Column<string>(type: "jsonb", nullable: false),
                    options_json = table.Column<string>(type: "jsonb", nullable: false),
                    attribution = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    policy_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    allow_cache = table.Column<bool>(type: "boolean", nullable: false),
                    allow_print = table.Column<bool>(type: "boolean", nullable: false),
                    fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_basemap_revision", x => new { x.source_id, x.revision });
                    table.CheckConstraint("ck_basemap_revision_extent", "array_length(extent, 1) = 4 AND extent[1] <= extent[3] AND extent[2] <= extent[4]");
                });

            migrationBuilder.CreateTable(
                name: "basemap_source",
                schema: "basemap",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    published_revision = table.Column<long>(type: "bigint", nullable: true),
                    row_version = table.Column<long>(type: "bigint", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_basemap_source", x => x.id);
                    table.CheckConstraint("ck_basemap_source_active_revision", "state <> 'active' OR published_revision IS NOT NULL");
                    table.ForeignKey(
                        name: "fk_basemap_source_published_revision",
                        columns: x => new { x.id, x.published_revision },
                        principalSchema: "basemap",
                        principalTable: "basemap_revision",
                        principalColumns: new[] { "source_id", "revision" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_basemap_audit_correlation_id",
                schema: "basemap",
                table: "basemap_audit",
                column: "correlation_id");

            migrationBuilder.CreateIndex(
                name: "IX_basemap_audit_source_id_occurred_at_utc",
                schema: "basemap",
                table: "basemap_audit",
                columns: new[] { "source_id", "occurred_at_utc" });

            migrationBuilder.CreateIndex(
                name: "IX_basemap_draft_source_id_proposed_revision",
                schema: "basemap",
                table: "basemap_draft",
                columns: new[] { "source_id", "proposed_revision" });

            migrationBuilder.CreateIndex(
                name: "IX_basemap_revision_connection_key",
                schema: "basemap",
                table: "basemap_revision",
                column: "connection_key");

            migrationBuilder.CreateIndex(
                name: "IX_basemap_revision_fingerprint",
                schema: "basemap",
                table: "basemap_revision",
                column: "fingerprint");

            migrationBuilder.CreateIndex(
                name: "IX_basemap_source_id_published_revision",
                schema: "basemap",
                table: "basemap_source",
                columns: new[] { "id", "published_revision" });

            migrationBuilder.CreateIndex(
                name: "IX_basemap_source_state",
                schema: "basemap",
                table: "basemap_source",
                column: "state");

            migrationBuilder.CreateIndex(
                name: "IX_basemap_source_state_published_revision",
                schema: "basemap",
                table: "basemap_source",
                columns: new[] { "state", "published_revision" });

            migrationBuilder.AddForeignKey(
                name: "fk_basemap_draft_proposed_revision",
                schema: "basemap",
                table: "basemap_draft",
                columns: new[] { "source_id", "proposed_revision" },
                principalSchema: "basemap",
                principalTable: "basemap_revision",
                principalColumns: new[] { "source_id", "revision" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_basemap_draft_source",
                schema: "basemap",
                table: "basemap_draft",
                column: "source_id",
                principalSchema: "basemap",
                principalTable: "basemap_source",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_basemap_revision_source",
                schema: "basemap",
                table: "basemap_revision",
                column: "source_id",
                principalSchema: "basemap",
                principalTable: "basemap_source",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_basemap_source_published_revision",
                schema: "basemap",
                table: "basemap_source");

            migrationBuilder.DropTable(
                name: "basemap_audit",
                schema: "basemap");

            migrationBuilder.DropTable(
                name: "basemap_draft",
                schema: "basemap");

            migrationBuilder.DropTable(
                name: "basemap_revision",
                schema: "basemap");

            migrationBuilder.DropTable(
                name: "basemap_source",
                schema: "basemap");
        }
    }
}
