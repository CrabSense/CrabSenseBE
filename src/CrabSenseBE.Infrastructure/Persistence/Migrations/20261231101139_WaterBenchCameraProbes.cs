using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class WaterBenchCameraProbes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "CameraProbedAt",
                schema: "be",
                table: "Devices",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "WaterBenchCameraStationId",
                schema: "be",
                table: "Devices",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Devices_WaterBenchCameraStationId",
                schema: "be",
                table: "Devices",
                column: "WaterBenchCameraStationId");

            migrationBuilder.AddForeignKey(
                name: "FK_Devices_WaterBenchStations_WaterBenchCameraStationId",
                schema: "be",
                table: "Devices",
                column: "WaterBenchCameraStationId",
                principalSchema: "be",
                principalTable: "WaterBenchStations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Devices_WaterBenchStations_WaterBenchCameraStationId",
                schema: "be",
                table: "Devices");

            migrationBuilder.DropIndex(
                name: "IX_Devices_WaterBenchCameraStationId",
                schema: "be",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "CameraProbedAt",
                schema: "be",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "WaterBenchCameraStationId",
                schema: "be",
                table: "Devices");
        }
    }
}
