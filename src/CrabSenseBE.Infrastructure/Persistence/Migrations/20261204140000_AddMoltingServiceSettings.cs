// 2026-12-04 13:58 (+07): bảng cấu hình dịch vụ AI cua lột lưu từ FE (một dòng, khóa API đã mã hóa).
using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261204140000_AddMoltingServiceSettings")]
public partial class AddMoltingServiceSettings : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "MoltingServiceSettings",
            schema: "be",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false),
                BaseUrl = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                ApiKeyCipher = table.Column<byte[]>(type: "bytea", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MoltingServiceSettings", x => x.Id);
            });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "MoltingServiceSettings",
            schema: "be");
    }
}
