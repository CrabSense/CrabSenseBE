using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CrabSenseBE.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261226090000_AddHarvestAssignmentDisplayName")]
public sealed class AddHarvestAssignmentDisplayName : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER TABLE be."HarvestAssignments"
                ADD COLUMN "DisplayName" character varying(100);

            -- Cố định tên cho nhiệm vụ cũ theo thứ tự giao trong từng khu và phút.
            WITH numbered AS (
                SELECT "Id", "CreatedAt",
                       row_number() OVER (
                           PARTITION BY "FarmingAreaId", date_trunc('minute', "CreatedAt" AT TIME ZONE 'UTC')
                           ORDER BY "CreatedAt", "Id"
                       ) AS seq
                FROM be."HarvestAssignments"
            )
            UPDATE be."HarvestAssignments" AS task
            SET "DisplayName" = 'Thu hoạch cua – ' ||
                to_char(numbered."CreatedAt" AT TIME ZONE 'Asia/Ho_Chi_Minh', 'DD/MM/YYYY HH24:MI') ||
                CASE WHEN seq = 1 THEN '' ELSE ' #' || CASE WHEN seq < 10 THEN '0' ELSE '' END || seq::text END
            FROM numbered
            WHERE task."Id" = numbered."Id";

            CREATE UNIQUE INDEX "IX_HarvestAssignments_FarmingAreaId_DisplayName"
                ON be."HarvestAssignments" ("FarmingAreaId", "DisplayName");

            -- Hỗ trợ bản API cũ còn chạy trong lúc chuyển phiên bản.
            CREATE FUNCTION be.assign_harvest_display_name() RETURNS trigger
            LANGUAGE plpgsql SET search_path = pg_catalog AS $$
            DECLARE
                prefix text;
                next_seq integer;
            BEGIN
                IF NEW."DisplayName" IS NOT NULL THEN
                    RETURN NEW;
                END IF;

                PERFORM pg_advisory_xact_lock(437190, 3);
                prefix := 'Thu hoạch cua – ' ||
                    to_char(NEW."CreatedAt" AT TIME ZONE 'Asia/Ho_Chi_Minh', 'DD/MM/YYYY HH24:MI');

                SELECT COALESCE(max(CASE WHEN "DisplayName" = prefix THEN 1
                                        ELSE substring("DisplayName" from '#([0-9]+)$')::integer END), 0) + 1
                INTO next_seq
                FROM be."HarvestAssignments"
                WHERE "FarmingAreaId" = NEW."FarmingAreaId"
                  AND ("DisplayName" = prefix OR "DisplayName" LIKE prefix || ' #%');

                NEW."DisplayName" := prefix || CASE WHEN next_seq = 1 THEN ''
                    ELSE ' #' || CASE WHEN next_seq < 10 THEN '0' ELSE '' END || next_seq::text END;
                RETURN NEW;
            END;
            $$;

            CREATE TRIGGER "TR_HarvestAssignments_DisplayName"
                BEFORE INSERT ON be."HarvestAssignments"
                FOR EACH ROW EXECUTE FUNCTION be.assign_harvest_display_name();

            ALTER TABLE be."HarvestAssignments" ALTER COLUMN "DisplayName" SET NOT NULL;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            DROP TRIGGER "TR_HarvestAssignments_DisplayName" ON be."HarvestAssignments";
            DROP FUNCTION be.assign_harvest_display_name();
            ALTER TABLE be."HarvestAssignments" DROP COLUMN "DisplayName";
            """);
    }
}
