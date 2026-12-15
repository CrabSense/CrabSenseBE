using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CrabSenseBE.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261215120000_AddNotificationTargets")]
public sealed class AddNotificationTargets : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Các thông báo đã lưu trước migration có thể thiếu đích.
        migrationBuilder.AddColumn<string>("TargetType", "Notifications", "text", schema: "be", nullable: true);
        migrationBuilder.AddColumn<Guid>("TargetId", "Notifications", "uuid", schema: "be", nullable: true);
        migrationBuilder.AddColumn<Guid>("TargetAreaId", "Notifications", "uuid", schema: "be", nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn("TargetType", "Notifications", "be");
        migrationBuilder.DropColumn("TargetId", "Notifications", "be");
        migrationBuilder.DropColumn("TargetAreaId", "Notifications", "be");
    }
}
