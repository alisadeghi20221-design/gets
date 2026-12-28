using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WebGis.Host.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddLayerGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "group_id",
                schema: "catalog",
                table: "layers",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "layer_groups",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    parent_group_id = table.Column<Guid>(type: "uuid", nullable: true),
                    code = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_layer_groups", x => x.id);
                    table.ForeignKey(
                        name: "FK_layer_groups_layer_groups_parent_group_id",
                        column: x => x.parent_group_id,
                        principalSchema: "catalog",
                        principalTable: "layer_groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_layers_group_id",
                schema: "catalog",
                table: "layers",
                column: "group_id");

            migrationBuilder.CreateIndex(
                name: "IX_layer_groups_code",
                schema: "catalog",
                table: "layer_groups",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_layer_groups_parent_group_id",
                schema: "catalog",
                table: "layer_groups",
                column: "parent_group_id");

            migrationBuilder.AddForeignKey(
                name: "FK_layers_layer_groups_group_id",
                schema: "catalog",
                table: "layers",
                column: "group_id",
                principalSchema: "catalog",
                principalTable: "layer_groups",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_layers_layer_groups_group_id",
                schema: "catalog",
                table: "layers");

            migrationBuilder.DropTable(
                name: "layer_groups",
                schema: "catalog");

            migrationBuilder.DropIndex(
                name: "IX_layers_group_id",
                schema: "catalog",
                table: "layers");

            migrationBuilder.DropColumn(
                name: "group_id",
                schema: "catalog",
                table: "layers");
        }
    }
}
