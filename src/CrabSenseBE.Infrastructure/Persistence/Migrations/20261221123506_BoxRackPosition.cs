using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BoxRackPosition : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ColumnNumber",
                schema: "be",
                table: "Boxes",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TierNumber",
                schema: "be",
                table: "Boxes",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "UX_Boxes_RackPosition",
                schema: "be",
                table: "Boxes",
                columns: new[] { "FarmingRowId", "TierNumber", "ColumnNumber" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Boxes_RackPosition",
                schema: "be",
                table: "Boxes",
                sql: "(\"TierNumber\" IS NULL AND \"ColumnNumber\" IS NULL) OR (\"TierNumber\" IS NOT NULL AND \"ColumnNumber\" IS NOT NULL AND \"TierNumber\" > 0 AND \"ColumnNumber\" > 0)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_Boxes_RackPosition",
                schema: "be",
                table: "Boxes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Boxes_RackPosition",
                schema: "be",
                table: "Boxes");

            migrationBuilder.DropColumn(
                name: "ColumnNumber",
                schema: "be",
                table: "Boxes");

            migrationBuilder.DropColumn(
                name: "TierNumber",
                schema: "be",
                table: "Boxes");

        }
    }
}
