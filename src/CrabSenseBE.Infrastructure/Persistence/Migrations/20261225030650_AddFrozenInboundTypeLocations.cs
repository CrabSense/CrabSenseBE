using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddFrozenInboundTypeLocations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "HardshellStorageLocation",
                schema: "be",
                table: "FrozenStorageTransactions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SoftshellStorageLocation",
                schema: "be",
                table: "FrozenStorageTransactions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InboundStorageLocation",
                schema: "be",
                table: "FrozenCrabItems",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "HardshellStorageLocation",
                schema: "be",
                table: "FrozenStorageTransactions");

            migrationBuilder.DropColumn(
                name: "SoftshellStorageLocation",
                schema: "be",
                table: "FrozenStorageTransactions");

            migrationBuilder.DropColumn(
                name: "InboundStorageLocation",
                schema: "be",
                table: "FrozenCrabItems");
        }
    }
}
