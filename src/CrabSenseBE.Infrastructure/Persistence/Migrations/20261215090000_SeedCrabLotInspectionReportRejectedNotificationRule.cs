using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CrabSenseBE.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261215090000_SeedCrabLotInspectionReportRejectedNotificationRule")]
public sealed class SeedCrabLotInspectionReportRejectedNotificationRule : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            INSERT INTO be."NotificationRules"
                ("Id", "FarmingAreaId", "TypeCode", "DisplayName", "IsEnabled",
                 "RecipientRoles", "ScopeByArea", "ChannelCodes", "TitleTemplate",
                 "BodyTemplate", "CreatedAt")
            SELECT 'a1000000-0000-4000-8000-00000000000e'::uuid, NULL,
                'crab_lot_inspection_report_rejected',
                'Báo cáo kiểm tra lô cua bị từ chối', TRUE,
                'FarmStaff', TRUE, 'in_app,push',
                'Báo cáo kiểm tra bị từ chối', '{message}', CURRENT_TIMESTAMP
            WHERE NOT EXISTS (
                SELECT 1 FROM be."NotificationRules"
                WHERE "TypeCode" = 'crab_lot_inspection_report_rejected'
                  AND "FarmingAreaId" IS NULL
            );
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            DELETE FROM be."NotificationRules"
            WHERE "Id" = 'a1000000-0000-4000-8000-00000000000e';
            """);
    }
}
