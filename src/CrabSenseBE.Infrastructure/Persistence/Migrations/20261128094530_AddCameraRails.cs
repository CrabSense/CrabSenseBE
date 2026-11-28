using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCameraRails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CameraRails",
                schema: "be",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FarmingAreaId = table.Column<Guid>(type: "uuid", nullable: false),
                    FarmingRowId = table.Column<Guid>(type: "uuid", nullable: true),
                    ControllerDeviceId = table.Column<Guid>(type: "uuid", nullable: false),
                    KioskId = table.Column<Guid>(type: "uuid", nullable: true),
                    Code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    TierCount = table.Column<int>(type: "integer", nullable: false),
                    ColumnCount = table.Column<int>(type: "integer", nullable: false),
                    IsHomed = table.Column<bool>(type: "boolean", nullable: false),
                    InError = table.Column<bool>(type: "boolean", nullable: false),
                    SchedulePaused = table.Column<bool>(type: "boolean", nullable: false),
                    MaxXmm = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: false),
                    MaxZmm = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: false),
                    CurrentKind = table.Column<string>(type: "text", nullable: true),
                    CurrentBoxId = table.Column<Guid>(type: "uuid", nullable: true),
                    CurrentPhase = table.Column<string>(type: "text", nullable: true),
                    CurrentAttempts = table.Column<int>(type: "integer", nullable: false),
                    CurrentGap = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CameraRails", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CameraRails_Devices_ControllerDeviceId",
                        column: x => x.ControllerDeviceId,
                        principalSchema: "be",
                        principalTable: "Devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CameraRails_FarmKiosks_KioskId",
                        column: x => x.KioskId,
                        principalSchema: "be",
                        principalTable: "FarmKiosks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CameraRails_FarmingAreas_FarmingAreaId",
                        column: x => x.FarmingAreaId,
                        principalSchema: "be",
                        principalTable: "FarmingAreas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CameraRails_FarmingRows_FarmingRowId",
                        column: x => x.FarmingRowId,
                        principalSchema: "be",
                        principalTable: "FarmingRows",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RailBoxSlots",
                schema: "be",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CameraRailId = table.Column<Guid>(type: "uuid", nullable: false),
                    BoxId = table.Column<Guid>(type: "uuid", nullable: false),
                    Tier = table.Column<int>(type: "integer", nullable: false),
                    Column = table.Column<int>(type: "integer", nullable: false),
                    Enabled = table.Column<bool>(type: "boolean", nullable: false),
                    Paused = table.Column<bool>(type: "boolean", nullable: false),
                    PauseReason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    StopXmm = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: true),
                    StopZmm = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: true),
                    StopStatus = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RailBoxSlots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RailBoxSlots_Boxes_BoxId",
                        column: x => x.BoxId,
                        principalSchema: "be",
                        principalTable: "Boxes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RailBoxSlots_CameraRails_CameraRailId",
                        column: x => x.CameraRailId,
                        principalSchema: "be",
                        principalTable: "CameraRails",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RailCaptureRequests",
                schema: "be",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CameraRailId = table.Column<Guid>(type: "uuid", nullable: false),
                    BoxId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RailCaptureRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RailCaptureRequests_Boxes_BoxId",
                        column: x => x.BoxId,
                        principalSchema: "be",
                        principalTable: "Boxes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RailCaptureRequests_CameraRails_CameraRailId",
                        column: x => x.CameraRailId,
                        principalSchema: "be",
                        principalTable: "CameraRails",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CameraRails_Code",
                schema: "be",
                table: "CameraRails",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CameraRails_ControllerDeviceId",
                schema: "be",
                table: "CameraRails",
                column: "ControllerDeviceId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CameraRails_FarmingAreaId",
                schema: "be",
                table: "CameraRails",
                column: "FarmingAreaId");

            migrationBuilder.CreateIndex(
                name: "IX_CameraRails_FarmingRowId",
                schema: "be",
                table: "CameraRails",
                column: "FarmingRowId",
                unique: true,
                filter: "\"FarmingRowId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CameraRails_KioskId",
                schema: "be",
                table: "CameraRails",
                column: "KioskId");

            migrationBuilder.CreateIndex(
                name: "IX_RailBoxSlots_BoxId",
                schema: "be",
                table: "RailBoxSlots",
                column: "BoxId");

            migrationBuilder.CreateIndex(
                name: "IX_RailBoxSlots_CameraRailId_BoxId",
                schema: "be",
                table: "RailBoxSlots",
                columns: new[] { "CameraRailId", "BoxId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RailBoxSlots_CameraRailId_Tier_Column",
                schema: "be",
                table: "RailBoxSlots",
                columns: new[] { "CameraRailId", "Tier", "Column" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RailCaptureRequests_BoxId",
                schema: "be",
                table: "RailCaptureRequests",
                column: "BoxId");

            migrationBuilder.CreateIndex(
                name: "IX_RailCaptureRequests_CameraRailId_Status",
                schema: "be",
                table: "RailCaptureRequests",
                columns: new[] { "CameraRailId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RailBoxSlots",
                schema: "be");

            migrationBuilder.DropTable(
                name: "RailCaptureRequests",
                schema: "be");

            migrationBuilder.DropTable(
                name: "CameraRails",
                schema: "be");
        }
    }
}
