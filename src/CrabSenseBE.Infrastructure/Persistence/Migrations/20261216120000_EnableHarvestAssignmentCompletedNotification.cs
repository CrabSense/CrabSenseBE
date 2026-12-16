using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CrabSenseBE.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261216120000_EnableHarvestAssignmentCompletedNotification")]
public sealed class EnableHarvestAssignmentCompletedNotification : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Bật thông báo khi Staff hoàn tất nhiệm vụ, kể cả nhiệm vụ chỉ có cua chết.
        migrationBuilder.Sql(
            """
            UPDATE be."NotificationRules"
            SET "IsEnabled" = TRUE,
                "TitleTemplate" = 'Nhân viên đã hoàn thành nhiệm vụ thu hoạch',
                "UpdatedAt" = CURRENT_TIMESTAMP
            WHERE "TypeCode" = 'assignment_completed'
              AND "FarmingAreaId" IS NULL;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Giữ cấu hình đang dùng vì quản trị viên có thể đã chỉnh sau migration.
    }
}
