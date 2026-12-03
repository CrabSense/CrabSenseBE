using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Reconciles physical database integrity protections required
    /// by canonical crab registration and box allocation.
    ///
    /// Existing compatible database objects are preserved.
    /// Conflicting objects and historical data violations cause
    /// the migration to fail without automatic data repair.
    /// </summary>
    public partial class ReconcileCrabRegistrationIntegrity : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            ApplyHistoricalDataPreflight(migrationBuilder);

            ReconcileUniqueIndex(
                migrationBuilder,
                tableName: "Crabs",
                indexName: "UX_Crabs_QrCode",
                columnName: "QrCode",
                predicate: "\"QrCode\" IS NOT NULL");

            ReconcileUniqueIndex(
                migrationBuilder,
                tableName: "QrCodes",
                indexName: "UX_QrCodes_Code",
                columnName: "Code");

            ReconcileUniqueIndex(
                migrationBuilder,
                tableName: "CrabBoxAllocations",
                indexName: "UX_CrabBoxAllocations_OpenBox",
                columnName: "BoxId",
                predicate: "\"EndTime\" IS NULL");

            ReconcileUniqueIndex(
                migrationBuilder,
                tableName: "CrabBoxAllocations",
                indexName: "UX_CrabBoxAllocations_OpenCrab",
                columnName: "CrabId",
                predicate: "\"EndTime\" IS NULL");

            ReconcileUniqueIndex(
                migrationBuilder,
                tableName: "CrabLots",
                indexName: "IX_CrabLots_LotCode",
                columnName: "LotCode");

            ReconcileQrCodeCrabForeignKey(migrationBuilder);

            // Reconcile existing business enforcement functions
            // without removing their established trigger bindings.
            ReconcileCanonicalRegistrationTrigger(migrationBuilder);

            ReconcileCanonicalLotUpdateTrigger(migrationBuilder);

            // Preserve the historical population used to calculate
            // canonical registration progress.
            ApplyCanonicalRegistrationHistoryProtection(migrationBuilder);
        }

        /// <summary>
        /// Validates existing data before creating or reconciling
        /// database integrity objects.
        /// </summary>
        private static void ApplyHistoricalDataPreflight(
            MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DO $migration$
                BEGIN
                    IF EXISTS (
                        SELECT 1
                        FROM be."Crabs"
                        WHERE "QrCode" IS NOT NULL
                        GROUP BY "QrCode"
                        HAVING COUNT(*) > 1
                    ) THEN
                        RAISE EXCEPTION
                            'WF-01 STEP 07: Duplicate individual crab QR codes require manual reconciliation.';
                    END IF;

                    IF EXISTS (
                        SELECT 1
                        FROM be."QrCodes"
                        GROUP BY "Code"
                        HAVING COUNT(*) > 1
                    ) THEN
                        RAISE EXCEPTION
                            'WF-01 STEP 07: Duplicate traceability QR codes require manual reconciliation.';
                    END IF;

                    IF EXISTS (
                        SELECT 1
                        FROM be."CrabBoxAllocations"
                        WHERE "EndTime" IS NULL
                        GROUP BY "BoxId"
                        HAVING COUNT(*) > 1
                    ) THEN
                        RAISE EXCEPTION
                            'WF-01 STEP 07: A box has multiple open allocations.';
                    END IF;

                    IF EXISTS (
                        SELECT 1
                        FROM be."CrabBoxAllocations"
                        WHERE "EndTime" IS NULL
                        GROUP BY "CrabId"
                        HAVING COUNT(*) > 1
                    ) THEN
                        RAISE EXCEPTION
                            'WF-01 STEP 07: A crab has multiple open allocations.';
                    END IF;

                    IF EXISTS (
                        SELECT 1
                        FROM be."CrabLots"
                        GROUP BY "LotCode"
                        HAVING COUNT(*) > 1
                    ) THEN
                        RAISE EXCEPTION
                            'WF-01 STEP 07: Duplicate crab lot codes require manual reconciliation.';
                    END IF;

                    IF EXISTS (
                        SELECT 1
                        FROM be."QrCodes" qr
                        LEFT JOIN be."Crabs" crab
                            ON crab."Id" = qr."CrabId"
                        WHERE qr."CrabId" IS NOT NULL
                          AND crab."Id" IS NULL
                    ) THEN
                        RAISE EXCEPTION
                            'WF-01 STEP 07: Orphan QR-to-crab references require manual reconciliation.';
                    END IF;
                END
                $migration$;
                """);
        }

        /// <summary>
        /// Creates a missing unique index or verifies that an
        /// existing same-name index has the required definition.
        ///
        /// All identifiers and predicates originate from fixed
        /// migration-owned constants, never external input.
        /// </summary>
        private static void ReconcileUniqueIndex(
            MigrationBuilder migrationBuilder,
            string tableName,
            string indexName,
            string columnName,
            string predicate = null)
        {
            var expectedPredicateSql = predicate is null
                ? "NULL"
                : $"'{predicate}'";

            var whereClause = predicate is null
                ? string.Empty
                : $" WHERE {predicate}";

            migrationBuilder.Sql(
                $$"""
                DO $migration$
                DECLARE
                    target_table oid :=
                        to_regclass('be."{{tableName}}"');

                    existing_index oid :=
                        to_regclass('be."{{indexName}}"');

                    expected_predicate text :=
                        {{expectedPredicateSql}};

                    actual_predicate text;

                    is_compatible boolean := false;
                BEGIN
                    IF target_table IS NULL THEN
                        RAISE EXCEPTION
                            'WF-01 STEP 07: Required table {{tableName}} does not exist.';
                    END IF;

                    IF existing_index IS NULL THEN
                        CREATE UNIQUE INDEX "{{indexName}}"
                        ON be."{{tableName}}" ("{{columnName}}"){{whereClause}};

                        existing_index :=
                            to_regclass('be."{{indexName}}"');
                    END IF;

                    SELECT
                        i.indrelid = target_table
                        AND cls.relkind = 'i'
                        AND am.amname = 'btree'
                        AND i.indisunique
                        AND i.indisvalid
                        AND i.indisready
                        AND i.indislive
                        AND i.indimmediate
                        AND NOT i.indisprimary
                        AND NOT i.indisexclusion
                        AND NOT i.indnullsnotdistinct
                        AND i.indnatts = 1
                        AND i.indnkeyatts = 1
                        AND i.indexprs IS NULL
                        AND i.indkey[0] = attr.attnum
                        AND i.indoption[0] = 0
                        AND i.indcollation[0] = attr.attcollation
                        AND opc.opcdefault,
                        pg_get_expr(i.indpred, i.indrelid)
                    INTO
                        is_compatible,
                        actual_predicate
                    FROM pg_index i
                    JOIN pg_class cls
                        ON cls.oid = i.indexrelid
                    JOIN pg_am am
                        ON am.oid = cls.relam
                    JOIN pg_attribute attr
                        ON attr.attrelid = target_table
                       AND attr.attname = '{{columnName}}'
                       AND NOT attr.attisdropped
                    JOIN pg_opclass opc
                        ON opc.oid = i.indclass[0]
                       AND opc.opcmethod = am.oid
                    WHERE i.indexrelid = existing_index;

                    IF NOT COALESCE(is_compatible, false) THEN
                        RAISE EXCEPTION
                            'WF-01 STEP 07: Index {{indexName}} has an incompatible definition.';
                    END IF;

                    IF expected_predicate IS NULL THEN
                        IF actual_predicate IS NOT NULL THEN
                            RAISE EXCEPTION
                                'WF-01 STEP 07: Index {{indexName}} must not be partial.';
                        END IF;
                    ELSE
                        IF actual_predicate IS NULL
                           OR regexp_replace(
                               actual_predicate,
                               '[()[:space:]]',
                               '',
                               'g'
                           ) IS DISTINCT FROM regexp_replace(
                               expected_predicate,
                               '[()[:space:]]',
                               '',
                               'g'
                           )
                        THEN
                            RAISE EXCEPTION
                                'WF-01 STEP 07: Index {{indexName}} has an incompatible predicate.';
                        END IF;
                    END IF;
                END
                $migration$;
                """);
        }

        /// <summary>
        /// Restores the optional QR-to-crab relationship when
        /// absent and preserves an existing compatible constraint.
        /// </summary>
        private static void ReconcileQrCodeCrabForeignKey(
            MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DO $migration$
                DECLARE
                    qr_table oid :=
                        'be."QrCodes"'::regclass;

                    crab_table oid :=
                        'be."Crabs"'::regclass;

                    qr_crab_column smallint;

                    crab_id_column smallint;

                    existing_constraint oid;

                    is_compatible boolean := false;
                BEGIN
                    SELECT attnum
                    INTO qr_crab_column
                    FROM pg_attribute
                    WHERE attrelid = qr_table
                      AND attname = 'CrabId'
                      AND NOT attisdropped;

                    SELECT attnum
                    INTO crab_id_column
                    FROM pg_attribute
                    WHERE attrelid = crab_table
                      AND attname = 'Id'
                      AND NOT attisdropped;

                    IF qr_crab_column IS NULL
                       OR crab_id_column IS NULL
                    THEN
                        RAISE EXCEPTION
                            'WF-01 STEP 07: Required QR foreign key columns are missing.';
                    END IF;

                    SELECT oid
                    INTO existing_constraint
                    FROM pg_constraint
                    WHERE conrelid = qr_table
                      AND conname = 'FK_QrCodes_Crabs_CrabId';

                    IF existing_constraint IS NULL THEN

                        -- Do not add a second relationship when
                        -- another foreign key already uses CrabId.
                        IF EXISTS (
                            SELECT 1
                            FROM pg_constraint
                            WHERE conrelid = qr_table
                              AND contype = 'f'
                              AND qr_crab_column = ANY(conkey)
                        ) THEN
                            RAISE EXCEPTION
                                'WF-01 STEP 07: An alternate QR CrabId foreign key exists. Manual schema review is required.';
                        END IF;

                        ALTER TABLE be."QrCodes"
                        ADD CONSTRAINT "FK_QrCodes_Crabs_CrabId"
                        FOREIGN KEY ("CrabId")
                        REFERENCES be."Crabs" ("Id")
                        ON UPDATE NO ACTION
                        ON DELETE NO ACTION
                        NOT DEFERRABLE;

                        SELECT oid
                        INTO existing_constraint
                        FROM pg_constraint
                        WHERE conrelid = qr_table
                          AND conname = 'FK_QrCodes_Crabs_CrabId';
                    END IF;

                    SELECT
                        contype = 'f'
                        AND conrelid = qr_table
                        AND confrelid = crab_table
                        AND conkey =
                            ARRAY[qr_crab_column]::smallint[]
                        AND confkey =
                            ARRAY[crab_id_column]::smallint[]
                        AND confupdtype = 'a'
                        AND confdeltype = 'a'
                        AND confmatchtype = 's'
                        AND convalidated
                        AND NOT condeferrable
                        AND NOT condeferred
                    INTO is_compatible
                    FROM pg_constraint
                    WHERE oid = existing_constraint;

                    IF NOT COALESCE(is_compatible, false) THEN
                        RAISE EXCEPTION
                            'WF-01 STEP 07: Existing QR-to-crab foreign key is incompatible.';
                    END IF;

                    IF EXISTS (
                        SELECT 1
                        FROM pg_constraint
                        WHERE conrelid = qr_table
                          AND contype = 'f'
                          AND qr_crab_column = ANY(conkey)
                          AND oid <> existing_constraint
                    ) THEN
                        RAISE EXCEPTION
                            'WF-01 STEP 07: Conflicting QR CrabId foreign keys detected.';
                    END IF;
                END
                $migration$;
                """);
        }

        /// <summary>
/// Reconciles the existing registration trigger with
/// canonical accepted inspection and stocking authorization.
///
/// Legacy lots retain their declared quantity limit.
/// Canonical lots must never fall back to legacy capacity.
/// </summary>
private static void ReconcileCanonicalRegistrationTrigger(
    MigrationBuilder migrationBuilder)
{
    migrationBuilder.Sql(
        """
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



/// <summary>
/// Preserves legacy lot quantity enforcement while
/// supporting canonical accepted inspection quantities.
///
/// Accepted inbound snapshots remain immutable.
/// Closing a lot still requires an accurate registration
/// count snapshot.
/// </summary>
private static void ReconcileCanonicalLotUpdateTrigger(
    MigrationBuilder migrationBuilder)
{
    migrationBuilder.Sql(
        """
        CREATE OR REPLACE FUNCTION
            be.enforce_crab_lot_update()
        RETURNS trigger
        LANGUAGE plpgsql
        SECURITY INVOKER
        AS $function$
        DECLARE
            inspection_record
                be."CrabLotInspectionAssignments"%ROWTYPE;

            report_record
                be."CrabLotInspectionReports"%ROWTYPE;

            stocking_record
                be."CrabLotStockingAssignments"%ROWTYPE;

            registered_count bigint;

            registration_target bigint;

            has_inspection boolean;

            has_report boolean := false;

            has_stocking boolean;
        BEGIN
            IF NEW."Quantity" IS NULL
               OR NEW."Quantity" <= 0
               OR NEW."DeadOnArrival" IS NULL
               OR NEW."DeadOnArrival" < 0
               OR NEW."DeadOnArrival" > NEW."Quantity"
            THEN
                RAISE EXCEPTION
                    'Declared crab lot quantities are invalid.';
            END IF;

            SELECT COUNT(*)
            INTO registered_count
            FROM be."Crabs"
            WHERE "CrabLotId" = NEW."Id";

            SELECT *
            INTO inspection_record
            FROM be."CrabLotInspectionAssignments"
            WHERE "CrabLotId" = NEW."Id";

            has_inspection := FOUND;

            SELECT *
            INTO stocking_record
            FROM be."CrabLotStockingAssignments"
            WHERE "CrabLotId" = NEW."Id";

            has_stocking := FOUND;

            IF NOT has_inspection AND NOT has_stocking THEN

                -- Preserve the original legacy capacity rule.
                registration_target :=
                    NEW."Quantity"::bigint
                    - NEW."DeadOnArrival"::bigint;

                IF registered_count > registration_target THEN
                    RAISE EXCEPTION
                        'Quantity cannot be lower than registered crabs plus DeadOnArrival';
                END IF;

            ELSE
                IF NOT has_inspection THEN
                    RAISE EXCEPTION
                        'Canonical stocking exists without an inspection assignment.';
                END IF;

                SELECT *
                INTO report_record
                FROM be."CrabLotInspectionReports"
                WHERE "InspectionAssignmentId" =
                    inspection_record."Id"
                ORDER BY "RevisionNumber" DESC
                LIMIT 1;

                has_report := FOUND;

                -- Before inspection acceptance, preserve
                -- existing inbound workflow operations.
                -- Registration must remain unavailable.
                IF NOT has_report
                   OR report_record."Status"
                        IS DISTINCT FROM 'Accepted'
                THEN
                    IF has_stocking OR registered_count > 0 THEN
                        RAISE EXCEPTION
                            'Canonical lot contains registration state without an accepted inspection.';
                    END IF;

                ELSE
                    IF inspection_record."Status"
                        IS DISTINCT FROM 'Completed'
                    THEN
                        RAISE EXCEPTION
                            'Accepted inspection assignment is not completed.';
                    END IF;

                    -- Accepted inspection snapshots are
                    -- historical inbound facts.
                    IF NEW."Quantity" IS DISTINCT FROM
                        report_record."DeclaredQuantity"
                       OR NEW."DeadOnArrival" IS DISTINCT FROM
                        report_record."DeclaredDeadOnArrival"
                    THEN
                        RAISE EXCEPTION
                            'Accepted declared lot quantities cannot be modified.';
                    END IF;

                    IF report_record."Result" = 'Good' THEN

                        registration_target :=
                            report_record."ActualQuantity"::bigint
                            - report_record."ActualDeadOnArrival"::bigint;

                        IF registration_target IS NULL
                           OR registration_target <= 0
                        THEN
                            RAISE EXCEPTION
                                'Accepted inspection target is invalid.';
                        END IF;

                        IF registered_count >
                            registration_target
                        THEN
                            RAISE EXCEPTION
                                'Registered quantity exceeds the accepted inspection target.';
                        END IF;

                        IF has_stocking THEN
                            IF stocking_record."InspectionReportId"
                                IS DISTINCT FROM report_record."Id"
                               OR stocking_record."TargetQuantity"
                                IS DISTINCT FROM registration_target
                            THEN
                                RAISE EXCEPTION
                                    'Canonical stocking target is inconsistent.';
                            END IF;

                        ELSIF registered_count > 0 THEN
                            RAISE EXCEPTION
                                'Canonical registrations exist without a stocking assignment.';
                        END IF;

                    ELSIF report_record."Result" = 'Bad' THEN

                        IF registered_count > 0
                           OR has_stocking
                        THEN
                            RAISE EXCEPTION
                                'An Accepted Bad lot cannot contain canonical stocking registrations.';
                        END IF;

                    ELSE
                        RAISE EXCEPTION
                            'Unsupported accepted inspection result.';
                    END IF;
                END IF;
            END IF;

            -- Preserve the original independent closure
            -- snapshot protection.
            IF NEW."ClosedAt" IS NOT NULL
               AND OLD."ClosedAt" IS NULL
               AND NEW."RegisteredCountAtClose"
                    IS DISTINCT FROM registered_count
            THEN
                RAISE EXCEPTION
                    'Close snapshot is stale; retry after concurrent registration';
            END IF;

            RETURN NEW;
        END;
        $function$;
        """);
}


/// <summary>
/// Prevents hard deletion of canonical registration
/// records so historical registration counts cannot
/// be reduced by destructive lifecycle operations.
///
/// Ordinary status changes and box transfers remain
/// available through their existing workflows.
/// </summary>
private static void ApplyCanonicalRegistrationHistoryProtection(
    MigrationBuilder migrationBuilder)
{
    migrationBuilder.Sql(
        """
        CREATE OR REPLACE FUNCTION
            be.prevent_canonical_crab_registration_delete()
        RETURNS trigger
        LANGUAGE plpgsql
        SECURITY INVOKER
        AS $function$
        BEGIN
            -- Coordinate deletion with canonical workflow
            -- mutations of the owning lot.
            PERFORM 1
            FROM be."CrabLots"
            WHERE "Id" = OLD."CrabLotId"
            FOR UPDATE;

            IF EXISTS (
                SELECT 1
                FROM be."CrabLotInspectionAssignments" i
                WHERE i."CrabLotId" = OLD."CrabLotId"
            ) OR EXISTS (
                SELECT 1
                FROM be."CrabLotStockingAssignments" s
                WHERE s."CrabLotId" = OLD."CrabLotId"
            ) THEN
                RAISE EXCEPTION
                    'Canonical crab registration records cannot be permanently deleted.';
            END IF;

            RETURN OLD;
        END;
        $function$;

        DO $migration$
        BEGIN
            IF EXISTS (
                SELECT 1
                FROM pg_trigger
                WHERE tgrelid = 'be."Crabs"'::regclass
                  AND tgname =
                    'TR_Crabs_PreserveCanonicalRegistration'
                  AND NOT tgisinternal
            ) THEN
                RAISE EXCEPTION
                    'WF-01 STEP 07: Existing canonical registration deletion trigger requires schema review.';
            END IF;

            CREATE TRIGGER
                "TR_Crabs_PreserveCanonicalRegistration"
            BEFORE DELETE
            ON be."Crabs"
            FOR EACH ROW
            EXECUTE FUNCTION
                be.prevent_canonical_crab_registration_delete();
        END
        $migration$;
        """);
}



        /// <summary>
        /// This reconciliation may reuse integrity objects
        /// that existed before the migration was applied.
        ///
        /// Automatic downgrade is intentionally prohibited
        /// because it cannot safely determine object ownership.
        /// </summary>
        protected override void Down(
            MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException(
                "ReconcileCrabRegistrationIntegrity is a "
                + "forward-only integrity reconciliation. "
                + "Use a reviewed rollback or corrective "
                + "forward migration instead.");
        }
    }
}
