using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRailDeviceLink : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Reason",
                schema: "be",
                table: "RailCaptureRuns",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CameraDeviceId",
                schema: "be",
                table: "CameraRails",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PositionXmm",
                schema: "be",
                table: "CameraRails",
                type: "numeric(8,2)",
                precision: 8,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PositionZmm",
                schema: "be",
                table: "CameraRails",
                type: "numeric(8,2)",
                precision: 8,
                scale: 2,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_CameraRails_CameraDeviceId",
                schema: "be",
                table: "CameraRails",
                column: "CameraDeviceId");

            migrationBuilder.AddForeignKey(
                name: "FK_CameraRails_Devices_CameraDeviceId",
                schema: "be",
                table: "CameraRails",
                column: "CameraDeviceId",
                principalSchema: "be",
                principalTable: "Devices",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CameraRails_Devices_CameraDeviceId",
                schema: "be",
                table: "CameraRails");

            migrationBuilder.DropIndex(
                name: "IX_CameraRails_CameraDeviceId",
                schema: "be",
                table: "CameraRails");

            migrationBuilder.DropColumn(
                name: "Reason",
                schema: "be",
                table: "RailCaptureRuns");

            migrationBuilder.DropColumn(
                name: "CameraDeviceId",
                schema: "be",
                table: "CameraRails");

            migrationBuilder.DropColumn(
                name: "PositionXmm",
                schema: "be",
                table: "CameraRails");

            migrationBuilder.DropColumn(
                name: "PositionZmm",
                schema: "be",
                table: "CameraRails");
        }
    }
}
