using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RasEquipmentObservation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ObservationConfigVersion",
                schema: "be",
                table: "RasEquipment",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ObservationPortId",
                schema: "be",
                table: "RasEquipment",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ObservationConfigVersion",
                schema: "be",
                table: "RasEquipment");

            migrationBuilder.DropColumn(
                name: "ObservationPortId",
                schema: "be",
                table: "RasEquipment");
        }
    }
}
