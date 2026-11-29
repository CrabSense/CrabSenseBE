using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LinkHarvestVoucherToFrozenStorageTransaction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "HarvestVoucherId",
                schema: "be",
                table: "FrozenStorageTransactions",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_FrozenStorageTransactions_HarvestVoucherId",
                schema: "be",
                table: "FrozenStorageTransactions",
                column: "HarvestVoucherId");

            migrationBuilder.AddForeignKey(
                name: "FK_FrozenStorageTransactions_HarvestVouchers_HarvestVoucherId",
                schema: "be",
                table: "FrozenStorageTransactions",
                column: "HarvestVoucherId",
                principalSchema: "be",
                principalTable: "HarvestVouchers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_FrozenStorageTransactions_HarvestVouchers_HarvestVoucherId",
                schema: "be",
                table: "FrozenStorageTransactions");

            migrationBuilder.DropIndex(
                name: "IX_FrozenStorageTransactions_HarvestVoucherId",
                schema: "be",
                table: "FrozenStorageTransactions");

            migrationBuilder.DropColumn(
                name: "HarvestVoucherId",
                schema: "be",
                table: "FrozenStorageTransactions");
        }
    }
}
