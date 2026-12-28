using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WebGis.Host.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAreas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "area_id",
                schema: "asset",
                table: "feature_history",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "area_id",
                schema: "asset",
                table: "feature_head",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "area_id",
                schema: "versions",
                table: "delta",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "areas",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    activity_code = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    parent_area_id = table.Column<Guid>(type: "uuid", nullable: true),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_areas", x => x.id);
                    table.ForeignKey(
                        name: "FK_areas_areas_parent_area_id",
                        column: x => x.parent_area_id,
                        principalSchema: "catalog",
                        principalTable: "areas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_feature_history_area_id",
                schema: "asset",
                table: "feature_history",
                column: "area_id");

            migrationBuilder.CreateIndex(
                name: "IX_feature_head_area_id",
                schema: "asset",
                table: "feature_head",
                column: "area_id");

            migrationBuilder.CreateIndex(
                name: "IX_delta_area_id",
                schema: "versions",
                table: "delta",
                column: "area_id");

            migrationBuilder.CreateIndex(
                name: "IX_areas_activity_code",
                schema: "catalog",
                table: "areas",
                column: "activity_code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_areas_code",
                schema: "catalog",
                table: "areas",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_areas_parent_area_id",
                schema: "catalog",
                table: "areas",
                column: "parent_area_id");

            migrationBuilder.AddForeignKey(
                name: "FK_delta_areas_area_id",
                schema: "versions",
                table: "delta",
                column: "area_id",
                principalSchema: "catalog",
                principalTable: "areas",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_feature_head_areas_area_id",
                schema: "asset",
                table: "feature_head",
                column: "area_id",
                principalSchema: "catalog",
                principalTable: "areas",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_feature_history_areas_area_id",
                schema: "asset",
                table: "feature_history",
                column: "area_id",
                principalSchema: "catalog",
                principalTable: "areas",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_delta_areas_area_id",
                schema: "versions",
                table: "delta");

            migrationBuilder.DropForeignKey(
                name: "FK_feature_head_areas_area_id",
                schema: "asset",
                table: "feature_head");

            migrationBuilder.DropForeignKey(
                name: "FK_feature_history_areas_area_id",
                schema: "asset",
                table: "feature_history");

            migrationBuilder.DropTable(
                name: "areas",
                schema: "catalog");

            migrationBuilder.DropIndex(
                name: "IX_feature_history_area_id",
                schema: "asset",
                table: "feature_history");

            migrationBuilder.DropIndex(
                name: "IX_feature_head_area_id",
                schema: "asset",
                table: "feature_head");

            migrationBuilder.DropIndex(
                name: "IX_delta_area_id",
                schema: "versions",
                table: "delta");

            migrationBuilder.DropColumn(
                name: "area_id",
                schema: "asset",
                table: "feature_history");

            migrationBuilder.DropColumn(
                name: "area_id",
                schema: "asset",
                table: "feature_head");

            migrationBuilder.DropColumn(
                name: "area_id",
                schema: "versions",
                table: "delta");
        }
    }
}
