using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRailRetryJogLease : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CaptureRetries",
                schema: "be",
                table: "CameraRails",
                type: "integer",
                nullable: false,
                defaultValue: 2);

            migrationBuilder.AddColumn<DateTime>(
                name: "CurrentLeasedAt",
                schema: "be",
                table: "CameraRails",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "JogAxis",
                schema: "be",
                table: "CameraRails",
                type: "character varying(1)",
                maxLength: 1,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "JogDistanceMm",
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
                name: "CaptureRetries",
                schema: "be",
                table: "CameraRails");

            migrationBuilder.DropColumn(
                name: "CurrentLeasedAt",
                schema: "be",
                table: "CameraRails");

            migrationBuilder.DropColumn(
                name: "JogAxis",
                schema: "be",
                table: "CameraRails");

            migrationBuilder.DropColumn(
                name: "JogDistanceMm",
                schema: "be",
                table: "CameraRails");
        }
    }
}
