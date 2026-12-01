using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRailEnabledAndAreaCode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CameraRails_Code",
                schema: "be",
                table: "CameraRails");

            migrationBuilder.DropIndex(
                name: "IX_CameraRails_FarmingAreaId",
                schema: "be",
                table: "CameraRails");

            migrationBuilder.AddColumn<bool>(
                name: "IsEnabled",
                schema: "be",
                table: "CameraRails",
                type: "boolean",
                nullable: false,
                // 2026-11-30 23:40 (+07): khung đã đăng ký trước đây vẫn được dùng.
                defaultValue: true);

            migrationBuilder.CreateIndex(
                name: "IX_CameraRails_FarmingAreaId_Code",
                schema: "be",
                table: "CameraRails",
                columns: new[] { "FarmingAreaId", "Code" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CameraRails_FarmingAreaId_Code",
                schema: "be",
                table: "CameraRails");

            migrationBuilder.DropColumn(
                name: "IsEnabled",
                schema: "be",
                table: "CameraRails");

            migrationBuilder.CreateIndex(
                name: "IX_CameraRails_Code",
                schema: "be",
                table: "CameraRails",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CameraRails_FarmingAreaId",
                schema: "be",
                table: "CameraRails",
                column: "FarmingAreaId");
        }
    }
}
