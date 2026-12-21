using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCrabLotAreaInspections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CrabLotAreaInspections",
                schema: "be",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CrabLotId = table.Column<Guid>(type: "uuid", nullable: false),
                    FarmingAreaId = table.Column<Guid>(type: "uuid", nullable: false),
                    ManagerUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    StaffUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    PlannedQuantity = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ActualQuantity = table.Column<int>(type: "integer", nullable: true),
                    DeadQuantity = table.Column<int>(type: "integer", nullable: true),
                    Result = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    ReviewNotes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    AssignedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    SubmittedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    HistoryJson = table.Column<string>(type: "text", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrabLotAreaInspections", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CrabLotAreaInspections_AppUsers_ManagerUserId",
                        column: x => x.ManagerUserId,
                        principalSchema: "be",
                        principalTable: "AppUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrabLotAreaInspections_AppUsers_StaffUserId",
                        column: x => x.StaffUserId,
                        principalSchema: "be",
                        principalTable: "AppUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrabLotAreaInspections_CrabLots_CrabLotId",
                        column: x => x.CrabLotId,
                        principalSchema: "be",
                        principalTable: "CrabLots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrabLotAreaInspections_FarmingAreas_FarmingAreaId",
                        column: x => x.FarmingAreaId,
                        principalSchema: "be",
                        principalTable: "FarmingAreas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CrabLotAreaInspections_CrabLotId_FarmingAreaId",
                schema: "be",
                table: "CrabLotAreaInspections",
                columns: new[] { "CrabLotId", "FarmingAreaId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CrabLotAreaInspections_FarmingAreaId",
                schema: "be",
                table: "CrabLotAreaInspections",
                column: "FarmingAreaId");

            migrationBuilder.CreateIndex(
                name: "IX_CrabLotAreaInspections_ManagerUserId",
                schema: "be",
                table: "CrabLotAreaInspections",
                column: "ManagerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CrabLotAreaInspections_StaffUserId",
                schema: "be",
                table: "CrabLotAreaInspections",
                column: "StaffUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CrabLotAreaInspections",
                schema: "be");
        }
    }
}
