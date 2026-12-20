using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCrabLotTransportation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(name: "TransportationMethod", schema: "be", table: "CrabLots", type: "character varying(32)", maxLength: 32, nullable: true);
            migrationBuilder.AddColumn<string>(name: "OtherTransportationMethod", schema: "be", table: "CrabLots", type: "character varying(128)", maxLength: 128, nullable: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "OtherTransportationMethod", schema: "be", table: "CrabLots");
            migrationBuilder.DropColumn(name: "TransportationMethod", schema: "be", table: "CrabLots");
        }
    }
}
