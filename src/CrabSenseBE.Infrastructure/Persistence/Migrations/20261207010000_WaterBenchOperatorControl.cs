using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class WaterBenchOperatorControl : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "WaterBenchControlSnapshots",
                schema: "be",
                columns: table => new
                {
                    StationId = table.Column<Guid>(type: "uuid", nullable: false),
                    ConfigurationVersion = table.Column<int>(type: "integer", nullable: false),
                    ConnectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    BootId = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    ObservedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ReceivedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    StatusJson = table.Column<string>(type: "text", nullable: false),
                    ScheduleJson = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WaterBenchControlSnapshots", x => x.StationId);
                    table.CheckConstraint("CK_WaterBenchControlSnapshot_Json", "\"ConfigurationVersion\" >= 0 AND octet_length(\"StatusJson\") BETWEEN 2 AND 65536 AND octet_length(\"ScheduleJson\") BETWEEN 2 AND 16384 AND jsonb_typeof(\"StatusJson\"::jsonb) = 'object' AND jsonb_typeof(\"ScheduleJson\"::jsonb) = 'object'");
                    table.ForeignKey(
                        name: "FK_WaterBenchControlSnapshots_WaterBenchStations_StationId",
                        column: x => x.StationId,
                        principalSchema: "be",
                        principalTable: "WaterBenchStations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WaterBenchOperatorCommands",
                schema: "be",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    StationId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    RequestJson = table.Column<string>(type: "text", nullable: false),
                    Action = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    DispatchedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    OutcomeAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ResultMessage = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WaterBenchOperatorCommands", x => x.Id);
                    table.CheckConstraint("CK_WaterBenchOperatorCommand_Request", "\"RequestId\" <> '00000000-0000-0000-0000-000000000000' AND \"RequestHash\" ~ '^[0-9a-f]{64}$' AND octet_length(\"RequestJson\") BETWEEN 2 AND 4096 AND jsonb_typeof(\"RequestJson\"::jsonb) = 'object'");
                    table.CheckConstraint("CK_WaterBenchOperatorCommand_Status", "\"Status\" IN ('pending','dispatched','awaiting_ack','acknowledged','accepted','rejected','unknown_no_replay','expired')");
                    table.ForeignKey(
                        name: "FK_WaterBenchOperatorCommands_AppUsers_RequestedByUserId",
                        column: x => x.RequestedByUserId,
                        principalSchema: "be",
                        principalTable: "AppUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WaterBenchOperatorCommands_WaterBenchStations_StationId",
                        column: x => x.StationId,
                        principalSchema: "be",
                        principalTable: "WaterBenchStations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WaterBenchOperatorCommands_RequestedByUserId",
                schema: "be",
                table: "WaterBenchOperatorCommands",
                column: "RequestedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_WaterBenchOperatorCommands_StationId_CreatedAt",
                schema: "be",
                table: "WaterBenchOperatorCommands",
                columns: new[] { "StationId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_WaterBenchOperatorCommands_StationId_RequestId",
                schema: "be",
                table: "WaterBenchOperatorCommands",
                columns: new[] { "StationId", "RequestId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "WaterBenchControlSnapshots",
                schema: "be");

            migrationBuilder.DropTable(
                name: "WaterBenchOperatorCommands",
                schema: "be");

        }
    }
}
