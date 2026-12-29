using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WebGis.Host.Data.Migrations
{
    [DbContext(typeof(WebGisDbContext))]
    [Migration("20261229120000_AddBasemapCacheSettings")]
    public partial class AddBasemapCacheSettings : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "basemap_setting",
                schema: "basemap",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    ttl_seconds = table.Column<int>(type: "integer", nullable: false),
                    max_bytes = table.Column<long>(type: "bigint", nullable: false),
                    row_version = table.Column<long>(type: "bigint", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_basemap_setting", x => x.id);
                    table.CheckConstraint("ck_basemap_setting_singleton", "id = 1");
                });
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "basemap_setting", schema: "basemap");
        }
    }
}
