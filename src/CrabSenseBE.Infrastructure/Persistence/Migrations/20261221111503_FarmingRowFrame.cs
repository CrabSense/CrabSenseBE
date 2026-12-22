using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FarmingRowFrame : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ColumnCount",
                schema: "be",
                table: "FarmingRows",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TierCount",
                schema: "be",
                table: "FarmingRows",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ColumnCount",
                schema: "be",
                table: "FarmingRows");

            migrationBuilder.DropColumn(
                name: "TierCount",
                schema: "be",
                table: "FarmingRows");
        }
    }
}
