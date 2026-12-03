using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MeshLink.Hub.Migrations
{
    /// <inheritdoc />
    public partial class AddDeviceConfiguration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AppliedConfigRevision",
                table: "Devices",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ConfigRevision",
                table: "Devices",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "ReportInterval",
                table: "Devices",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AppliedConfigRevision",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "ConfigRevision",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "ReportInterval",
                table: "Devices");
        }
    }
}
