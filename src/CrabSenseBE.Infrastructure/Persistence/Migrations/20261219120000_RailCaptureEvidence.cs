using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace CrabSenseBE.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261219120000_RailCaptureEvidence")]
public class RailCaptureEvidence : Migration
{
    protected override void Up(MigrationBuilder m)
    {
        m.AddColumn<DateTime>("CapturedAtUtc", "MediaAssets", schema: "be", nullable: true);
        m.AddColumn<Guid>("ReviewCrabId", "Alerts", schema: "be", nullable: true);
        m.AddColumn<bool>("RailAlertPending", "AiDetections", schema: "be", nullable: false, defaultValue: false);
    }
    protected override void Down(MigrationBuilder m)
    {
        m.DropColumn("CapturedAtUtc", "MediaAssets", "be");
        m.DropColumn("ReviewCrabId", "Alerts", "be");
        m.DropColumn("RailAlertPending", "AiDetections", "be");
    }
}
