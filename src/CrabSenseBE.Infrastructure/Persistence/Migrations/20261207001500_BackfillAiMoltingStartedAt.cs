using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CrabSenseBE.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261207001500_BackfillAiMoltingStartedAt")]
public sealed class BackfillAiMoltingStartedAt : Migration
{
    protected override void Up(MigrationBuilder migration) => migration.Sql("""
        -- The old ray handler changed UpdatedAt immediately after recording the AI detection.
        -- Migrate matching state changes only, so manual molting records keep their semantics.
        WITH inferred_cycles AS (
            SELECT DISTINCT ON (c."Id") c."Id", d."DetectedAt"
            FROM be."Crabs" c
            JOIN be."AiDetections" d ON d."CrabId" = c."Id" AND d."BoxId" = c."BoxId"
            WHERE c."Status" = 1
              AND c."MoltingStartedAt" IS NULL
              AND d."Status" = 'completed'
              AND d."DetectionType" = 'molt'
              AND d."ResultJson" LIKE '%"source":"crab-molting-detection-ai"%'
              AND c."UpdatedAt" BETWEEN d."DetectedAt" AND d."DetectedAt" + interval '10 seconds'
              AND (c."MoltedAt" IS NULL OR c."MoltedAt" < d."DetectedAt")
              AND NOT EXISTS (
                  SELECT 1
                  FROM be."CrabStatusHistories" h
                  WHERE h."CrabId" = c."Id"
                    AND h."ChangedAt" >= d."DetectedAt"
              )
            ORDER BY c."Id", d."DetectedAt" DESC
        )
        UPDATE be."Crabs" c
        SET "MoltingStartedAt" = cycle."DetectedAt"
        FROM inferred_cycles cycle
        WHERE c."Id" = cycle."Id";
        """);

    // The schema is unchanged. A subsequent cycle may have replaced an inferred timestamp.
    protected override void Down(MigrationBuilder migration) { }
}
