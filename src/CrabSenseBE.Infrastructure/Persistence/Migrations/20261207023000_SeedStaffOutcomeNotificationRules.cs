using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CrabSenseBE.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261207023000_SeedStaffOutcomeNotificationRules")]
public sealed class SeedStaffOutcomeNotificationRules : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            INSERT INTO be."NotificationRules"
                ("Id", "FarmingAreaId", "TypeCode", "DisplayName", "IsEnabled",
                 "RecipientRoles", "ScopeByArea", "ChannelCodes", "TitleTemplate",
                 "BodyTemplate", "CreatedAt")
            SELECT r.id, NULL, r.code, r.title, TRUE, 'FarmManager', TRUE,
                'in_app', r.title, '{message}', CURRENT_TIMESTAMP
            FROM (VALUES
                ('a1000000-0000-4000-8000-00000000000c'::uuid, 'mortality_recorded', 'Đã ghi nhận cua chết'),
                ('a1000000-0000-4000-8000-00000000000d'::uuid, 'direct_harvest_recorded', 'Đã ghi nhận thu hoạch')
            ) AS r(id, code, title)
            WHERE NOT EXISTS (
                SELECT 1 FROM be."NotificationRules" existing
                WHERE existing."TypeCode" = r.code AND existing."FarmingAreaId" IS NULL
            );
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            DELETE FROM be."NotificationRules"
            WHERE "Id" IN ('a1000000-0000-4000-8000-00000000000c',
                           'a1000000-0000-4000-8000-00000000000d');
            """);
    }
}
