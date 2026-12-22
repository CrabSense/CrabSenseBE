using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SimulationCameraRails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CalibrationStatus",
                schema: "be",
                table: "CameraRails",
                type: "character varying(24)",
                maxLength: 24,
                nullable: false,
                defaultValue: "Unverified");

            migrationBuilder.AddColumn<decimal>(
                name: "OffsetXmm",
                schema: "be",
                table: "CameraRails",
                type: "numeric(8,2)",
                precision: 8,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "OffsetYmm",
                schema: "be",
                table: "CameraRails",
                type: "numeric(8,2)",
                precision: 8,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "OffsetZmm",
                schema: "be",
                table: "CameraRails",
                type: "numeric(8,2)",
                precision: 8,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "OperationMode",
                schema: "be",
                table: "CameraRails",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Hardware");

            migrationBuilder.AddCheckConstraint(
                name: "CK_CameraRails_Mode",
                schema: "be",
                table: "CameraRails",
                sql: "(\"OperationMode\" = 'Hardware' OR (\"OperationMode\" = 'Simulation' AND \"FarmingRowId\" IS NOT NULL AND \"ControllerDeviceId\" IS NULL AND \"CameraDeviceId\" IS NULL AND \"KioskId\" IS NULL))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_CameraRails_Mode",
                schema: "be",
                table: "CameraRails");

            migrationBuilder.DropColumn(
                name: "CalibrationStatus",
                schema: "be",
                table: "CameraRails");

            migrationBuilder.DropColumn(
                name: "OffsetXmm",
                schema: "be",
                table: "CameraRails");

            migrationBuilder.DropColumn(
                name: "OffsetYmm",
                schema: "be",
                table: "CameraRails");

            migrationBuilder.DropColumn(
                name: "OffsetZmm",
                schema: "be",
                table: "CameraRails");

            migrationBuilder.DropColumn(
                name: "OperationMode",
                schema: "be",
                table: "CameraRails");
        }
    }
}
