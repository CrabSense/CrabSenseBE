// 2026-12-05 23:56 (+07): quản lý khu nhận inbox báo chết đang chờ, kể cả bản Pending sẵn.
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CrabSenseBE.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261205235600_MortalityPendingNotifyAreaManagers")]
public sealed class MortalityPendingNotifyAreaManagers : Migration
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
                'FarmAdministrator,FarmManager',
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

            UPDATE be."NotificationRules"
            SET "RecipientRoles" = 'FarmAdministrator,FarmManager',
                "IsEnabled" = TRUE,
                "UpdatedAt" = CURRENT_TIMESTAMP
            WHERE "TypeCode" = 'mortality_pending'
              AND "FarmingAreaId" IS NULL;

            INSERT INTO be."Notifications"
            (
                "Id", "UserId", "TypeCode", "Title", "Body", "Channel", "IsRead", "CreatedAt"
            )
            SELECT
                gen_random_uuid(),
                a."ManagerUserId",
                'mortality_pending',
                'Báo cáo cua chết',
                'Nhân viên báo cua chết tại hộp ' || COALESCE(b."Code", '—') || '. Cần xác nhận.',
                'in_app',
                FALSE,
                CURRENT_TIMESTAMP
            FROM be."CrabMortalityRecords" r
            JOIN be."Boxes" b ON b."Id" = r."BoxId"
            JOIN be."FarmingRows" row ON row."Id" = b."FarmingRowId"
            JOIN be."FarmManagerAssignments" a ON a."FarmingAreaId" = row."FarmingAreaId"
            WHERE r."ConfirmationStatus" = 'Pending'
              AND NOT EXISTS
              (
                  SELECT 1
                  FROM be."Notifications" n
                  WHERE n."UserId" = a."ManagerUserId"
                    AND n."TypeCode" = 'mortality_pending'
                    AND n."Body" LIKE '%' || COALESCE(b."Code", '') || '%'
              );
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            DELETE FROM be."Notifications"
            WHERE "TypeCode" = 'mortality_pending'
              AND "Title" = 'Báo cáo cua chết';
            UPDATE be."NotificationRules"
            SET "RecipientRoles" = 'FarmManager'
            WHERE "TypeCode" = 'mortality_pending'
              AND "FarmingAreaId" IS NULL;
            """);
    }
}
