using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRailSpeedPercentAndHandMode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "MotorsReleased",
                schema: "be",
                table: "CameraRails",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "SpeedPercent",
                schema: "be",
                table: "CameraRails",
                type: "integer",
                nullable: false,
                defaultValue: 20);

            // 2026-11-30 22:50 (+07): đổi tốc độ mm/s cũ sang phần trăm, giữ nguyên tốc độ trục ngang (100 % = 200 mm/s).
            migrationBuilder.Sql(
                "UPDATE be.\"CameraRails\" SET \"SpeedPercent\" = LEAST(100, GREATEST(1, \"SpeedMmPerSec\" / 2));");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MotorsReleased",
                schema: "be",
                table: "CameraRails");

            migrationBuilder.DropColumn(
                name: "SpeedPercent",
                schema: "be",
                table: "CameraRails");
        }
    }
}
