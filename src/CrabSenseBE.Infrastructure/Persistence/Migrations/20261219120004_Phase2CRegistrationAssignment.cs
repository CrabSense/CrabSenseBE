using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Phase2CRegistrationAssignment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "InitialStockingAssignmentId",
                schema: "be",
                table: "Crabs",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Crabs_InitialStockingAssignmentId",
                schema: "be",
                table: "Crabs",
                column: "InitialStockingAssignmentId");

            migrationBuilder.AddForeignKey(
                name: "FK_Crabs_CrabLotStockingAssignments_InitialStockingAssignmentId",
                schema: "be",
                table: "Crabs",
                column: "InitialStockingAssignmentId",
                principalSchema: "be",
                principalTable: "CrabLotStockingAssignments",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Crabs_CrabLotStockingAssignments_InitialStockingAssignmentId",
                schema: "be",
                table: "Crabs");

            migrationBuilder.DropIndex(
                name: "IX_Crabs_InitialStockingAssignmentId",
                schema: "be",
                table: "Crabs");

            migrationBuilder.DropColumn(
                name: "InitialStockingAssignmentId",
                schema: "be",
                table: "Crabs");
        }
    }
}
