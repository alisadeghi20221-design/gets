using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WebGis.Host.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddNetworkBuildGraph : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "build_results",
                schema: "network",
                columns: table => new
                {
                    network_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reference_revision = table.Column<long>(type: "bigint", nullable: false),
                    built_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    graph_json = table.Column<string>(type: "text", nullable: false),
                    source_type_ids_json = table.Column<string>(type: "text", nullable: false),
                    snap_tolerance_meters = table.Column<double>(type: "double precision", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_build_results", x => x.network_id);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "build_results",
                schema: "network");
        }
    }
}
