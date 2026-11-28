using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRailCaptureSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SettleMs",
                schema: "be",
                table: "CameraRails",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "SpeedMmPerSec",
                schema: "be",
                table: "CameraRails",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "UseIrLamp",
                schema: "be",
                table: "CameraRails",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SettleMs",
                schema: "be",
                table: "CameraRails");

            migrationBuilder.DropColumn(
                name: "SpeedMmPerSec",
                schema: "be",
                table: "CameraRails");

            migrationBuilder.DropColumn(
                name: "UseIrLamp",
                schema: "be",
                table: "CameraRails");
        }
    }
}
