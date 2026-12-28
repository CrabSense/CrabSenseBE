using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CrabSenseBE.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261226120000_AddWholeLotInspectionQuantities")]
public sealed class AddWholeLotInspectionQuantities : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        foreach (var name in new[] { "AcceptedQuantity", "HealthyQuantity", "WeakQuantity", "InjuredQuantity" })
            migrationBuilder.AddColumn<int>(name, "CrabLotInspectionReports", type: "integer",
                schema: "be", nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        foreach (var name in new[] { "AcceptedQuantity", "HealthyQuantity", "WeakQuantity", "InjuredQuantity" })
            migrationBuilder.DropColumn(name, "CrabLotInspectionReports", schema: "be");
    }
}
