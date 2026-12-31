using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class WaterBenchFieldReadings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "WaterBenchFieldReadings",
                schema: "be",
                columns: table => new
                {
                    StationId = table.Column<Guid>(type: "uuid", nullable: false),
                    AreaId = table.Column<Guid>(type: "uuid", nullable: false),
                    MinuteUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Peer = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    MeasuredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ReceivedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ReferenceAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Boot = table.Column<long>(type: "bigint", nullable: false),
                    Sequence = table.Column<long>(type: "bigint", nullable: false),
                    TemperatureC = table.Column<decimal>(type: "numeric", nullable: true),
                    Ph = table.Column<decimal>(type: "numeric", nullable: true),
                    TdsPpm = table.Column<decimal>(type: "numeric", nullable: true),
                    TemperatureStatus = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    PhStatus = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    TdsStatus = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WaterBenchFieldReadings", x => new { x.StationId, x.AreaId, x.MinuteUtc });
                    table.CheckConstraint("CK_WaterBenchFieldReading_Range", "\"TemperatureC\" BETWEEN -10 AND 60 AND \"Ph\" BETWEEN 0 AND 14 AND (\"TdsPpm\" IS NULL OR (\"TemperatureC\" IS NOT NULL AND \"TemperatureC\" BETWEEN 0 AND 50 AND \"TdsPpm\" BETWEEN 0 AND 1000))");
                    table.ForeignKey(
                        name: "FK_WaterBenchFieldReadings_WaterBenchStations_StationId",
                        column: x => x.StationId,
                        principalSchema: "be",
                        principalTable: "WaterBenchStations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "WaterBenchFieldReadings",
                schema: "be");
        }
    }
}
