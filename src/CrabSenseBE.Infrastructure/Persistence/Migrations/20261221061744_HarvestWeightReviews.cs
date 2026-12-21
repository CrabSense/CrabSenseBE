using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HarvestWeightReviews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "HarvestWeightReviews",
                schema: "be",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FarmingAreaId = table.Column<Guid>(type: "uuid", nullable: false),
                    CrabId = table.Column<Guid>(type: "uuid", nullable: false),
                    BoxId = table.Column<Guid>(type: "uuid", nullable: false),
                    CrabCode = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    AssignmentLineId = table.Column<Guid>(type: "uuid", nullable: true),
                    SubmittedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReferenceMeasurementId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReferenceWeightGram = table.Column<decimal>(type: "numeric", nullable: false),
                    FirstWeightGram = table.Column<decimal>(type: "numeric", nullable: false),
                    ReweighedGram = table.Column<decimal>(type: "numeric", nullable: false),
                    Note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ReviewedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ReviewNote = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HarvestWeightReviews", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_HarvestWeightReviews_CrabId_AssignmentLineId_SubmittedByUse~",
                schema: "be",
                table: "HarvestWeightReviews",
                columns: new[] { "CrabId", "AssignmentLineId", "SubmittedByUserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_HarvestWeightReviews_FarmingAreaId_Status",
                schema: "be",
                table: "HarvestWeightReviews",
                columns: new[] { "FarmingAreaId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "HarvestWeightReviews",
                schema: "be");
        }
    }
}
