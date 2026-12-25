using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddFrozenDispatchRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "AssignedStaffId",
                schema: "be",
                table: "FrozenStorageTransactions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "DispatchIsSoftshell",
                schema: "be",
                table: "FrozenStorageTransactions",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DispatchRequestId",
                schema: "be",
                table: "FrozenStorageTransactions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "DispatchWholeTypeGroup",
                schema: "be",
                table: "FrozenStorageTransactions",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AssignedStaffId",
                schema: "be",
                table: "FrozenStorageTransactions");

            migrationBuilder.DropColumn(
                name: "DispatchIsSoftshell",
                schema: "be",
                table: "FrozenStorageTransactions");

            migrationBuilder.DropColumn(
                name: "DispatchRequestId",
                schema: "be",
                table: "FrozenStorageTransactions");

            migrationBuilder.DropColumn(
                name: "DispatchWholeTypeGroup",
                schema: "be",
                table: "FrozenStorageTransactions");
        }
    }
}
