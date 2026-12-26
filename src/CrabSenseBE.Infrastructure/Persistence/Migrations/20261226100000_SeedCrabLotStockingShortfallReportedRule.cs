using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CrabSenseBE.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261226100000_SeedCrabLotStockingShortfallReportedRule")]
public sealed class SeedCrabLotStockingShortfallReportedRule : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            INSERT INTO be."NotificationRules"
                ("Id", "FarmingAreaId", "TypeCode", "DisplayName", "IsEnabled",
                 "RecipientRoles", "ScopeByArea", "ChannelCodes", "TitleTemplate",
                 "BodyTemplate", "CreatedAt")
            SELECT '78859584-76c5-485e-af88-d34f766fde0d'::uuid, NULL,
                'crab_lot_stocking_shortfall_reported',
                'Nhân viên báo thiếu cua', TRUE,
                'FarmManager', FALSE, 'in_app,push',
                'Lô {lotCode} có báo thiếu cua', '{message}', CURRENT_TIMESTAMP
            WHERE NOT EXISTS (
                SELECT 1 FROM be."NotificationRules"
                WHERE "TypeCode" = 'crab_lot_stocking_shortfall_reported'
                  AND "FarmingAreaId" IS NULL
            );
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            DELETE FROM be."NotificationRules"
            WHERE "Id" = '78859584-76c5-485e-af88-d34f766fde0d';
            """);
    }
}
