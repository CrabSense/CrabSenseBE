using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FarmingAreaDimensions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "HeightMeters",
                schema: "be",
                table: "FarmingAreas",
                type: "numeric(8,3)",
                precision: 8,
                scale: 3,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "LengthMeters",
                schema: "be",
                table: "FarmingAreas",
                type: "numeric(8,3)",
                precision: 8,
                scale: 3,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "WidthMeters",
                schema: "be",
                table: "FarmingAreas",
                type: "numeric(8,3)",
                precision: 8,
                scale: 3,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "HeightMeters",
                schema: "be",
                table: "FarmingAreas");

            migrationBuilder.DropColumn(
                name: "LengthMeters",
                schema: "be",
                table: "FarmingAreas");

            migrationBuilder.DropColumn(
                name: "WidthMeters",
                schema: "be",
                table: "FarmingAreas");
        }
    }
}
