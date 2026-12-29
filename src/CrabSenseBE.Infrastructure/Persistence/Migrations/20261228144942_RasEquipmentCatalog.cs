using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RasEquipmentCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CatalogItemId",
                schema: "be",
                table: "RasEquipment",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "RasEquipmentCatalog",
                schema: "be",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Model = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    VoltageV = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: true),
                    RatedPowerW = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    RatedFlowLph = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    SpeedLevels = table.Column<int>(type: "integer", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RasEquipmentCatalog", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RasEquipment_CatalogItemId",
                schema: "be",
                table: "RasEquipment",
                column: "CatalogItemId");

            migrationBuilder.CreateIndex(
                name: "IX_RasEquipmentCatalog_Code",
                schema: "be",
                table: "RasEquipmentCatalog",
                column: "Code",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_RasEquipment_RasEquipmentCatalog_CatalogItemId",
                schema: "be",
                table: "RasEquipment",
                column: "CatalogItemId",
                principalSchema: "be",
                principalTable: "RasEquipmentCatalog",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_RasEquipment_RasEquipmentCatalog_CatalogItemId",
                schema: "be",
                table: "RasEquipment");

            migrationBuilder.DropTable(
                name: "RasEquipmentCatalog",
                schema: "be");

            migrationBuilder.DropIndex(
                name: "IX_RasEquipment_CatalogItemId",
                schema: "be",
                table: "RasEquipment");

            migrationBuilder.DropColumn(
                name: "CatalogItemId",
                schema: "be",
                table: "RasEquipment");
        }
    }
}
