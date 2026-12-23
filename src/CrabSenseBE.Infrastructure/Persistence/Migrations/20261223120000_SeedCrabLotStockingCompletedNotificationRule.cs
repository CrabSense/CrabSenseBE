using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CrabSenseBE.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261223120000_SeedCrabLotStockingCompletedNotificationRule")]
public sealed class SeedCrabLotStockingCompletedNotificationRule : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            INSERT INTO be."NotificationRules"
                ("Id", "FarmingAreaId", "TypeCode", "DisplayName", "IsEnabled",
                 "RecipientRoles", "ScopeByArea", "ChannelCodes", "TitleTemplate",
                 "BodyTemplate", "CreatedAt")
            SELECT '729f9285-5324-4fb6-9cdb-aa49ea7cd1e0'::uuid, NULL,
                'crab_lot_stocking_completed',
                'Lô cua hoàn tất phân hộp', TRUE,
                'FarmManager', FALSE, 'in_app,push',
                'Lô {lotCode} đã phân hộp xong', '{message}', CURRENT_TIMESTAMP
            WHERE NOT EXISTS (
                SELECT 1 FROM be."NotificationRules"
                WHERE "TypeCode" = 'crab_lot_stocking_completed'
                  AND "FarmingAreaId" IS NULL
            );
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            DELETE FROM be."NotificationRules"
            WHERE "Id" = '729f9285-5324-4fb6-9cdb-aa49ea7cd1e0';
            """);
    }
}
