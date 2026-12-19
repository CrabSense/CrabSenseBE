using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261217160000_AllowPlannedCrabRegistrationBox")]
public partial class AllowPlannedCrabRegistrationBox : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
CREATE OR REPLACE FUNCTION
            be.enforce_crab_lot_registration()
        RETURNS trigger
        LANGUAGE plpgsql
        SECURITY INVOKER
        AS $function$
        DECLARE
            lot_record be."CrabLots"%ROWTYPE;

            inspection_record
                be."CrabLotInspectionAssignments"%ROWTYPE;

            report_record
                be."CrabLotInspectionReports"%ROWTYPE;

            stocking_record
                be."CrabLotStockingAssignments"%ROWTYPE;

            registered_count bigint;

            registration_target bigint;

            has_inspection boolean;

            has_stocking boolean;
        BEGIN
            -- Generic EF updates may include CrabLotId even
            -- when its value has not changed.
            --
            -- Such updates are ordinary lifecycle mutations,
            -- not new registrations.
            IF TG_OP = 'UPDATE' THEN
                IF NEW."CrabLotId" IS NOT DISTINCT FROM
                   OLD."CrabLotId"
                THEN
                    RETURN NEW;
                END IF;

                -- Canonical registration records cannot
                -- leave or enter a lot through reparenting.
                IF EXISTS (
                    SELECT 1
                    FROM be."CrabLotInspectionAssignments" i
                    WHERE i."CrabLotId" IN (
                        OLD."CrabLotId",
                        NEW."CrabLotId"
                    )
                ) OR EXISTS (
                    SELECT 1
                    FROM be."CrabLotStockingAssignments" s
                    WHERE s."CrabLotId" IN (
                        OLD."CrabLotId",
                        NEW."CrabLotId"
                    )
                ) THEN
                    RAISE EXCEPTION
                        'Canonical crab registration records cannot be reassigned to another lot.';
                END IF;
            END IF;

            -- Coordinate registration with concurrent
            -- mutations of the target lot.
            SELECT *
            INTO lot_record
            FROM be."CrabLots"
            WHERE "Id" = NEW."CrabLotId"
            FOR UPDATE;

            IF NOT FOUND THEN
                RAISE EXCEPTION 'CrabLot not found';
            END IF;

            IF lot_record."ClosedAt" IS NOT NULL THEN
                RAISE EXCEPTION 'Crab lot is closed';
            END IF;

            IF lower(trim(lot_record."Status"))
                IN ('cancelled', 'canceled')
            THEN
                RAISE EXCEPTION 'Crab lot is cancelled';
            END IF;

            SELECT *
            INTO inspection_record
            FROM be."CrabLotInspectionAssignments"
            WHERE "CrabLotId" = lot_record."Id";

            has_inspection := FOUND;

            SELECT *
            INTO stocking_record
            FROM be."CrabLotStockingAssignments"
            WHERE "CrabLotId" = lot_record."Id";

            has_stocking := FOUND;

            -- Legacy compatibility applies only when the lot
            -- has no canonical inspection or stocking state.
            IF NOT has_inspection AND NOT has_stocking THEN

                registration_target :=
                    lot_record."Quantity"::bigint
                    - lot_record."DeadOnArrival"::bigint;

            ELSE
                IF NOT has_inspection
                   OR NOT has_stocking
                THEN
                    RAISE EXCEPTION
                        'Canonical registration requires inspection and stocking assignments.';
                END IF;

                IF lot_record."Status" IS DISTINCT FROM
                    'Allocating'
                THEN
                    RAISE EXCEPTION
                        'Canonical registration requires an Allocating lot.';
                END IF;

                IF inspection_record."Status"
                    IS DISTINCT FROM 'Completed'
                THEN
                    RAISE EXCEPTION
                        'Canonical registration requires a completed inspection.';
                END IF;

                IF stocking_record."Status"
                    IS DISTINCT FROM 'InProgress'
                THEN
                    RAISE EXCEPTION
                        'Canonical registration requires an active stocking assignment.';
                END IF;

                IF stocking_record."AssignedByUserId"
                    IS DISTINCT FROM
                    inspection_record."AssignedByUserId"
                THEN
                    RAISE EXCEPTION
                        'The stocking manager does not match the responsible inspection manager.';
                END IF;

                -- Resolve the latest report revision rather
                -- than searching only for an older accepted
                -- report that may no longer be canonical.
                SELECT *
                INTO report_record
                FROM be."CrabLotInspectionReports"
                WHERE "InspectionAssignmentId" =
                    inspection_record."Id"
                ORDER BY "RevisionNumber" DESC
                LIMIT 1;

                IF NOT FOUND THEN
                    RAISE EXCEPTION
                        'Canonical inspection report not found.';
                END IF;

                IF report_record."Id" IS DISTINCT FROM
                    stocking_record."InspectionReportId"
                THEN
                    RAISE EXCEPTION
                        'The stocking assignment references a noncanonical inspection report.';
                END IF;

                IF report_record."Status"
                    IS DISTINCT FROM 'Accepted'
                   OR report_record."Result"
                    IS DISTINCT FROM 'Good'
                THEN
                    RAISE EXCEPTION
                        'Canonical registration requires an Accepted Good inspection report.';
                END IF;

                IF report_record."InspectorUserId"
                    IS DISTINCT FROM
                    inspection_record."InspectorUserId"
                THEN
                    RAISE EXCEPTION
                        'Canonical inspection report identity is inconsistent.';
                END IF;

                IF report_record."ReviewedByUserId"
                    IS DISTINCT FROM
                    inspection_record."AssignedByUserId"
                   OR report_record."ReviewedAt" IS NULL
                THEN
                    RAISE EXCEPTION
                        'Canonical inspection review metadata is invalid.';
                END IF;

                IF report_record."DeclaredQuantity"
                    IS DISTINCT FROM lot_record."Quantity"
                   OR report_record."DeclaredDeadOnArrival"
                    IS DISTINCT FROM lot_record."DeadOnArrival"
                THEN
                    RAISE EXCEPTION
                        'The declared lot quantities do not match the accepted inspection snapshot.';
                END IF;

                IF report_record."ActualQuantity" <= 0
                   OR report_record."ActualDeadOnArrival" < 0
                   OR report_record."ActualDeadOnArrival"
                        >= report_record."ActualQuantity"
                THEN
                    RAISE EXCEPTION
                        'The accepted inspection has an invalid actual live quantity.';
                END IF;

                registration_target :=
                    report_record."ActualQuantity"::bigint
                    - report_record."ActualDeadOnArrival"::bigint;

                IF stocking_record."TargetQuantity"
                    IS DISTINCT FROM registration_target
                THEN
                    RAISE EXCEPTION
                        'The stocking target does not match the accepted inspection live quantity.';
                END IF;

                -- Stocking must have actually started.
                IF stocking_record."StartedAt" IS NULL
                   OR lot_record."StockedAt" IS NULL
                   OR stocking_record."StartedAt"
                        IS DISTINCT FROM lot_record."StockedAt"
                   OR stocking_record."StartedAt"
                        < stocking_record."AssignedAt"
                   OR stocking_record."AssignedAt"
                        < report_record."ReviewedAt"
                THEN
                    RAISE EXCEPTION
                        'Canonical stocking lifecycle timestamps are invalid.';
                END IF;

                -- The execution area must belong to the lot.
                IF NOT EXISTS (
                    SELECT 1
                    FROM be."CrabLotAreas" area_link
                    WHERE area_link."CrabLotId" =
                        lot_record."Id"
                      AND area_link."FarmingAreaId" =
                        stocking_record."FarmingAreaId"
                ) THEN
                    RAISE EXCEPTION
                        'The stocking execution area is not declared for this lot.';
                END IF;

                IF NEW."InitialRegistrationDataVersion" = 2 THEN
                    IF NEW."PlannedStockingBoxId" IS NULL OR NEW."BoxId" IS NOT NULL THEN
                        RAISE EXCEPTION
                            'Pending registration requires a planned box and no physical box.';
                    END IF;
                ELSIF NEW."BoxId" IS NULL THEN
                    RAISE EXCEPTION
                        'Canonical crab registration requires an initial box.';
                END IF;

                -- Verify the physical hierarchy without
                -- depending on the order in which EF writes
                -- the box occupancy flags.
                IF NOT EXISTS (
                    SELECT 1
                    FROM be."Boxes" box
                    INNER JOIN be."FarmingRows" row_record
                        ON row_record."Id" =
                            box."FarmingRowId"
                    INNER JOIN be."FarmingAreas" area
                        ON area."Id" =
                            row_record."FarmingAreaId"
                    WHERE box."Id" = CASE WHEN NEW."InitialRegistrationDataVersion" = 2
                        THEN NEW."PlannedStockingBoxId" ELSE NEW."BoxId" END
                      AND area."Id" =
                        stocking_record."FarmingAreaId"
                      AND row_record."IsActive" = TRUE
                      AND row_record."Status" = 'Active'
                      AND area."IsActive" = TRUE
                      AND area."Status" = 'Active'
                ) THEN
                    RAISE EXCEPTION
                        'The initial box is outside the active stocking execution area.';
                END IF;

                -- Canonical registration is not a terminal
                -- crab lifecycle operation.
                IF NEW."Status" IS DISTINCT FROM 0 THEN
                    RAISE EXCEPTION
                        'A newly registered canonical crab must be Alive.';
                END IF;

                IF NEW."InitialWeightGram" IS NULL
                   OR NEW."InitialWeightGram" <= 0
                   OR NEW."CarapaceWidthMm" IS NULL
                   OR NEW."CarapaceWidthMm" <= 0
                   OR NEW."CarapaceLengthMm" IS NULL
                   OR NEW."CarapaceLengthMm" <= 0
                THEN
                    RAISE EXCEPTION
                        'Canonical registration requires positive initial measurements.';
                END IF;

                IF NEW."Code" IS NULL
                   OR NEW."Code" !~ '^CRAB-[0-9]{4,}$'
                   OR NEW."QrCode" IS DISTINCT FROM
                        ('QR-' || NEW."Code")
                THEN
                    RAISE EXCEPTION
                        'Canonical crab and QR identities are invalid.';
                END IF;
            END IF;

            -- All registered records count toward the target,
            -- including harvested, dead, and archived crabs.
            SELECT COUNT(*)
            INTO registered_count
            FROM be."Crabs"
            WHERE "CrabLotId" = NEW."CrabLotId"
              AND (
                  TG_OP = 'INSERT'
                  OR "Id" <> NEW."Id"
              );

            IF registration_target IS NULL
               OR registration_target <= 0
               OR registered_count + 1 >
                    registration_target
            THEN
                RAISE EXCEPTION 'Crab lot capacity exceeded';
            END IF;

            RETURN NEW;
        END;
        $function$;
""");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
CREATE OR REPLACE FUNCTION
            be.enforce_crab_lot_registration()
        RETURNS trigger
        LANGUAGE plpgsql
        SECURITY INVOKER
        AS $function$
        DECLARE
            lot_record be."CrabLots"%ROWTYPE;

            inspection_record
                be."CrabLotInspectionAssignments"%ROWTYPE;

            report_record
                be."CrabLotInspectionReports"%ROWTYPE;

            stocking_record
                be."CrabLotStockingAssignments"%ROWTYPE;

            registered_count bigint;

            registration_target bigint;

            has_inspection boolean;

            has_stocking boolean;
        BEGIN
            -- Generic EF updates may include CrabLotId even
            -- when its value has not changed.
            --
            -- Such updates are ordinary lifecycle mutations,
            -- not new registrations.
            IF TG_OP = 'UPDATE' THEN
                IF NEW."CrabLotId" IS NOT DISTINCT FROM
                   OLD."CrabLotId"
                THEN
                    RETURN NEW;
                END IF;

                -- Canonical registration records cannot
                -- leave or enter a lot through reparenting.
                IF EXISTS (
                    SELECT 1
                    FROM be."CrabLotInspectionAssignments" i
                    WHERE i."CrabLotId" IN (
                        OLD."CrabLotId",
                        NEW."CrabLotId"
                    )
                ) OR EXISTS (
                    SELECT 1
                    FROM be."CrabLotStockingAssignments" s
                    WHERE s."CrabLotId" IN (
                        OLD."CrabLotId",
                        NEW."CrabLotId"
                    )
                ) THEN
                    RAISE EXCEPTION
                        'Canonical crab registration records cannot be reassigned to another lot.';
                END IF;
            END IF;

            -- Coordinate registration with concurrent
            -- mutations of the target lot.
            SELECT *
            INTO lot_record
            FROM be."CrabLots"
            WHERE "Id" = NEW."CrabLotId"
            FOR UPDATE;

            IF NOT FOUND THEN
                RAISE EXCEPTION 'CrabLot not found';
            END IF;

            IF lot_record."ClosedAt" IS NOT NULL THEN
                RAISE EXCEPTION 'Crab lot is closed';
            END IF;

            IF lower(trim(lot_record."Status"))
                IN ('cancelled', 'canceled')
            THEN
                RAISE EXCEPTION 'Crab lot is cancelled';
            END IF;

            SELECT *
            INTO inspection_record
            FROM be."CrabLotInspectionAssignments"
            WHERE "CrabLotId" = lot_record."Id";

            has_inspection := FOUND;

            SELECT *
            INTO stocking_record
            FROM be."CrabLotStockingAssignments"
            WHERE "CrabLotId" = lot_record."Id";

            has_stocking := FOUND;

            -- Legacy compatibility applies only when the lot
            -- has no canonical inspection or stocking state.
            IF NOT has_inspection AND NOT has_stocking THEN

                registration_target :=
                    lot_record."Quantity"::bigint
                    - lot_record."DeadOnArrival"::bigint;

            ELSE
                IF NOT has_inspection
                   OR NOT has_stocking
                THEN
                    RAISE EXCEPTION
                        'Canonical registration requires inspection and stocking assignments.';
                END IF;

                IF lot_record."Status" IS DISTINCT FROM
                    'Allocating'
                THEN
                    RAISE EXCEPTION
                        'Canonical registration requires an Allocating lot.';
                END IF;

                IF inspection_record."Status"
                    IS DISTINCT FROM 'Completed'
                THEN
                    RAISE EXCEPTION
                        'Canonical registration requires a completed inspection.';
                END IF;

                IF stocking_record."Status"
                    IS DISTINCT FROM 'InProgress'
                THEN
                    RAISE EXCEPTION
                        'Canonical registration requires an active stocking assignment.';
                END IF;

                IF stocking_record."AssignedByUserId"
                    IS DISTINCT FROM
                    inspection_record."AssignedByUserId"
                THEN
                    RAISE EXCEPTION
                        'The stocking manager does not match the responsible inspection manager.';
                END IF;

                -- Resolve the latest report revision rather
                -- than searching only for an older accepted
                -- report that may no longer be canonical.
                SELECT *
                INTO report_record
                FROM be."CrabLotInspectionReports"
                WHERE "InspectionAssignmentId" =
                    inspection_record."Id"
                ORDER BY "RevisionNumber" DESC
                LIMIT 1;

                IF NOT FOUND THEN
                    RAISE EXCEPTION
                        'Canonical inspection report not found.';
                END IF;

                IF report_record."Id" IS DISTINCT FROM
                    stocking_record."InspectionReportId"
                THEN
                    RAISE EXCEPTION
                        'The stocking assignment references a noncanonical inspection report.';
                END IF;

                IF report_record."Status"
                    IS DISTINCT FROM 'Accepted'
                   OR report_record."Result"
                    IS DISTINCT FROM 'Good'
                THEN
                    RAISE EXCEPTION
                        'Canonical registration requires an Accepted Good inspection report.';
                END IF;

                IF report_record."InspectorUserId"
                    IS DISTINCT FROM
                    inspection_record."InspectorUserId"
                THEN
                    RAISE EXCEPTION
                        'Canonical inspection report identity is inconsistent.';
                END IF;

                IF report_record."ReviewedByUserId"
                    IS DISTINCT FROM
                    inspection_record."AssignedByUserId"
                   OR report_record."ReviewedAt" IS NULL
                THEN
                    RAISE EXCEPTION
                        'Canonical inspection review metadata is invalid.';
                END IF;

                IF report_record."DeclaredQuantity"
                    IS DISTINCT FROM lot_record."Quantity"
                   OR report_record."DeclaredDeadOnArrival"
                    IS DISTINCT FROM lot_record."DeadOnArrival"
                THEN
                    RAISE EXCEPTION
                        'The declared lot quantities do not match the accepted inspection snapshot.';
                END IF;

                IF report_record."ActualQuantity" <= 0
                   OR report_record."ActualDeadOnArrival" < 0
                   OR report_record."ActualDeadOnArrival"
                        >= report_record."ActualQuantity"
                THEN
                    RAISE EXCEPTION
                        'The accepted inspection has an invalid actual live quantity.';
                END IF;

                registration_target :=
                    report_record."ActualQuantity"::bigint
                    - report_record."ActualDeadOnArrival"::bigint;

                IF stocking_record."TargetQuantity"
                    IS DISTINCT FROM registration_target
                THEN
                    RAISE EXCEPTION
                        'The stocking target does not match the accepted inspection live quantity.';
                END IF;

                -- Stocking must have actually started.
                IF stocking_record."StartedAt" IS NULL
                   OR lot_record."StockedAt" IS NULL
                   OR stocking_record."StartedAt"
                        IS DISTINCT FROM lot_record."StockedAt"
                   OR stocking_record."StartedAt"
                        < stocking_record."AssignedAt"
                   OR stocking_record."AssignedAt"
                        < report_record."ReviewedAt"
                THEN
                    RAISE EXCEPTION
                        'Canonical stocking lifecycle timestamps are invalid.';
                END IF;

                -- The execution area must belong to the lot.
                IF NOT EXISTS (
                    SELECT 1
                    FROM be."CrabLotAreas" area_link
                    WHERE area_link."CrabLotId" =
                        lot_record."Id"
                      AND area_link."FarmingAreaId" =
                        stocking_record."FarmingAreaId"
                ) THEN
                    RAISE EXCEPTION
                        'The stocking execution area is not declared for this lot.';
                END IF;

                IF NEW."BoxId" IS NULL THEN
                    RAISE EXCEPTION
                        'Canonical crab registration requires an initial box.';
                END IF;

                -- Verify the physical hierarchy without
                -- depending on the order in which EF writes
                -- the box occupancy flags.
                IF NOT EXISTS (
                    SELECT 1
                    FROM be."Boxes" box
                    INNER JOIN be."FarmingRows" row_record
                        ON row_record."Id" =
                            box."FarmingRowId"
                    INNER JOIN be."FarmingAreas" area
                        ON area."Id" =
                            row_record."FarmingAreaId"
                    WHERE box."Id" = NEW."BoxId"
                      AND area."Id" =
                        stocking_record."FarmingAreaId"
                      AND row_record."IsActive" = TRUE
                      AND row_record."Status" = 'Active'
                      AND area."IsActive" = TRUE
                      AND area."Status" = 'Active'
                ) THEN
                    RAISE EXCEPTION
                        'The initial box is outside the active stocking execution area.';
                END IF;

                -- Canonical registration is not a terminal
                -- crab lifecycle operation.
                IF NEW."Status" IS DISTINCT FROM 0 THEN
                    RAISE EXCEPTION
                        'A newly registered canonical crab must be Alive.';
                END IF;

                IF NEW."InitialWeightGram" IS NULL
                   OR NEW."InitialWeightGram" <= 0
                   OR NEW."CarapaceWidthMm" IS NULL
                   OR NEW."CarapaceWidthMm" <= 0
                   OR NEW."CarapaceLengthMm" IS NULL
                   OR NEW."CarapaceLengthMm" <= 0
                THEN
                    RAISE EXCEPTION
                        'Canonical registration requires positive initial measurements.';
                END IF;

                IF NEW."Code" IS NULL
                   OR NEW."Code" !~ '^CRAB-[0-9]{4,}$'
                   OR NEW."QrCode" IS DISTINCT FROM
                        ('QR-' || NEW."Code")
                THEN
                    RAISE EXCEPTION
                        'Canonical crab and QR identities are invalid.';
                END IF;
            END IF;

            -- All registered records count toward the target,
            -- including harvested, dead, and archived crabs.
            SELECT COUNT(*)
            INTO registered_count
            FROM be."Crabs"
            WHERE "CrabLotId" = NEW."CrabLotId"
              AND (
                  TG_OP = 'INSERT'
                  OR "Id" <> NEW."Id"
              );

            IF registration_target IS NULL
               OR registration_target <= 0
               OR registered_count + 1 >
                    registration_target
            THEN
                RAISE EXCEPTION 'Crab lot capacity exceeded';
            END IF;

            RETURN NEW;
        END;
        $function$;
""");
    }
}

