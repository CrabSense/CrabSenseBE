using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

// 2026-12-05 21:45 (+07): báo chết chờ quản lý xác nhận.
namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddMortalityConfirmation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ConfirmationStatus",
                schema: "be",
                table: "CrabMortalityRecords",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Confirmed");

            migrationBuilder.AddColumn<Guid>(
                name: "ConfirmedBy",
                schema: "be",
                table: "CrabMortalityRecords",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ConfirmedAt",
                schema: "be",
                table: "CrabMortalityRecords",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ConfirmationStatus",
                schema: "be",
                table: "CrabMortalityRecords");

            migrationBuilder.DropColumn(
                name: "ConfirmedBy",
                schema: "be",
                table: "CrabMortalityRecords");

            migrationBuilder.DropColumn(
                name: "ConfirmedAt",
                schema: "be",
                table: "CrabMortalityRecords");
        }
    }
}
