using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAreaInspectionDisposition : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AcceptedLiveQuantity",
                schema: "be",
                table: "CrabLotAreaInspections",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Disposition",
                schema: "be",
                table: "CrabLotAreaInspections",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DispositionAt",
                schema: "be",
                table: "CrabLotAreaInspections",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DispositionNotes",
                schema: "be",
                table: "CrabLotAreaInspections",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AcceptedLiveQuantity",
                schema: "be",
                table: "CrabLotAreaInspections");

            migrationBuilder.DropColumn(
                name: "Disposition",
                schema: "be",
                table: "CrabLotAreaInspections");

            migrationBuilder.DropColumn(
                name: "DispositionAt",
                schema: "be",
                table: "CrabLotAreaInspections");

            migrationBuilder.DropColumn(
                name: "DispositionNotes",
                schema: "be",
                table: "CrabLotAreaInspections");
        }
    }
}
