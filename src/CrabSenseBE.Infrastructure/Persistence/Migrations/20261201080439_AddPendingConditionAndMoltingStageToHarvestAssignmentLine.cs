using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPendingConditionAndMoltingStageToHarvestAssignmentLine : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PendingCondition",
                schema: "be",
                table: "HarvestAssignmentLines",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PendingMoltingStage",
                schema: "be",
                table: "HarvestAssignmentLines",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PendingCondition",
                schema: "be",
                table: "HarvestAssignmentLines");

            migrationBuilder.DropColumn(
                name: "PendingMoltingStage",
                schema: "be",
                table: "HarvestAssignmentLines");
        }
    }
}
