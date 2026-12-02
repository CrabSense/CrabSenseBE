
using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Reconciles the canonical stocking assignment table
    /// with the current EF Core model.
    ///
    /// Existing compatible tables and records are preserved.
    /// Missing tables are created for fresh databases.
    /// Incompatible schemas cause transactional failure.
    /// </summary>
    public partial class ReconcileCrabLotStockingAssignmentSchema
        : Migration
    {
        protected override void Up(
            MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DO $migration$
                DECLARE
                    stocking_table regclass;
                    reference_table regclass;
                    expected record;
                    actual record;
                    actual_count integer;
                    expected_definition text;
                    actual_definition text;
                BEGIN
                    --------------------------------------------------
                    -- TRANSACTION COORDINATION
                    --------------------------------------------------

                    PERFORM set_config(
                        'lock_timeout',
                        '5s',
                        true);

                    PERFORM pg_advisory_xact_lock(
                        437190,
                        606);

                    PERFORM set_config(
                        'search_path',
                        'pg_catalog',
                        true);

                    stocking_table :=
                        to_regclass(
                            'be."CrabLotStockingAssignments"');

                    --------------------------------------------------
                    -- FRESH DATABASE PATH
                    --------------------------------------------------

                    IF stocking_table IS NULL THEN

                        CREATE TABLE be."CrabLotStockingAssignments"
                        (
                            "Id" uuid NOT NULL,
                            "CrabLotId" uuid NOT NULL,
                            "InspectionReportId" uuid NOT NULL,
                            "FarmingAreaId" uuid NOT NULL,
                            "AssignedByUserId" uuid NOT NULL,
                            "AssignedStaffUserId" uuid NOT NULL,
                            "TargetQuantity" integer NOT NULL,
                            "Status" character varying(32) NOT NULL,
                            "AssignedAt" timestamp with time zone NOT NULL,
                            "StartedAt" timestamp with time zone NULL,
                            "Notes" character varying(1000) NULL,
                            "ConcurrencyVersion" bigint NOT NULL,
                            "CreatedAt" timestamp with time zone NOT NULL,
                            "UpdatedAt" timestamp with time zone NULL,

                            CONSTRAINT "PK_CrabLotStockingAssignments"
                                PRIMARY KEY ("Id"),

                            CONSTRAINT "CK_CrabLotStockingAssignments_ManagerStaff"
                                CHECK
                                (
                                    "AssignedByUserId"
                                        <> "AssignedStaffUserId"
                                ),

                            CONSTRAINT "CK_CrabLotStockingAssignments_StartTime"
                                CHECK
                                (
                                    "StartedAt" IS NULL
                                    OR "StartedAt" >= "AssignedAt"
                                ),

                            CONSTRAINT "CK_CrabLotStockingAssignments_StartedState"
                                CHECK
                                (
                                    (
                                        "Status" = 'Assigned'
                                        AND "StartedAt" IS NULL
                                    )
                                    OR
                                    (
                                        "Status" IN
                                        (
                                            'InProgress',
                                            'SummarySubmitted',
                                            'Completed'
                                        )
                                        AND "StartedAt" IS NOT NULL
                                    )
                                ),

                            CONSTRAINT "CK_CrabLotStockingAssignments_Status"
                                CHECK
                                (
                                    "Status" IN
                                    (
                                        'Assigned',
                                        'InProgress',
                                        'SummarySubmitted',
                                        'Completed'
                                    )
                                ),

                            CONSTRAINT "CK_CrabLotStockingAssignments_TargetQuantity"
                                CHECK ("TargetQuantity" > 0),

                            CONSTRAINT "FK_CrabLotStockingAssignments_AppUsers_AssignedByUserId"
                                FOREIGN KEY ("AssignedByUserId")
                                REFERENCES be."AppUsers" ("Id")
                                ON DELETE RESTRICT,

                            CONSTRAINT "FK_CrabLotStockingAssignments_AppUsers_AssignedStaffUserId"
                                FOREIGN KEY ("AssignedStaffUserId")
                                REFERENCES be."AppUsers" ("Id")
                                ON DELETE RESTRICT,

                            CONSTRAINT "FK_CrabLotStockingAssignments_CrabLotInspectionReports_Inspect~"
                                FOREIGN KEY ("InspectionReportId")
                                REFERENCES be."CrabLotInspectionReports" ("Id")
                                ON DELETE RESTRICT,

                            CONSTRAINT "FK_CrabLotStockingAssignments_CrabLots_CrabLotId"
                                FOREIGN KEY ("CrabLotId")
                                REFERENCES be."CrabLots" ("Id")
                                ON DELETE RESTRICT,

                            CONSTRAINT "FK_CrabLotStockingAssignments_FarmingAreas_FarmingAreaId"
                                FOREIGN KEY ("FarmingAreaId")
                                REFERENCES be."FarmingAreas" ("Id")
                                ON DELETE RESTRICT
                        );

                        CREATE INDEX
                            "IX_CrabLotStockingAssignments_AssignedByUserId_Status"
                        ON be."CrabLotStockingAssignments"
                            ("AssignedByUserId", "Status");

                        CREATE INDEX
                            "IX_CrabLotStockingAssignments_AssignedStaffUserId_Status"
                        ON be."CrabLotStockingAssignments"
                            ("AssignedStaffUserId", "Status");

                        CREATE INDEX
                            "IX_CrabLotStockingAssignments_FarmingAreaId"
                        ON be."CrabLotStockingAssignments"
                            ("FarmingAreaId");

                        CREATE INDEX
                            "IX_CrabLotStockingAssignments_InspectionReportId"
                        ON be."CrabLotStockingAssignments"
                            ("InspectionReportId");

                        CREATE UNIQUE INDEX
                            "UX_CrabLotStockingAssignments_CrabLotId"
                        ON be."CrabLotStockingAssignments"
                            ("CrabLotId");

                        stocking_table :=
                            'be."CrabLotStockingAssignments"'::regclass;

                    ELSE

                        --------------------------------------------------
                        -- EXISTING DATABASE PATH
                        --------------------------------------------------

                        IF NOT EXISTS
                        (
                            SELECT 1
                            FROM pg_class c
                            WHERE c.oid = stocking_table
                                AND c.relkind = 'r'
                                AND c.relpersistence = 'p'
                                AND NOT c.relispartition
                        )
                        THEN
                            RAISE EXCEPTION
                                'The stocking assignment object must be an ordinary permanent table.';
                        END IF;

                        LOCK TABLE
                            be."CrabLotStockingAssignments"
                        IN ACCESS EXCLUSIVE MODE;

                    END IF;

                    --------------------------------------------------
                    -- COLUMN STRUCTURE VALIDATION
                    --------------------------------------------------

                    FOR expected IN
                        SELECT *
                        FROM
                        (
                            VALUES
                            ('Id', 'uuid', true),
                            ('CrabLotId', 'uuid', true),
                            ('InspectionReportId', 'uuid', true),
                            ('FarmingAreaId', 'uuid', true),
                            ('AssignedByUserId', 'uuid', true),
                            ('AssignedStaffUserId', 'uuid', true),
                            ('TargetQuantity', 'integer', true),
                            ('Status', 'character varying(32)', true),
                            ('AssignedAt', 'timestamp with time zone', true),
                            ('StartedAt', 'timestamp with time zone', false),
                            ('Notes', 'character varying(1000)', false),
                            ('ConcurrencyVersion', 'bigint', true),
                            ('CreatedAt', 'timestamp with time zone', true),
                            ('UpdatedAt', 'timestamp with time zone', false)
                        )
                        AS v
                        (
                            column_name,
                            column_type,
                            not_null
                        )
                    LOOP

                        SELECT
                            format_type(
                                a.atttypid,
                                a.atttypmod)
                                AS column_type,
                            a.attnotnull AS not_null,
                            a.atthasdef AS has_default,
                            a.attidentity AS identity_kind,
                            a.attgenerated AS generated_kind
                        INTO actual
                        FROM pg_attribute a
                        WHERE a.attrelid = stocking_table
                            AND a.attname = expected.column_name
                            AND a.attnum > 0
                            AND NOT a.attisdropped;

                        IF NOT FOUND
                            OR actual.column_type
                                IS DISTINCT FROM expected.column_type
                            OR actual.not_null
                                IS DISTINCT FROM expected.not_null
                            OR actual.has_default
                            OR actual.identity_kind <> ''
                            OR actual.generated_kind <> ''
                        THEN

                            RAISE EXCEPTION
                                'Unexpected stocking assignment column definition: %',
                                expected.column_name;

                        END IF;

                    END LOOP;

                    SELECT COUNT(*)
                    INTO actual_count
                    FROM pg_attribute
                    WHERE attrelid = stocking_table
                        AND attnum > 0
                        AND NOT attisdropped;

                    IF actual_count <> 14 THEN

                        RAISE EXCEPTION
                            'Unexpected stocking assignment column count: %',
                            actual_count;

                    END IF;

                    --------------------------------------------------
                    -- PRIMARY AND FOREIGN KEY VALIDATION
                    --------------------------------------------------

                    FOR expected IN
                        SELECT *
                        FROM
                        (
                            VALUES
                            (
                                'PK_CrabLotStockingAssignments',
                                'p',
                                'PRIMARY KEY ("Id")'
                            ),
                            (
                                'FK_CrabLotStockingAssignments_AppUsers_AssignedByUserId',
                                'f',
                                'FOREIGN KEY ("AssignedByUserId") REFERENCES be."AppUsers"("Id") ON DELETE RESTRICT'
                            ),
                            (
                                'FK_CrabLotStockingAssignments_AppUsers_AssignedStaffUserId',
                                'f',
                                'FOREIGN KEY ("AssignedStaffUserId") REFERENCES be."AppUsers"("Id") ON DELETE RESTRICT'
                            ),
                            (
                                'FK_CrabLotStockingAssignments_CrabLotInspectionReports_Inspect~',
                                'f',
                                'FOREIGN KEY ("InspectionReportId") REFERENCES be."CrabLotInspectionReports"("Id") ON DELETE RESTRICT'
                            ),
                            (
                                'FK_CrabLotStockingAssignments_CrabLots_CrabLotId',
                                'f',
                                'FOREIGN KEY ("CrabLotId") REFERENCES be."CrabLots"("Id") ON DELETE RESTRICT'
                            ),
                            (
                                'FK_CrabLotStockingAssignments_FarmingAreas_FarmingAreaId',
                                'f',
                                'FOREIGN KEY ("FarmingAreaId") REFERENCES be."FarmingAreas"("Id") ON DELETE RESTRICT'
                            )
                        )
                        AS v
                        (
                            constraint_name,
                            constraint_type,
                            definition
                        )
                    LOOP

                        SELECT
                            c.contype::text AS constraint_type,
                            c.convalidated AS validated,
                            c.condeferrable AS deferrable,
                            pg_get_constraintdef(
                                c.oid,
                                true)
                                AS definition
                        INTO actual
                        FROM pg_constraint c
                        WHERE c.conrelid = stocking_table
                            AND c.conname =
                                expected.constraint_name;

                        IF NOT FOUND
                            OR actual.constraint_type
                                IS DISTINCT FROM expected.constraint_type
                            OR NOT actual.validated
                            OR actual.deferrable
                            OR actual.definition
                                IS DISTINCT FROM expected.definition
                        THEN

                            RAISE EXCEPTION
                                'Unexpected stocking assignment key definition: %',
                                expected.constraint_name;

                        END IF;

                    END LOOP;

                    --------------------------------------------------
                    -- CHECK CONSTRAINT REFERENCE MODEL
                    --------------------------------------------------

                    CREATE TEMP TABLE
                        "__Wf01StockingAssignmentSchemaReference"
                    (
                        "AssignedByUserId" uuid NOT NULL,
                        "AssignedStaffUserId" uuid NOT NULL,
                        "Status" character varying(32) NOT NULL,
                        "AssignedAt" timestamp with time zone NOT NULL,
                        "StartedAt" timestamp with time zone NULL,
                        "TargetQuantity" integer NOT NULL,

                        CONSTRAINT "CK_CrabLotStockingAssignments_ManagerStaff"
                            CHECK
                            (
                                "AssignedByUserId"
                                    <> "AssignedStaffUserId"
                            ),

                        CONSTRAINT "CK_CrabLotStockingAssignments_StartTime"
                            CHECK
                            (
                                "StartedAt" IS NULL
                                OR "StartedAt" >= "AssignedAt"
                            ),

                        CONSTRAINT "CK_CrabLotStockingAssignments_StartedState"
                            CHECK
                            (
                                (
                                    "Status" = 'Assigned'
                                    AND "StartedAt" IS NULL
                                )
                                OR
                                (
                                    "Status" IN
                                    (
                                        'InProgress',
                                        'SummarySubmitted',
                                        'Completed'
                                    )
                                    AND "StartedAt" IS NOT NULL
                                )
                            ),

                        CONSTRAINT "CK_CrabLotStockingAssignments_Status"
                            CHECK
                            (
                                "Status" IN
                                (
                                    'Assigned',
                                    'InProgress',
                                    'SummarySubmitted',
                                    'Completed'
                                )
                            ),

                        CONSTRAINT "CK_CrabLotStockingAssignments_TargetQuantity"
                            CHECK ("TargetQuantity" > 0)
                    )
                    ON COMMIT DROP;

                    reference_table :=
                        'pg_temp."__Wf01StockingAssignmentSchemaReference"'
                            ::regclass;

                    --------------------------------------------------
                    -- CHECK CONSTRAINT VALIDATION
                    --------------------------------------------------

                    FOR expected IN
                        SELECT c.conname AS constraint_name
                        FROM pg_constraint c
                        WHERE c.conrelid = reference_table
                            AND c.contype = 'c'
                    LOOP

                        SELECT pg_get_constraintdef(
                            c.oid,
                            true)
                        INTO expected_definition
                        FROM pg_constraint c
                        WHERE c.conrelid = reference_table
                            AND c.conname =
                                expected.constraint_name
                            AND c.contype = 'c';

                        SELECT pg_get_constraintdef(
                            c.oid,
                            true)
                        INTO actual_definition
                        FROM pg_constraint c
                        WHERE c.conrelid = stocking_table
                            AND c.conname =
                                expected.constraint_name
                            AND c.contype = 'c'
                            AND c.convalidated
                            AND NOT c.connoinherit;

                        IF NOT FOUND
                            OR actual_definition
                                IS DISTINCT FROM expected_definition
                        THEN

                            RAISE EXCEPTION
                                'Unexpected stocking assignment check constraint: %',
                                expected.constraint_name;

                        END IF;

                    END LOOP;

                    --------------------------------------------------
                    -- CONSTRAINT INVENTORY VALIDATION
                    --
                    -- PostgreSQL 18 stores NOT NULL constraints
                    -- in pg_constraint. Exclude contype 'n'.
                    --------------------------------------------------

                    SELECT COUNT(*)
                    INTO actual_count
                    FROM pg_constraint c
                    WHERE c.conrelid = stocking_table
                        AND c.contype <> 'n';

                    IF actual_count <> 11 THEN

                        RAISE EXCEPTION
                            'Unexpected stocking assignment constraint count: %',
                            actual_count;

                    END IF;

                    IF EXISTS
                    (
                        SELECT 1
                        FROM pg_constraint c
                        WHERE c.conrelid = stocking_table
                            AND NOT c.convalidated
                    )
                    THEN

                        RAISE EXCEPTION
                            'Unvalidated stocking assignment constraints detected.';

                    END IF;

                    --------------------------------------------------
                    -- INDEX VALIDATION
                    --------------------------------------------------

                    FOR expected IN
                        SELECT *
                        FROM
                        (
                            VALUES
                            (
                                'PK_CrabLotStockingAssignments',
                                true,
                                true,
                                'CREATE UNIQUE INDEX "PK_CrabLotStockingAssignments" ON be."CrabLotStockingAssignments" USING btree ("Id")'
                            ),
                            (
                                'IX_CrabLotStockingAssignments_AssignedByUserId_Status',
                                false,
                                false,
                                'CREATE INDEX "IX_CrabLotStockingAssignments_AssignedByUserId_Status" ON be."CrabLotStockingAssignments" USING btree ("AssignedByUserId", "Status")'
                            ),
                            (
                                'IX_CrabLotStockingAssignments_AssignedStaffUserId_Status',
                                false,
                                false,
                                'CREATE INDEX "IX_CrabLotStockingAssignments_AssignedStaffUserId_Status" ON be."CrabLotStockingAssignments" USING btree ("AssignedStaffUserId", "Status")'
                            ),
                            (
                                'IX_CrabLotStockingAssignments_FarmingAreaId',
                                false,
                                false,
                                'CREATE INDEX "IX_CrabLotStockingAssignments_FarmingAreaId" ON be."CrabLotStockingAssignments" USING btree ("FarmingAreaId")'
                            ),
                            (
                                'IX_CrabLotStockingAssignments_InspectionReportId',
                                false,
                                false,
                                'CREATE INDEX "IX_CrabLotStockingAssignments_InspectionReportId" ON be."CrabLotStockingAssignments" USING btree ("InspectionReportId")'
                            ),
                            (
                                'UX_CrabLotStockingAssignments_CrabLotId',
                                true,
                                false,
                                'CREATE UNIQUE INDEX "UX_CrabLotStockingAssignments_CrabLotId" ON be."CrabLotStockingAssignments" USING btree ("CrabLotId")'
                            )
                        )
                        AS v
                        (
                            index_name,
                            is_unique,
                            is_primary,
                            definition
                        )
                    LOOP

                        SELECT
                            i.indisunique AS is_unique,
                            i.indisprimary AS is_primary,
                            i.indisvalid AS is_valid,
                            i.indisready AS is_ready,
                            i.indislive AS is_live,
                            pg_get_indexdef(
                                i.indexrelid)
                                AS definition
                        INTO actual
                        FROM pg_index i
                        JOIN pg_class index_class
                            ON index_class.oid = i.indexrelid
                        WHERE i.indrelid = stocking_table
                            AND index_class.relname =
                                expected.index_name;

                        IF NOT FOUND
                            OR actual.is_unique
                                IS DISTINCT FROM expected.is_unique
                            OR actual.is_primary
                                IS DISTINCT FROM expected.is_primary
                            OR NOT actual.is_valid
                            OR NOT actual.is_ready
                            OR NOT actual.is_live
                            OR actual.definition
                                IS DISTINCT FROM expected.definition
                        THEN

                            RAISE EXCEPTION
                                'Unexpected stocking assignment index definition: %',
                                expected.index_name;

                        END IF;

                    END LOOP;

                    SELECT COUNT(*)
                    INTO actual_count
                    FROM pg_index
                    WHERE indrelid = stocking_table;

                    IF actual_count <> 6 THEN

                        RAISE EXCEPTION
                            'Unexpected stocking assignment index count: %',
                            actual_count;

                    END IF;

                    --------------------------------------------------
                    -- TRIGGER VALIDATION
                    --------------------------------------------------

                    IF EXISTS
                    (
                        SELECT 1
                        FROM pg_trigger t
                        WHERE t.tgrelid = stocking_table
                            AND NOT t.tgisinternal
                    )
                    THEN

                        RAISE EXCEPTION
                            'Unexpected user-defined stocking assignment triggers.';

                    END IF;

                    --------------------------------------------------
                    -- FINAL TABLE VALIDATION
                    --------------------------------------------------

                    IF EXISTS
                    (
                        SELECT 1
                        FROM pg_inherits i
                        WHERE i.inhrelid = stocking_table
                            OR i.inhparent = stocking_table
                    )
                    THEN

                        RAISE EXCEPTION
                            'Stocking assignment table inheritance is unsupported.';

                    END IF;

                    RAISE NOTICE
                        'Canonical stocking assignment schema reconciliation passed.';

                END;
                $migration$;
                """,
                suppressTransaction: false);
        }

        /// <summary>
        /// Automatic reversal is prohibited because the
        /// canonical stocking table may have existed before
        /// this migration and may contain historical records.
        /// </summary>
        protected override void Down(
            MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException(
                "ReconcileCrabLotStockingAssignmentSchema " +
                "cannot be automatically reversed because " +
                "the stocking assignment table may have existed " +
                "before this migration and may contain workflow records. " +
                "Use an explicitly reviewed forward corrective " +
                "migration instead.");
        }
    }
}
