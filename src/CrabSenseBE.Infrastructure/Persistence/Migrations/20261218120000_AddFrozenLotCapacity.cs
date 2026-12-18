using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CrabSenseBE.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261218120000_AddFrozenLotCapacity")]
public sealed class AddFrozenLotCapacity : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<decimal>(
            name: "CapacityKg",
            schema: "be",
            table: "FrozenLots",
            type: "numeric(12,3)",
            precision: 12,
            scale: 3,
            nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "CapacityKg", schema: "be", table: "FrozenLots");
    }
}
