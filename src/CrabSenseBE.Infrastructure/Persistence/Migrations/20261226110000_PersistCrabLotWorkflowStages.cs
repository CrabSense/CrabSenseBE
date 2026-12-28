using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CrabSenseBE.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261226110000_PersistCrabLotWorkflowStages")]
public sealed class PersistCrabLotWorkflowStages : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER TABLE be."CrabLots" ALTER COLUMN "Status" TYPE varchar(32);

            UPDATE be."CrabLots" AS lot
            SET "Status" = CASE
                WHEN EXISTS (SELECT 1 FROM be."CrabLotInspectionAssignments" AS assignment
                    WHERE assignment."CrabLotId" = lot."Id")
                  OR EXISTS (SELECT 1 FROM be."CrabLotAreaInspections" AS inspection
                    WHERE inspection."CrabLotId" = lot."Id")
                THEN 'Inspecting' ELSE 'PendingInspection' END
            WHERE lot."Status" = 'Pending';

            UPDATE be."CrabLots" AS lot
            SET "Status" = 'PendingStocking'
            WHERE lot."Status" = 'Allocating' AND lot."StockedAt" IS NULL
              AND NOT EXISTS (SELECT 1 FROM be."CrabLotStockingAssignments" AS assignment
                  WHERE assignment."CrabLotId" = lot."Id");

            UPDATE be."CrabLots" SET "Status" = 'Allocating'
            WHERE "Status" = 'PendingApproval';
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            UPDATE be."CrabLots" SET "Status" = 'Pending'
            WHERE "Status" IN ('PendingInspection', 'Inspecting');

            UPDATE be."CrabLots" SET "Status" = 'Allocating'
            WHERE "Status" = 'PendingStocking';

            UPDATE be."CrabLots" AS lot SET "Status" = 'PendingApproval'
            WHERE lot."Status" = 'Allocating'
              AND EXISTS (SELECT 1 FROM be."CrabLotStockingSummaries" AS summary
                  WHERE summary."CrabLotId" = lot."Id" AND summary."Status" = 'Submitted');

            ALTER TABLE be."CrabLots" ALTER COLUMN "Status" TYPE varchar(16);
            """);
    }
}
