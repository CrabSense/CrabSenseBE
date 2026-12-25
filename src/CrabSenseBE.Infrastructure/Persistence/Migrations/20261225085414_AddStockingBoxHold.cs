using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddStockingBoxHold : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "StockingHoldAssignmentId",
                schema: "be",
                table: "Boxes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "StockingHoldExpiresAt",
                schema: "be",
                table: "Boxes",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "StockingHoldId",
                schema: "be",
                table: "Boxes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "StockingHoldStaffId",
                schema: "be",
                table: "Boxes",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "StockingHoldAssignmentId",
                schema: "be",
                table: "Boxes");

            migrationBuilder.DropColumn(
                name: "StockingHoldExpiresAt",
                schema: "be",
                table: "Boxes");

            migrationBuilder.DropColumn(
                name: "StockingHoldId",
                schema: "be",
                table: "Boxes");

            migrationBuilder.DropColumn(
                name: "StockingHoldStaffId",
                schema: "be",
                table: "Boxes");
        }
    }
}
