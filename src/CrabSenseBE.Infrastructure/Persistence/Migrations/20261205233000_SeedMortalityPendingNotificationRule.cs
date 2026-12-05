// 2026-12-05 23:30 (+07): quy tắc inbox quản lý khi staff báo cua chết chờ xác nhận.
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CrabSenseBE.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261205233000_SeedMortalityPendingNotificationRule")]
public sealed class SeedMortalityPendingNotificationRule : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            INSERT INTO be."NotificationRules"
            (
                "Id", "FarmingAreaId", "TypeCode", "DisplayName", "IsEnabled",
                "MinSeverity", "RecipientRoles", "ScopeByArea", "ChannelCodes",
                "TitleTemplate", "BodyTemplate", "CreatedAt", "UpdatedAt"
            )
            SELECT
                'a1000000-0000-4000-8000-00000000000b'::uuid,
                NULL,
                'mortality_pending',
                'Báo cáo cua chết chờ xác nhận',
                TRUE,
                NULL,
                'FarmManager',
                TRUE,
                'in_app,push',
                'Báo cáo cua chết',
                '{message}',
                CURRENT_TIMESTAMP,
                NULL
            WHERE NOT EXISTS
            (
                SELECT 1
                FROM be."NotificationRules" r
                WHERE r."TypeCode" = 'mortality_pending'
                  AND r."FarmingAreaId" IS NULL
            );
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            DELETE FROM be."NotificationRules"
            WHERE "Id" = 'a1000000-0000-4000-8000-00000000000b'::uuid;
            """);
    }
}
