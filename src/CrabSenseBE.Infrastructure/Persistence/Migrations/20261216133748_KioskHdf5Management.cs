using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class KioskHdf5Management : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "KioskArchivePolicies",
                schema: "be",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Enabled = table.Column<bool>(type: "boolean", nullable: false),
                    IncludeSensors = table.Column<bool>(type: "boolean", nullable: false),
                    IncludeUps = table.Column<bool>(type: "boolean", nullable: false),
                    IncludeWaterBench = table.Column<bool>(type: "boolean", nullable: false),
                    IntervalMinutes = table.Column<int>(type: "integer", nullable: false),
                    MaxFileMiB = table.Column<int>(type: "integer", nullable: false),
                    KeepLocalDays = table.Column<int>(type: "integer", nullable: false),
                    Version = table.Column<Guid>(type: "uuid", nullable: false),
                    AppliedVersion = table.Column<Guid>(type: "uuid", nullable: true),
                    AppliedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RequestedSealId = table.Column<Guid>(type: "uuid", nullable: true),
                    PendingFiles = table.Column<int>(type: "integer", nullable: true),
                    QueuedSamples = table.Column<long>(type: "bigint", nullable: true),
                    LocalFreeBytes = table.Column<long>(type: "bigint", nullable: true),
                    OldestSampleAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastUploadAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastReportAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KioskArchivePolicies", x => x.Id);
                    table.ForeignKey(
                        name: "FK_KioskArchivePolicies_FarmKiosks_Id",
                        column: x => x.Id,
                        principalSchema: "be",
                        principalTable: "FarmKiosks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "KioskHdf5Files",
                schema: "be",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FileId = table.Column<Guid>(type: "uuid", nullable: false),
                    KioskId = table.Column<Guid>(type: "uuid", nullable: false),
                    FarmingAreaId = table.Column<Guid>(type: "uuid", nullable: false),
                    KioskCode = table.Column<string>(type: "text", nullable: false),
                    ObjectName = table.Column<string>(type: "text", nullable: false),
                    Sha256 = table.Column<string>(type: "text", nullable: false),
                    FileSizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    FromUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ToUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    SampleCount = table.Column<int>(type: "integer", nullable: false),
                    DriveStorageKey = table.Column<string>(type: "text", nullable: true),
                    BackupAttemptedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    BackedUpAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    BackupFailed = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KioskHdf5Files", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_KioskHdf5Files_FarmingAreaId_FromUtc",
                schema: "be",
                table: "KioskHdf5Files",
                columns: new[] { "FarmingAreaId", "FromUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_KioskHdf5Files_KioskId_FileId",
                schema: "be",
                table: "KioskHdf5Files",
                columns: new[] { "KioskId", "FileId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "KioskArchivePolicies",
                schema: "be");

            migrationBuilder.DropTable(
                name: "KioskHdf5Files",
                schema: "be");

        }
    }
}
