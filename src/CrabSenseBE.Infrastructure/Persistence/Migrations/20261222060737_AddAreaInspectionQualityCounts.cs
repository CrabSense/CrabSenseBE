using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAreaInspectionQualityCounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "HealthyQuantity",
                schema: "be",
                table: "CrabLotAreaInspections",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "InjuredQuantity",
                schema: "be",
                table: "CrabLotAreaInspections",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "WeakQuantity",
                schema: "be",
                table: "CrabLotAreaInspections",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "HealthyQuantity",
                schema: "be",
                table: "CrabLotAreaInspections");

            migrationBuilder.DropColumn(
                name: "InjuredQuantity",
                schema: "be",
                table: "CrabLotAreaInspections");

            migrationBuilder.DropColumn(
                name: "WeakQuantity",
                schema: "be",
                table: "CrabLotAreaInspections");
        }
    }
}
