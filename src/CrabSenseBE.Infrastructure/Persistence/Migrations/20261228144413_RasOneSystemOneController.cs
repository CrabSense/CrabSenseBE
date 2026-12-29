using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RasOneSystemOneController : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_WaterSystems_FarmingAreaId",
                schema: "be",
                table: "WaterSystems");

            migrationBuilder.AddColumn<Guid>(
                name: "ControllerDeviceId",
                schema: "be",
                table: "WaterSystems",
                type: "uuid",
                nullable: true);

            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (
                        SELECT 1 FROM be."WaterSystems"
                        WHERE "Type" = 'RAS' AND "FarmingAreaId" IS NOT NULL
                        GROUP BY "FarmingAreaId" HAVING COUNT(*) > 1
                    ) THEN
                        RAISE EXCEPTION 'A farming area already has multiple RAS systems; resolve duplicates before migration';
                    END IF;
                    IF EXISTS (
                        SELECT 1 FROM be."RasComponents" c
                        JOIN be."RasEquipment" e ON e."RasComponentId" = c."Id"
                        JOIN be."WaterSystems" w ON w."Id" = c."WaterSystemId"
                        WHERE w."Type" = 'RAS' AND e."ControllerDeviceId" IS NOT NULL
                        GROUP BY w."Id" HAVING COUNT(DISTINCT e."ControllerDeviceId") > 1
                    ) THEN
                        RAISE EXCEPTION 'A RAS system has multiple linked controllers; resolve wiring before migration';
                    END IF;
                    IF EXISTS (
                        SELECT 1 FROM be."RasComponents" c
                        JOIN be."RasEquipment" e ON e."RasComponentId" = c."Id"
                        JOIN be."WaterSystems" w ON w."Id" = c."WaterSystemId"
                        WHERE w."Type" = 'RAS' AND e."ControllerDeviceId" IS NOT NULL
                        GROUP BY e."ControllerDeviceId" HAVING COUNT(DISTINCT w."Id") > 1
                    ) THEN
                        RAISE EXCEPTION 'A controller is linked to multiple RAS systems; resolve wiring before migration';
                    END IF;
                END $$;
                UPDATE be."WaterSystems" w SET "ControllerDeviceId" = linked."ControllerDeviceId"
                FROM (
                    SELECT DISTINCT ON (c."WaterSystemId") c."WaterSystemId", e."ControllerDeviceId"
                    FROM be."RasComponents" c
                    JOIN be."RasEquipment" e ON e."RasComponentId" = c."Id"
                    WHERE e."ControllerDeviceId" IS NOT NULL
                    ORDER BY c."WaterSystemId", e."ControllerDeviceId"
                ) linked
                WHERE w."Id" = linked."WaterSystemId" AND w."Type" = 'RAS';
                """);

            migrationBuilder.CreateIndex(
                name: "IX_WaterSystems_ControllerDeviceId",
                schema: "be",
                table: "WaterSystems",
                column: "ControllerDeviceId",
                unique: true,
                filter: "\"ControllerDeviceId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_WaterSystems_FarmingAreaId",
                schema: "be",
                table: "WaterSystems",
                column: "FarmingAreaId",
                unique: true,
                filter: "\"FarmingAreaId\" IS NOT NULL AND \"Type\" = 'RAS'");

            migrationBuilder.AddForeignKey(
                name: "FK_WaterSystems_Devices_ControllerDeviceId",
                schema: "be",
                table: "WaterSystems",
                column: "ControllerDeviceId",
                principalSchema: "be",
                principalTable: "Devices",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_WaterSystems_Devices_ControllerDeviceId",
                schema: "be",
                table: "WaterSystems");

            migrationBuilder.DropIndex(
                name: "IX_WaterSystems_ControllerDeviceId",
                schema: "be",
                table: "WaterSystems");

            migrationBuilder.DropIndex(
                name: "IX_WaterSystems_FarmingAreaId",
                schema: "be",
                table: "WaterSystems");

            migrationBuilder.DropColumn(
                name: "ControllerDeviceId",
                schema: "be",
                table: "WaterSystems");

            migrationBuilder.CreateIndex(
                name: "IX_WaterSystems_FarmingAreaId",
                schema: "be",
                table: "WaterSystems",
                column: "FarmingAreaId");
        }
    }
}
