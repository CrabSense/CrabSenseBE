using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddHarvestLineHarvestedAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Model and snapshot already map HarvestLine.HarvestedAt, but no earlier
            // migration created the physical column. Analytics and operational reports
            // query HarvestLines and fail with 500 until this exists.
            migrationBuilder.Sql("""
                ALTER TABLE be."HarvestLines"
                    ADD COLUMN IF NOT EXISTS "HarvestedAt" timestamp with time zone NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE be."HarvestLines"
                    DROP COLUMN IF EXISTS "HarvestedAt";
                """);
        }
    }
}
