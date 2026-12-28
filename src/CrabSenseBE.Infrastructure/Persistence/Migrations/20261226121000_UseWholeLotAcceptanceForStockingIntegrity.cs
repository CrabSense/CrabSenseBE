using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CrabSenseBE.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261226121000_UseWholeLotAcceptanceForStockingIntegrity")]
public sealed class UseWholeLotAcceptanceForStockingIntegrity : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER TABLE be."CrabLotInspectionReports"
              ADD CONSTRAINT "CK_CrabLotInspectionReports_WholeLotIntake"
              CHECK (
                ("AcceptedQuantity" IS NULL AND "HealthyQuantity" IS NULL
                 AND "WeakQuantity" IS NULL AND "InjuredQuantity" IS NULL)
                OR
                ("AcceptedQuantity" IS NOT NULL AND "HealthyQuantity" IS NOT NULL
                 AND "WeakQuantity" IS NOT NULL AND "InjuredQuantity" IS NOT NULL
                 AND "HealthyQuantity" >= 0 AND "WeakQuantity" >= 0 AND "InjuredQuantity" >= 0
                 AND "HealthyQuantity"::bigint + "WeakQuantity" + "InjuredQuantity"
                     = "ActualQuantity"::bigint - "ActualDeadOnArrival"
                 AND "AcceptedQuantity" BETWEEN 0 AND "ActualQuantity" - "ActualDeadOnArrival")
              );

            DO $migration$
            DECLARE
                original text;
                updated text;
                live_expression text := 'report_record."ActualQuantity"::bigint - report_record."ActualDeadOnArrival"::bigint';
                target_expression text := 'COALESCE(report_record."AcceptedQuantity"::bigint, ' ||
                    'CASE WHEN report_record."Result" = ''Good'' THEN ' || live_expression || ' ELSE 0 END)';
            BEGIN
                original := pg_get_functiondef('be.enforce_crab_lot_registration()'::regprocedure);
                updated := regexp_replace(original,
                    'OR report_record\."Result"\s+IS DISTINCT FROM ''Good''',
                    'OR ' || target_expression || ' <= 0');
                IF updated = original THEN
                    RAISE EXCEPTION 'Expected stocking registration result guard is missing.';
                END IF;
                original := updated;
                updated := regexp_replace(original,
                    'report_record\."ActualQuantity"::bigint\s*-\s*report_record\."ActualDeadOnArrival"::bigint;',
                    target_expression || ';');
                IF updated = original THEN
                    RAISE EXCEPTION 'Expected stocking registration target is missing.';
                END IF;
                EXECUTE updated;

                original := pg_get_functiondef('be.enforce_crab_lot_update()'::regprocedure);
                updated := replace(original, 'IF report_record."Result" = ''Good'' THEN',
                    'IF ' || target_expression || ' > 0 THEN');
                IF updated = original THEN
                    RAISE EXCEPTION 'Expected lot update result guard is missing.';
                END IF;
                original := updated;
                updated := regexp_replace(original,
                    'report_record\."ActualQuantity"::bigint\s*-\s*report_record\."ActualDeadOnArrival"::bigint;',
                    target_expression || ';');
                IF updated = original THEN
                    RAISE EXCEPTION 'Expected lot update target is missing.';
                END IF;
                updated := replace(updated, 'ELSIF report_record."Result" = ''Bad'' THEN',
                    'ELSIF report_record."Result" = ''Bad'' OR report_record."AcceptedQuantity" = 0 THEN');
                EXECUTE updated;
            END;
            $migration$;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            DO $migration$
            DECLARE
                definition text;
                live_expression text := 'report_record."ActualQuantity"::bigint - report_record."ActualDeadOnArrival"::bigint';
                target_expression text := 'COALESCE(report_record."AcceptedQuantity"::bigint, ' ||
                    'CASE WHEN report_record."Result" = ''Good'' THEN ' || live_expression || ' ELSE 0 END)';
            BEGIN
                IF EXISTS (SELECT 1 FROM be."CrabLotInspectionReports" WHERE "AcceptedQuantity" IS NOT NULL) THEN
                    RAISE EXCEPTION 'Cannot roll back while recorded whole-lot intake decisions exist.';
                END IF;

                definition := pg_get_functiondef('be.enforce_crab_lot_registration()'::regprocedure);
                definition := replace(definition, 'OR ' || target_expression || ' <= 0',
                    'OR report_record."Result" IS DISTINCT FROM ''Good''');
                EXECUTE replace(definition, target_expression || ';', live_expression || ';');

                definition := pg_get_functiondef('be.enforce_crab_lot_update()'::regprocedure);
                definition := replace(definition, 'IF ' || target_expression || ' > 0 THEN',
                    'IF report_record."Result" = ''Good'' THEN');
                definition := replace(definition, target_expression || ';', live_expression || ';');
                EXECUTE replace(definition,
                    'ELSIF report_record."Result" = ''Bad'' OR report_record."AcceptedQuantity" = 0 THEN',
                    'ELSIF report_record."Result" = ''Bad'' THEN');
            END;
            $migration$;

            ALTER TABLE be."CrabLotInspectionReports"
              DROP CONSTRAINT "CK_CrabLotInspectionReports_WholeLotIntake";
            """);
    }
}
