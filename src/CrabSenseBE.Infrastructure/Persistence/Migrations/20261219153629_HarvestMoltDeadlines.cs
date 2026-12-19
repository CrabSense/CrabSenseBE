using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HarvestMoltDeadlines : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {

            migrationBuilder.AddColumn<DateTime>(
                name: "ExpiredAtUtc",
                schema: "be",
                table: "HarvestAssignmentLines",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LastReminderMinutes",
                schema: "be",
                table: "HarvestAssignmentLines",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "MoltDeadlineUtc",
                schema: "be",
                table: "HarvestAssignmentLines",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_HarvestAssignmentLines_MoltDeadlineUtc",
                schema: "be",
                table: "HarvestAssignmentLines",
                column: "MoltDeadlineUtc");

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_HarvestAssignmentLines_MoltDeadlineUtc",
                schema: "be",
                table: "HarvestAssignmentLines");

            migrationBuilder.DropColumn(
                name: "ExpiredAtUtc",
                schema: "be",
                table: "HarvestAssignmentLines");

            migrationBuilder.DropColumn(
                name: "LastReminderMinutes",
                schema: "be",
                table: "HarvestAssignmentLines");

            migrationBuilder.DropColumn(
                name: "MoltDeadlineUtc",
                schema: "be",
                table: "HarvestAssignmentLines");

        }
    }
}
