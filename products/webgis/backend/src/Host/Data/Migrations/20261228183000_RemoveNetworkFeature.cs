using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WebGis.Host.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemoveNetworkFeature : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Remove the network-analysis store from databases created by earlier versions.
            migrationBuilder.Sql("DROP SCHEMA IF EXISTS network CASCADE;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The removed feature is not restorable; the network schema must not be recreated.
        }
    }
}
