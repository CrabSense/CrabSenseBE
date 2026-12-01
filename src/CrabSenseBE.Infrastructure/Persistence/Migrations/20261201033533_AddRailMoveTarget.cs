using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

// 2026-12-01 10:35 (+07): thêm cột điểm đến của lệnh đưa camera tới điểm.
namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRailMoveTarget : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "TargetXmm",
                schema: "be",
                table: "CameraRails",
                type: "numeric(8,2)",
                precision: 8,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TargetZmm",
                schema: "be",
                table: "CameraRails",
                type: "numeric(8,2)",
                precision: 8,
                scale: 2,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "TargetXmm",
                schema: "be",
                table: "CameraRails");

            migrationBuilder.DropColumn(
                name: "TargetZmm",
                schema: "be",
                table: "CameraRails");
        }
    }
}
