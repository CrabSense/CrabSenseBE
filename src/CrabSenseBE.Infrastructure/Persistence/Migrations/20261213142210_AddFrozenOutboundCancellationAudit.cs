using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddFrozenOutboundCancellationAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CancellationReason",
                schema: "be",
                table: "FrozenStorageTransactions",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CancelledAt",
                schema: "be",
                table: "FrozenStorageTransactions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CancelledByUserId",
                schema: "be",
                table: "FrozenStorageTransactions",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CancellationReason",
                schema: "be",
                table: "FrozenStorageTransactions");

            migrationBuilder.DropColumn(
                name: "CancelledAt",
                schema: "be",
                table: "FrozenStorageTransactions");

            migrationBuilder.DropColumn(
                name: "CancelledByUserId",
                schema: "be",
                table: "FrozenStorageTransactions");
        }
    }
}
