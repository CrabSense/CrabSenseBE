// 2026-12-06 08:50 (+07): ADS1115 reserve channels declare no GPIO. The column must accept that.
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CrabSenseBE.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261206085000_AllowControllerPortGpioNull")]
public sealed class AllowControllerPortGpioNull : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER TABLE be."ControllerPorts"
            ALTER COLUMN "Gpio"
            DROP NOT NULL;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER TABLE be."ControllerPorts"
            ALTER COLUMN "Gpio"
            SET NOT NULL;
            """);
    }
}
