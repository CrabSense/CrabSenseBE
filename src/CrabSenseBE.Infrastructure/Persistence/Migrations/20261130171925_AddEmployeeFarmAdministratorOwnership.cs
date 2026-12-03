using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEmployeeFarmAdministratorOwnership : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_FarmingAreaAdministrators_AppUsers_UserId",
                schema: "be",
                table: "FarmingAreaAdministrators");

            migrationBuilder.AddColumn<Guid>(
                name: "OwningFarmAdministratorId",
                schema: "be",
                table: "AppUsers",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_AppUsers_OwningFarmAdministratorId",
                schema: "be",
                table: "AppUsers",
                column: "OwningFarmAdministratorId");

            migrationBuilder.AddForeignKey(
                name: "FK_AppUsers_AppUsers_OwningFarmAdministratorId",
                schema: "be",
                table: "AppUsers",
                column: "OwningFarmAdministratorId",
                principalSchema: "be",
                principalTable: "AppUsers",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_FarmingAreaAdministrators_AppUsers_UserId",
                schema: "be",
                table: "FarmingAreaAdministrators",
                column: "UserId",
                principalSchema: "be",
                principalTable: "AppUsers",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AppUsers_AppUsers_OwningFarmAdministratorId",
                schema: "be",
                table: "AppUsers");

            migrationBuilder.DropForeignKey(
                name: "FK_FarmingAreaAdministrators_AppUsers_UserId",
                schema: "be",
                table: "FarmingAreaAdministrators");

            migrationBuilder.DropIndex(
                name: "IX_AppUsers_OwningFarmAdministratorId",
                schema: "be",
                table: "AppUsers");

            migrationBuilder.DropColumn(
                name: "OwningFarmAdministratorId",
                schema: "be",
                table: "AppUsers");

            migrationBuilder.AddForeignKey(
                name: "FK_FarmingAreaAdministrators_AppUsers_UserId",
                schema: "be",
                table: "FarmingAreaAdministrators",
                column: "UserId",
                principalSchema: "be",
                principalTable: "AppUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
