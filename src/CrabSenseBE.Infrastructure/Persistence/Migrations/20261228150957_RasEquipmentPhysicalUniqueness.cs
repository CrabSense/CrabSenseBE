using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RasEquipmentPhysicalUniqueness : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_RasEquipment_CatalogItemId",
                schema: "be",
                table: "RasEquipment");

            migrationBuilder.CreateIndex(
                name: "IX_RasEquipment_CatalogItemId",
                schema: "be",
                table: "RasEquipment",
                column: "CatalogItemId",
                unique: true,
                filter: "\"CatalogItemId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_RasEquipment_CatalogItemId",
                schema: "be",
                table: "RasEquipment");

            migrationBuilder.CreateIndex(
                name: "IX_RasEquipment_CatalogItemId",
                schema: "be",
                table: "RasEquipment",
                column: "CatalogItemId");
        }
    }
}
