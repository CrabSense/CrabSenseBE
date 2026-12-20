using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Phase2CMultiAreaAssignments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_CrabLotStockingAssignments_CrabLotId",
                schema: "be",
                table: "CrabLotStockingAssignments");

            migrationBuilder.CreateIndex(
                name: "UX_CrabLotStockingAssignments_Lot_Area",
                schema: "be",
                table: "CrabLotStockingAssignments",
                columns: new[] { "CrabLotId", "FarmingAreaId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_CrabLotStockingAssignments_Lot_Area",
                schema: "be",
                table: "CrabLotStockingAssignments");

            migrationBuilder.CreateIndex(
                name: "UX_CrabLotStockingAssignments_CrabLotId",
                schema: "be",
                table: "CrabLotStockingAssignments",
                column: "CrabLotId",
                unique: true);
        }
    }
}
