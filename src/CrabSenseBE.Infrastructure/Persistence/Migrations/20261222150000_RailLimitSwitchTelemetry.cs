using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CrabSenseBE.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261222150000_RailLimitSwitchTelemetry")]
public class RailLimitSwitchTelemetry : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>("LimitsEnabled", "CameraRails", schema: "be", nullable: true);
        migrationBuilder.AddColumn<int>("LimitOpen", "CameraRails", schema: "be", nullable: true);
        migrationBuilder.AddColumn<string>("FaultReason", "CameraRails", schema: "be", type: "character varying(500)", maxLength: 500, nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn("LimitsEnabled", "CameraRails", "be");
        migrationBuilder.DropColumn("LimitOpen", "CameraRails", "be");
        migrationBuilder.DropColumn("FaultReason", "CameraRails", "be");
    }
}
