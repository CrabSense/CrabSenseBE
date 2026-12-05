using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace CrabSenseBE.Infrastructure.Persistence.Migrations;
[DbContext(typeof(AppDbContext))]
[Migration("20261205150000_WaterBenchSensorDiagnostics")]
public sealed class WaterBenchSensorDiagnostics : Migration
{
    protected override void Up(MigrationBuilder m)=>m.Sql("""
        CREATE TABLE be."WaterBenchSensorDiagnostics" (
            "StationId" uuid NOT NULL REFERENCES be."WaterBenchStations" ("Id") ON DELETE RESTRICT,
            "Boot" bigint NOT NULL, "Sequence" bigint NOT NULL, "AgeMs" integer NOT NULL,
            "PhPinMv" integer, "TdsPinMv" integer, "RtdRaw" integer, "RtdFault" integer,
            "ObservedAt" timestamptz NOT NULL, "ReceivedAt" timestamptz NOT NULL,
            CONSTRAINT "PK_WaterBenchSensorDiagnostics" PRIMARY KEY ("StationId","Boot"),
            CONSTRAINT "CK_WaterBenchSensorDiagnostic_Raw" CHECK ("Boot" BETWEEN 1 AND 4294967295 AND "Sequence" BETWEEN 1 AND 4294967295 AND "AgeMs" BETWEEN 0 AND 2999 AND ("PhPinMv" IS NULL OR "PhPinMv" BETWEEN 0 AND 2999) AND ("TdsPinMv" IS NULL OR "TdsPinMv" BETWEEN 0 AND 2999) AND (("RtdRaw" IS NULL AND "RtdFault" IS NULL) OR ("RtdRaw" IS NOT NULL AND "RtdFault" IS NOT NULL AND "RtdRaw" BETWEEN 0 AND 32767 AND "RtdFault" BETWEEN 0 AND 255)))
        );
        CREATE INDEX "IX_WaterBenchSensorDiagnostics_StationId_ReceivedAt" ON be."WaterBenchSensorDiagnostics" ("StationId","ReceivedAt");
        """);
    protected override void Down(MigrationBuilder m)=>m.DropTable("WaterBenchSensorDiagnostics","be");
}
