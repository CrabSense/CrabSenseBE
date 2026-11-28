using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRailSchedulesAndRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RailCaptureRuns",
                schema: "be",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CameraRailId = table.Column<Guid>(type: "uuid", nullable: false),
                    BoxId = table.Column<Guid>(type: "uuid", nullable: true),
                    Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Phase = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    Gap = table.Column<bool>(type: "boolean", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FinishedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    MediaAssetId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RailCaptureRuns", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RailCaptureRuns_Boxes_BoxId",
                        column: x => x.BoxId,
                        principalSchema: "be",
                        principalTable: "Boxes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RailCaptureRuns_CameraRails_CameraRailId",
                        column: x => x.CameraRailId,
                        principalSchema: "be",
                        principalTable: "CameraRails",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_RailCaptureRuns_MediaAssets_MediaAssetId",
                        column: x => x.MediaAssetId,
                        principalSchema: "be",
                        principalTable: "MediaAssets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RailCaptureSchedules",
                schema: "be",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CameraRailId = table.Column<Guid>(type: "uuid", nullable: false),
                    MinuteOfDay = table.Column<int>(type: "integer", nullable: false),
                    Days = table.Column<string>(type: "character varying(7)", maxLength: 7, nullable: false),
                    Enabled = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RailCaptureSchedules", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RailCaptureSchedules_CameraRails_CameraRailId",
                        column: x => x.CameraRailId,
                        principalSchema: "be",
                        principalTable: "CameraRails",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RailCaptureRuns_BoxId",
                schema: "be",
                table: "RailCaptureRuns",
                column: "BoxId");

            migrationBuilder.CreateIndex(
                name: "IX_RailCaptureRuns_CameraRailId_FinishedAt",
                schema: "be",
                table: "RailCaptureRuns",
                columns: new[] { "CameraRailId", "FinishedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_RailCaptureRuns_MediaAssetId",
                schema: "be",
                table: "RailCaptureRuns",
                column: "MediaAssetId");

            migrationBuilder.CreateIndex(
                name: "IX_RailCaptureSchedules_CameraRailId",
                schema: "be",
                table: "RailCaptureSchedules",
                column: "CameraRailId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RailCaptureRuns",
                schema: "be");

            migrationBuilder.DropTable(
                name: "RailCaptureSchedules",
                schema: "be");
        }
    }
}
