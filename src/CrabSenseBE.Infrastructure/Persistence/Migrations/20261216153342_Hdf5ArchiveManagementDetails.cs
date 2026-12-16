using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Hdf5ArchiveManagementDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SourceMask",
                schema: "be",
                table: "KioskHdf5Files",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SourceScanAttemptedAt",
                schema: "be",
                table: "KioskHdf5Files",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "FailedVersion",
                schema: "be",
                table: "KioskArchivePolicies",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastApplyError",
                schema: "be",
                table: "KioskArchivePolicies",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastApplyErrorAt",
                schema: "be",
                table: "KioskArchivePolicies",
                type: "timestamp with time zone",
                nullable: true);

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SourceMask",
                schema: "be",
                table: "KioskHdf5Files");

            migrationBuilder.DropColumn(
                name: "SourceScanAttemptedAt",
                schema: "be",
                table: "KioskHdf5Files");

            migrationBuilder.DropColumn(
                name: "FailedVersion",
                schema: "be",
                table: "KioskArchivePolicies");

            migrationBuilder.DropColumn(
                name: "LastApplyError",
                schema: "be",
                table: "KioskArchivePolicies");

            migrationBuilder.DropColumn(
                name: "LastApplyErrorAt",
                schema: "be",
                table: "KioskArchivePolicies");

        }
    }
}
