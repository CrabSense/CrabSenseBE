using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CrabSenseBE.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261231120000_AllowManagerStockingExecution")]
public sealed class AllowManagerStockingExecution : Migration
{
    private const string Constraint = "CK_CrabLotStockingAssignments_ManagerStaff";
    private const string Table = "CrabLotStockingAssignments";

    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropCheckConstraint(Constraint, Table, "be");

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddCheckConstraint(Constraint, Table,
            "\"AssignedByUserId\" <> \"AssignedStaffUserId\"", "be");
}
