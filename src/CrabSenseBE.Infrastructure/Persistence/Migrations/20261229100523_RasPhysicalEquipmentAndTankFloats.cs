using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RasPhysicalEquipmentAndTankFloats : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ControlConfigVersion",
                schema: "be",
                table: "RasEquipment",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ControlPortId",
                schema: "be",
                table: "RasEquipment",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "BottomFloatPortId",
                schema: "be",
                table: "RasComponents",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FloatConfigVersion",
                schema: "be",
                table: "RasComponents",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "TopFloatPortId",
                schema: "be",
                table: "RasComponents",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_RasEquipment_ControlPortId",
                schema: "be",
                table: "RasEquipment",
                column: "ControlPortId",
                unique: true,
                filter: "\"ControlPortId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_RasComponents_BottomFloatPortId",
                schema: "be",
                table: "RasComponents",
                column: "BottomFloatPortId");

            migrationBuilder.CreateIndex(
                name: "IX_RasComponents_TopFloatPortId",
                schema: "be",
                table: "RasComponents",
                column: "TopFloatPortId");

            migrationBuilder.AddForeignKey(
                name: "FK_RasComponents_ControllerPorts_BottomFloatPortId",
                schema: "be",
                table: "RasComponents",
                column: "BottomFloatPortId",
                principalSchema: "be",
                principalTable: "ControllerPorts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_RasComponents_ControllerPorts_TopFloatPortId",
                schema: "be",
                table: "RasComponents",
                column: "TopFloatPortId",
                principalSchema: "be",
                principalTable: "ControllerPorts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_RasEquipment_ControllerPorts_ControlPortId",
                schema: "be",
                table: "RasEquipment",
                column: "ControlPortId",
                principalSchema: "be",
                principalTable: "ControllerPorts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_RasComponents_ControllerPorts_BottomFloatPortId",
                schema: "be",
                table: "RasComponents");

            migrationBuilder.DropForeignKey(
                name: "FK_RasComponents_ControllerPorts_TopFloatPortId",
                schema: "be",
                table: "RasComponents");

            migrationBuilder.DropForeignKey(
                name: "FK_RasEquipment_ControllerPorts_ControlPortId",
                schema: "be",
                table: "RasEquipment");

            migrationBuilder.DropIndex(
                name: "IX_RasEquipment_ControlPortId",
                schema: "be",
                table: "RasEquipment");

            migrationBuilder.DropIndex(
                name: "IX_RasComponents_BottomFloatPortId",
                schema: "be",
                table: "RasComponents");

            migrationBuilder.DropIndex(
                name: "IX_RasComponents_TopFloatPortId",
                schema: "be",
                table: "RasComponents");

            migrationBuilder.DropColumn(
                name: "ControlConfigVersion",
                schema: "be",
                table: "RasEquipment");

            migrationBuilder.DropColumn(
                name: "ControlPortId",
                schema: "be",
                table: "RasEquipment");

            migrationBuilder.DropColumn(
                name: "BottomFloatPortId",
                schema: "be",
                table: "RasComponents");

            migrationBuilder.DropColumn(
                name: "FloatConfigVersion",
                schema: "be",
                table: "RasComponents");

            migrationBuilder.DropColumn(
                name: "TopFloatPortId",
                schema: "be",
                table: "RasComponents");
        }
    }
}
