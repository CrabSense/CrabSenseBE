using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FarmHarvestSizeVersions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "SizeConfigVersionId",
                schema: "be",
                table: "HarvestLines",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SizeConfigVersionId",
                schema: "be",
                table: "HarvestAssignmentLines",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "FarmHarvestSizeVersions",
                schema: "be",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FarmId = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    SmallMinGram = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    SmallMaxGram = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    MediumMaxGram = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    LargeMaxGram = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    ExtraLargeMaxGram = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    AppliedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AppliedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FarmHarvestSizeVersions", x => x.Id);
                    table.CheckConstraint("CK_FarmHarvestSizeVersions_ThresholdOrder", "\"SmallMinGram\" > 0 AND \"SmallMinGram\" < \"SmallMaxGram\"\nAND \"SmallMaxGram\" < \"MediumMaxGram\" AND \"MediumMaxGram\" < \"LargeMaxGram\"\nAND \"LargeMaxGram\" < \"ExtraLargeMaxGram\"");
                    table.ForeignKey(
                        name: "FK_FarmHarvestSizeVersions_AppUsers_AppliedByUserId",
                        column: x => x.AppliedByUserId,
                        principalSchema: "be",
                        principalTable: "AppUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FarmHarvestSizeVersions_FarmingAreas_FarmId",
                        column: x => x.FarmId,
                        principalSchema: "be",
                        principalTable: "FarmingAreas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_HarvestLines_SizeConfigVersionId",
                schema: "be",
                table: "HarvestLines",
                column: "SizeConfigVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_HarvestAssignmentLines_SizeConfigVersionId",
                schema: "be",
                table: "HarvestAssignmentLines",
                column: "SizeConfigVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_FarmHarvestSizeVersions_AppliedByUserId",
                schema: "be",
                table: "FarmHarvestSizeVersions",
                column: "AppliedByUserId");

            migrationBuilder.CreateIndex(
                name: "UX_FarmHarvestSizeVersions_Farm_Version",
                schema: "be",
                table: "FarmHarvestSizeVersions",
                columns: new[] { "FarmId", "Version" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_HarvestAssignmentLines_FarmHarvestSizeVersions_SizeConfigVe~",
                schema: "be",
                table: "HarvestAssignmentLines",
                column: "SizeConfigVersionId",
                principalSchema: "be",
                principalTable: "FarmHarvestSizeVersions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_HarvestLines_FarmHarvestSizeVersions_SizeConfigVersionId",
                schema: "be",
                table: "HarvestLines",
                column: "SizeConfigVersionId",
                principalSchema: "be",
                principalTable: "FarmHarvestSizeVersions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_HarvestAssignmentLines_FarmHarvestSizeVersions_SizeConfigVe~",
                schema: "be",
                table: "HarvestAssignmentLines");

            migrationBuilder.DropForeignKey(
                name: "FK_HarvestLines_FarmHarvestSizeVersions_SizeConfigVersionId",
                schema: "be",
                table: "HarvestLines");

            migrationBuilder.DropTable(
                name: "FarmHarvestSizeVersions",
                schema: "be");

            migrationBuilder.DropIndex(
                name: "IX_HarvestLines_SizeConfigVersionId",
                schema: "be",
                table: "HarvestLines");

            migrationBuilder.DropIndex(
                name: "IX_HarvestAssignmentLines_SizeConfigVersionId",
                schema: "be",
                table: "HarvestAssignmentLines");

            migrationBuilder.DropColumn(
                name: "SizeConfigVersionId",
                schema: "be",
                table: "HarvestLines");

            migrationBuilder.DropColumn(
                name: "SizeConfigVersionId",
                schema: "be",
                table: "HarvestAssignmentLines");

        }
    }
}
