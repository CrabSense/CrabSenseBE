using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddFrozenCabinetsAndBinDispatch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "DispatchBinId",
                schema: "be",
                table: "FrozenStorageTransactions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DispatchGrade",
                schema: "be",
                table: "FrozenStorageTransactions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "FrozenBinId",
                schema: "be",
                table: "FrozenCrabItems",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "StockedAt",
                schema: "be",
                table: "FrozenCrabItems",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "FrozenCabinets",
                schema: "be",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FarmingAreaId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    Priority = table.Column<int>(type: "integer", nullable: false),
                    Active = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FrozenCabinets", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FrozenCabinets_FarmingAreas_FarmingAreaId",
                        column: x => x.FarmingAreaId,
                        principalSchema: "be",
                        principalTable: "FarmingAreas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "FrozenBins",
                schema: "be",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CabinetId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    Grade = table.Column<string>(type: "text", nullable: false),
                    Capacity = table.Column<int>(type: "integer", nullable: false),
                    Priority = table.Column<int>(type: "integer", nullable: false),
                    Active = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FrozenBins", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FrozenBins_FrozenCabinets_CabinetId",
                        column: x => x.CabinetId,
                        principalSchema: "be",
                        principalTable: "FrozenCabinets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FrozenStorageTransactions_DispatchBinId",
                schema: "be",
                table: "FrozenStorageTransactions",
                column: "DispatchBinId");

            migrationBuilder.CreateIndex(
                name: "IX_FrozenCrabItems_FrozenBinId",
                schema: "be",
                table: "FrozenCrabItems",
                column: "FrozenBinId");

            migrationBuilder.CreateIndex(
                name: "IX_FrozenBins_CabinetId_Name",
                schema: "be",
                table: "FrozenBins",
                columns: new[] { "CabinetId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FrozenCabinets_FarmingAreaId_Name",
                schema: "be",
                table: "FrozenCabinets",
                columns: new[] { "FarmingAreaId", "Name" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_FrozenCrabItems_FrozenBins_FrozenBinId",
                schema: "be",
                table: "FrozenCrabItems",
                column: "FrozenBinId",
                principalSchema: "be",
                principalTable: "FrozenBins",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_FrozenStorageTransactions_FrozenBins_DispatchBinId",
                schema: "be",
                table: "FrozenStorageTransactions",
                column: "DispatchBinId",
                principalSchema: "be",
                principalTable: "FrozenBins",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_FrozenCrabItems_FrozenBins_FrozenBinId",
                schema: "be",
                table: "FrozenCrabItems");

            migrationBuilder.DropForeignKey(
                name: "FK_FrozenStorageTransactions_FrozenBins_DispatchBinId",
                schema: "be",
                table: "FrozenStorageTransactions");

            migrationBuilder.DropTable(
                name: "FrozenBins",
                schema: "be");

            migrationBuilder.DropTable(
                name: "FrozenCabinets",
                schema: "be");

            migrationBuilder.DropIndex(
                name: "IX_FrozenStorageTransactions_DispatchBinId",
                schema: "be",
                table: "FrozenStorageTransactions");

            migrationBuilder.DropIndex(
                name: "IX_FrozenCrabItems_FrozenBinId",
                schema: "be",
                table: "FrozenCrabItems");

            migrationBuilder.DropColumn(
                name: "DispatchBinId",
                schema: "be",
                table: "FrozenStorageTransactions");

            migrationBuilder.DropColumn(
                name: "DispatchGrade",
                schema: "be",
                table: "FrozenStorageTransactions");

            migrationBuilder.DropColumn(
                name: "FrozenBinId",
                schema: "be",
                table: "FrozenCrabItems");

            migrationBuilder.DropColumn(
                name: "StockedAt",
                schema: "be",
                table: "FrozenCrabItems");
        }
    }
}
