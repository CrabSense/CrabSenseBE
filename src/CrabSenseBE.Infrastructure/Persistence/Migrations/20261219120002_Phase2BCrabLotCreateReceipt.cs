using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    public partial class Phase2BCrabLotCreateReceipt : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CrabLotCreateReceipts", schema: "be",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ResponseJson = table.Column<string>(type: "text", nullable: false),
                    CrabLotId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrabLotCreateReceipts", x => x.Id);
                });
            migrationBuilder.CreateIndex("IX_CrabLotCreateReceipts_CrabLotId", "CrabLotCreateReceipts", "CrabLotId", schema: "be");
            migrationBuilder.CreateIndex("IX_CrabLotCreateReceipts_OwnerId_RequestKey", "CrabLotCreateReceipts",
                new[] { "OwnerId", "RequestKey" }, schema: "be", unique: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
            => migrationBuilder.DropTable("CrabLotCreateReceipts", "be");
    }
}
