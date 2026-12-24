using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CrabSenseBE.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261223121000_SeedCrabLotStockingShortfallApprovedRule")]
public sealed class SeedCrabLotStockingShortfallApprovedRule : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            INSERT INTO be."NotificationRules"
                ("Id", "FarmingAreaId", "TypeCode", "DisplayName", "IsEnabled",
                 "RecipientRoles", "ScopeByArea", "ChannelCodes", "TitleTemplate",
                 "BodyTemplate", "CreatedAt")
            SELECT '75a85d7e-25eb-432d-9ae1-446857942b8a'::uuid, NULL,
                'crab_lot_stocking_shortfall_approved',
                'Duyệt báo thiếu cua', TRUE,
                'FarmStaff', FALSE, 'in_app,push',
                'Đã duyệt báo thiếu lô {lotCode}', '{message}', CURRENT_TIMESTAMP
            WHERE NOT EXISTS (
                SELECT 1 FROM be."NotificationRules"
                WHERE "TypeCode" = 'crab_lot_stocking_shortfall_approved'
                  AND "FarmingAreaId" IS NULL
            );
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            DELETE FROM be."NotificationRules"
            WHERE "Id" = '75a85d7e-25eb-432d-9ae1-446857942b8a';
            """);
    }
}
