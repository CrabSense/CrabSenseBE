using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RasEquipmentController : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ControllerDeviceId",
                schema: "be",
                table: "RasEquipment",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_RasEquipment_ControllerDeviceId",
                schema: "be",
                table: "RasEquipment",
                column: "ControllerDeviceId");

            migrationBuilder.AddForeignKey(
                name: "FK_RasEquipment_Devices_ControllerDeviceId",
                schema: "be",
                table: "RasEquipment",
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
                name: "FK_RasEquipment_Devices_ControllerDeviceId",
                schema: "be",
                table: "RasEquipment");

            migrationBuilder.DropIndex(
                name: "IX_RasEquipment_ControllerDeviceId",
                schema: "be",
                table: "RasEquipment");

            migrationBuilder.DropColumn(
                name: "ControllerDeviceId",
                schema: "be",
                table: "RasEquipment");
        }
    }
}
