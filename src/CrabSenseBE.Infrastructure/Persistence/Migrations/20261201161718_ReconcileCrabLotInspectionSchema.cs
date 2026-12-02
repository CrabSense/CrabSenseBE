
using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReconcileCrabLotInspectionSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DO $migration$
                DECLARE
                    assignment_table regclass;
                    report_table regclass;
                    schema_phase text;
                    target_table regclass;
                    expected record;
                    actual record;
                    actual_definition text;
                    actual_count integer;
                BEGIN
                    -- Serialize executions of this reconciliation.
                    PERFORM pg_advisory_xact_lock(437190, 404);

                    -- Fail instead of waiting indefinitely for DDL locks.
                    PERFORM set_config('lock_timeout', '5s', true);

                    -- Normalize object definitions independently
                    -- of the caller's search path.
                    PERFORM set_config('search_path', 'pg_catalog', true);

                    assignment_table :=
                        to_regclass('be."CrabLotInspectionAssignments"');

                    report_table :=
                        to_regclass('be."CrabLotInspectionReports"');

                    IF (assignment_table IS NULL)
                        <> (report_table IS NULL)
                    THEN
                        RAISE EXCEPTION
                            'Partial inspection schema detected. Reconciliation aborted.';
                    END IF;

                    IF assignment_table IS NULL THEN

                        --------------------------------------------------
                        -- CLEAN DATABASE PATH
                        --------------------------------------------------

                        CREATE TABLE be."CrabLotInspectionAssignments"
                        (
                            "Id" uuid NOT NULL,
                            "CrabLotId" uuid NOT NULL,
                            "FarmingAreaId" uuid NULL,
                            "AssignedByUserId" uuid NOT NULL,
                            "InspectorUserId" uuid NOT NULL,
                            "InspectionMode" character varying(32) NOT NULL,
                            "Status" character varying(32) NOT NULL,
                            "AssignedAt" timestamp with time zone NOT NULL,
                            "Notes" character varying(1000) NULL,
                            "ConcurrencyVersion" bigint NOT NULL,
                            "CreatedAt" timestamp with time zone NOT NULL,
                            "UpdatedAt" timestamp with time zone NULL,

                            CONSTRAINT "PK_CrabLotInspectionAssignments"
                                PRIMARY KEY ("Id"),

                            CONSTRAINT "CK_CrabLotInspectionAssignments_ModeArea"
                                CHECK
                                (
                                    (
                                        "InspectionMode" = 'SelfInspection'
                                        AND "FarmingAreaId" IS NULL
                                    )
                                    OR
                                    (
                                        "InspectionMode" = 'StaffInspection'
                                        AND "FarmingAreaId" IS NOT NULL
                                    )
                                ),

                            CONSTRAINT "CK_CrabLotInspectionAssignments_ModeInspector"
                                CHECK
                                (
                                    (
                                        "InspectionMode" = 'SelfInspection'
                                        AND "AssignedByUserId" = "InspectorUserId"
                                    )
                                    OR
                                    (
                                        "InspectionMode" = 'StaffInspection'
                                        AND "AssignedByUserId" <> "InspectorUserId"
                                    )
                                ),

                            CONSTRAINT "CK_CrabLotInspectionAssignments_SelfInspectionStatus"
                                CHECK
                                (
                                    "InspectionMode" <> 'SelfInspection'
                                    OR "Status" = 'Completed'
                                ),

                            CONSTRAINT "FK_CrabLotInspectionAssignments_AppUsers_AssignedByUserId"
                                FOREIGN KEY ("AssignedByUserId")
                                REFERENCES be."AppUsers" ("Id")
                                ON DELETE RESTRICT,

                            CONSTRAINT "FK_CrabLotInspectionAssignments_AppUsers_InspectorUserId"
                                FOREIGN KEY ("InspectorUserId")
                                REFERENCES be."AppUsers" ("Id")
                                ON DELETE RESTRICT,

                            CONSTRAINT "FK_CrabLotInspectionAssignments_CrabLots_CrabLotId"
                                FOREIGN KEY ("CrabLotId")
                                REFERENCES be."CrabLots" ("Id")
                                ON DELETE RESTRICT,

                            CONSTRAINT "FK_CrabLotInspectionAssignments_FarmingAreas_FarmingAreaId"
                                FOREIGN KEY ("FarmingAreaId")
                                REFERENCES be."FarmingAreas" ("Id")
                                ON DELETE RESTRICT
                        );

                        CREATE TABLE be."CrabLotInspectionReports"
                        (
                            "Id" uuid NOT NULL,
                            "InspectionAssignmentId" uuid NOT NULL,
                            "InspectorUserId" uuid NOT NULL,
                            "RevisionNumber" integer NOT NULL,
                            "DeclaredQuantity" integer NOT NULL,
                            "DeclaredDeadOnArrival" integer NOT NULL,
                            "ActualQuantity" integer NOT NULL,
                            "ActualDeadOnArrival" integer NOT NULL,
                            "ConditionNotes" character varying(2000) NOT NULL,
                            "Result" character varying(16) NOT NULL,
                            "RejectionReason" character varying(2000) NULL,
                            "EvidenceUrlsJson" text NOT NULL,
                            "Status" character varying(32) NOT NULL,
                            "InspectedAt" timestamp with time zone NOT NULL,
                            "SubmittedAt" timestamp with time zone NOT NULL,
                            "ReviewedByUserId" uuid NULL,
                            "ReviewedAt" timestamp with time zone NULL,
                            "ReviewNotes" character varying(2000) NULL,
                            "ConcurrencyVersion" bigint NOT NULL,
                            "CreatedAt" timestamp with time zone NOT NULL,
                            "UpdatedAt" timestamp with time zone NULL,

                            CONSTRAINT "PK_CrabLotInspectionReports"
                                PRIMARY KEY ("Id"),

                            CONSTRAINT "CK_CrabLotInspectionReports_DeclaredQuantity"
                                CHECK
                                (
                                    "DeclaredQuantity" > 0
                                    AND "DeclaredDeadOnArrival" >= 0
                                    AND "DeclaredDeadOnArrival" <= "DeclaredQuantity"
                                ),

                            CONSTRAINT "CK_CrabLotInspectionReports_GoodQuantity"
                                CHECK
                                (
                                    "Result" <> 'Good'
                                    OR "ActualQuantity" > "ActualDeadOnArrival"
                                ),

                            CONSTRAINT "CK_CrabLotInspectionReports_Quantity"
                                CHECK
                                (
                                    "ActualQuantity" > 0
                                    AND "ActualDeadOnArrival" >= 0
                                    AND "ActualDeadOnArrival" <= "ActualQuantity"
                                ),

                            CONSTRAINT "CK_CrabLotInspectionReports_RejectionReason"
                                CHECK
                                (
                                    "Result" = 'Bad'
                                    OR "RejectionReason" IS NULL
                                ),

                            CONSTRAINT "CK_CrabLotInspectionReports_Result"
                                CHECK ("Result" IN ('Good', 'Bad')),

                            CONSTRAINT "CK_CrabLotInspectionReports_ReviewState"
                                CHECK
                                (
                                    (
                                        "Status" = 'Submitted'
                                        AND "ReviewedByUserId" IS NULL
                                        AND "ReviewedAt" IS NULL
                                    )
                                    OR
                                    (
                                        "Status" IN ('Accepted', 'ChangesRequested')
                                        AND "ReviewedByUserId" IS NOT NULL
                                        AND "ReviewedAt" IS NOT NULL
                                    )
                                ),

                            CONSTRAINT "CK_CrabLotInspectionReports_Revision"
                                CHECK ("RevisionNumber" >= 1),

                            CONSTRAINT "CK_CrabLotInspectionReports_Status"
                                CHECK
                                (
                                    "Status" IN
                                    (
                                        'Submitted',
                                        'Accepted',
                                        'ChangesRequested'
                                    )
                                ),

                            CONSTRAINT "FK_CrabLotInspectionReports_AppUsers_InspectorUserId"
                                FOREIGN KEY ("InspectorUserId")
                                REFERENCES be."AppUsers" ("Id")
                                ON DELETE RESTRICT,

                            CONSTRAINT "FK_CrabLotInspectionReports_AppUsers_ReviewedByUserId"
                                FOREIGN KEY ("ReviewedByUserId")
                                REFERENCES be."AppUsers" ("Id")
                                ON DELETE RESTRICT,

                            CONSTRAINT "FK_CrabLotInspectionReports_CrabLotInspectionAssignments_Inspe~"
                                FOREIGN KEY ("InspectionAssignmentId")
                                REFERENCES be."CrabLotInspectionAssignments" ("Id")
                                ON DELETE RESTRICT
                        );

                        CREATE INDEX
                            "IX_CrabLotInspectionAssignments_AssignedByUserId_Status"
                        ON be."CrabLotInspectionAssignments"
                            ("AssignedByUserId", "Status");

                        CREATE UNIQUE INDEX
                            "IX_CrabLotInspectionAssignments_CrabLotId"
                        ON be."CrabLotInspectionAssignments"
                            ("CrabLotId");

                        CREATE INDEX
                            "IX_CrabLotInspectionAssignments_FarmingAreaId"
                        ON be."CrabLotInspectionAssignments"
                            ("FarmingAreaId");

                        CREATE INDEX
                            "IX_CrabLotInspectionAssignments_InspectorUserId_Status"
                        ON be."CrabLotInspectionAssignments"
                            ("InspectorUserId", "Status");

                        CREATE INDEX
                            "IX_CrabLotInspectionReports_InspectorUserId_Status"
                        ON be."CrabLotInspectionReports"
                            ("InspectorUserId", "Status");

                        CREATE INDEX
                            "IX_CrabLotInspectionReports_ReviewedByUserId"
                        ON be."CrabLotInspectionReports"
                            ("ReviewedByUserId");

                        CREATE UNIQUE INDEX
                            "UX_CrabLotInspectionReports_AssignmentRevision"
                        ON be."CrabLotInspectionReports"
                            ("InspectionAssignmentId", "RevisionNumber");

                        CREATE UNIQUE INDEX
                            "UX_CrabLotInspectionReports_CurrentReport"
                        ON be."CrabLotInspectionReports"
                            ("InspectionAssignmentId")
                        WHERE "Status" IN ('Submitted', 'Accepted');

                        assignment_table :=
                            'be."CrabLotInspectionAssignments"'::regclass;

                        report_table :=
                            'be."CrabLotInspectionReports"'::regclass;

                        schema_phase := 'target';

                    ELSE

                        --------------------------------------------------
                        -- HISTORICAL DATABASE PATH
                        --------------------------------------------------

                        IF EXISTS
                        (
                            SELECT 1
                            FROM pg_class c
                            WHERE c.oid IN
                            (
                                assignment_table,
                                report_table
                            )
                            AND c.relkind <> 'r'
                        )
                        THEN
                            RAISE EXCEPTION
                                'Inspection objects must be ordinary tables.';
                        END IF;

                        LOCK TABLE
                            be."CrabLotInspectionAssignments",
                            be."CrabLotInspectionReports"
                        IN ACCESS EXCLUSIVE MODE;

                        schema_phase := 'historical';

                    END IF;

                    ------------------------------------------------------
                    -- COLUMN STRUCTURE VALIDATION
                    ------------------------------------------------------

                    FOR expected IN
                        SELECT *
                        FROM
                        (
                            VALUES
                            ('assignment', 'Id', 'uuid', true),
                            ('assignment', 'CrabLotId', 'uuid', true),
                            ('assignment', 'FarmingAreaId', 'uuid',
                                schema_phase = 'historical'),
                            ('assignment', 'AssignedByUserId', 'uuid', true),
                            ('assignment', 'InspectorUserId', 'uuid', true),
                            ('assignment', 'InspectionMode', 'character varying(32)', true),
                            ('assignment', 'Status', 'character varying(32)', true),
                            ('assignment', 'AssignedAt', 'timestamp with time zone', true),
                            ('assignment', 'Notes', 'character varying(1000)', false),
                            ('assignment', 'ConcurrencyVersion', 'bigint', true),
                            ('assignment', 'CreatedAt', 'timestamp with time zone', true),
                            ('assignment', 'UpdatedAt', 'timestamp with time zone', false),

                            ('report', 'Id', 'uuid', true),
                            ('report', 'InspectionAssignmentId', 'uuid', true),
                            ('report', 'InspectorUserId', 'uuid', true),
                            ('report', 'RevisionNumber', 'integer', true),
                            ('report', 'DeclaredQuantity', 'integer', true),
                            ('report', 'DeclaredDeadOnArrival', 'integer', true),
                            ('report', 'ActualQuantity', 'integer', true),
                            ('report', 'ActualDeadOnArrival', 'integer', true),
                            ('report', 'ConditionNotes', 'character varying(2000)', true),
                            ('report', 'Result', 'character varying(16)', true),
                            ('report', 'RejectionReason', 'character varying(2000)', false),
                            ('report', 'EvidenceUrlsJson', 'text', true),
                            ('report', 'Status', 'character varying(32)', true),
                            ('report', 'InspectedAt', 'timestamp with time zone', true),
                            ('report', 'SubmittedAt', 'timestamp with time zone', true),
                            ('report', 'ReviewedByUserId', 'uuid', false),
                            ('report', 'ReviewedAt', 'timestamp with time zone', false),
                            ('report', 'ReviewNotes', 'character varying(2000)', false),
                            ('report', 'ConcurrencyVersion', 'bigint', true),
                            ('report', 'CreatedAt', 'timestamp with time zone', true),
                            ('report', 'UpdatedAt', 'timestamp with time zone', false)
                        )
                        AS v
                        (
                            table_kind,
                            column_name,
                            column_type,
                            not_null
                        )
                    LOOP
                        target_table :=
                            CASE expected.table_kind
                                WHEN 'assignment' THEN assignment_table
                                ELSE report_table
                            END;

                        SELECT
                            format_type(a.atttypid, a.atttypmod)
                                AS column_type,
                            a.attnotnull AS not_null,
                            a.atthasdef AS has_default,
                            a.attidentity AS identity_kind,
                            a.attgenerated AS generated_kind
                        INTO actual
                        FROM pg_attribute a
                        WHERE a.attrelid = target_table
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
                                'Unexpected column definition: %.%',
                                target_table,
                                expected.column_name;
                        END IF;
                    END LOOP;

                    SELECT COUNT(*)
                    INTO actual_count
                    FROM pg_attribute
                    WHERE attrelid = assignment_table
                        AND attnum > 0
                        AND NOT attisdropped;

                    IF actual_count <> 12 THEN
                        RAISE EXCEPTION
                            'Unexpected inspection assignment column count.';
                    END IF;

                    SELECT COUNT(*)
                    INTO actual_count
                    FROM pg_attribute
                    WHERE attrelid = report_table
                        AND attnum > 0
                        AND NOT attisdropped;

                    IF actual_count <> 21 THEN
                        RAISE EXCEPTION
                            'Unexpected inspection report column count.';
                    END IF;

                    ------------------------------------------------------
                    -- PRIMARY AND FOREIGN KEY VALIDATION
                    ------------------------------------------------------

                    FOR expected IN
                        SELECT *
                        FROM
                        (
                            VALUES
                            (
                                'assignment',
                                'PK_CrabLotInspectionAssignments',
                                'p',
                                'PRIMARY KEY ("Id")'
                            ),
                            (
                                'assignment',
                                'FK_CrabLotInspectionAssignments_AppUsers_AssignedByUserId',
                                'f',
                                'FOREIGN KEY ("AssignedByUserId") REFERENCES be."AppUsers"("Id") ON DELETE RESTRICT'
                            ),
                            (
                                'assignment',
                                'FK_CrabLotInspectionAssignments_AppUsers_InspectorUserId',
                                'f',
                                'FOREIGN KEY ("InspectorUserId") REFERENCES be."AppUsers"("Id") ON DELETE RESTRICT'
                            ),
                            (
                                'assignment',
                                'FK_CrabLotInspectionAssignments_CrabLots_CrabLotId',
                                'f',
                                'FOREIGN KEY ("CrabLotId") REFERENCES be."CrabLots"("Id") ON DELETE RESTRICT'
                            ),
                            (
                                'assignment',
                                'FK_CrabLotInspectionAssignments_FarmingAreas_FarmingAreaId',
                                'f',
                                'FOREIGN KEY ("FarmingAreaId") REFERENCES be."FarmingAreas"("Id") ON DELETE RESTRICT'
                            ),
                            (
                                'report',
                                'PK_CrabLotInspectionReports',
                                'p',
                                'PRIMARY KEY ("Id")'
                            ),
                            (
                                'report',
                                'FK_CrabLotInspectionReports_AppUsers_InspectorUserId',
                                'f',
                                'FOREIGN KEY ("InspectorUserId") REFERENCES be."AppUsers"("Id") ON DELETE RESTRICT'
                            ),
                            (
                                'report',
                                'FK_CrabLotInspectionReports_AppUsers_ReviewedByUserId',
                                'f',
                                'FOREIGN KEY ("ReviewedByUserId") REFERENCES be."AppUsers"("Id") ON DELETE RESTRICT'
                            ),
                            (
                                'report',
                                'FK_CrabLotInspectionReports_CrabLotInspectionAssignments_Inspe~',
                                'f',
                                'FOREIGN KEY ("InspectionAssignmentId") REFERENCES be."CrabLotInspectionAssignments"("Id") ON DELETE RESTRICT'
                            )
                        )
                        AS v
                        (
                            table_kind,
                            constraint_name,
                            constraint_type,
                            definition
                        )
                    LOOP
                        target_table :=
                            CASE expected.table_kind
                                WHEN 'assignment' THEN assignment_table
                                ELSE report_table
                            END;

                        SELECT
                            c.contype::text AS constraint_type,
                            c.convalidated AS validated,
                            c.condeferrable AS deferrable,
                            pg_get_constraintdef(c.oid, true) AS definition
                        INTO actual
                        FROM pg_constraint c
                        WHERE c.conrelid = target_table
                            AND c.conname = expected.constraint_name;

                        IF NOT FOUND
                            OR actual.constraint_type
                                IS DISTINCT FROM expected.constraint_type
                            OR NOT actual.validated
                            OR actual.deferrable
                            OR actual.definition
                                IS DISTINCT FROM expected.definition
                        THEN
                            RAISE EXCEPTION
                                'Unexpected key definition: %',
                                expected.constraint_name;
                        END IF;
                    END LOOP;

                    ------------------------------------------------------
                    -- INDEX VALIDATION
                    ------------------------------------------------------

                    FOR expected IN
                        SELECT *
                        FROM
                        (
                            VALUES
                            (
                                'assignment',
                                'PK_CrabLotInspectionAssignments',
                                true,
                                true,
                                'CREATE UNIQUE INDEX "PK_CrabLotInspectionAssignments" ON be."CrabLotInspectionAssignments" USING btree ("Id")'
                            ),
                            (
                                'assignment',
                                'IX_CrabLotInspectionAssignments_AssignedByUserId_Status',
                                false,
                                false,
                                'CREATE INDEX "IX_CrabLotInspectionAssignments_AssignedByUserId_Status" ON be."CrabLotInspectionAssignments" USING btree ("AssignedByUserId", "Status")'
                            ),
                            (
                                'assignment',
                                'IX_CrabLotInspectionAssignments_CrabLotId',
                                true,
                                false,
                                'CREATE UNIQUE INDEX "IX_CrabLotInspectionAssignments_CrabLotId" ON be."CrabLotInspectionAssignments" USING btree ("CrabLotId")'
                            ),
                            (
                                'assignment',
                                'IX_CrabLotInspectionAssignments_FarmingAreaId',
                                false,
                                false,
                                'CREATE INDEX "IX_CrabLotInspectionAssignments_FarmingAreaId" ON be."CrabLotInspectionAssignments" USING btree ("FarmingAreaId")'
                            ),
                            (
                                'assignment',
                                'IX_CrabLotInspectionAssignments_InspectorUserId_Status',
                                false,
                                false,
                                'CREATE INDEX "IX_CrabLotInspectionAssignments_InspectorUserId_Status" ON be."CrabLotInspectionAssignments" USING btree ("InspectorUserId", "Status")'
                            ),
                            (
                                'report',
                                'PK_CrabLotInspectionReports',
                                true,
                                true,
                                'CREATE UNIQUE INDEX "PK_CrabLotInspectionReports" ON be."CrabLotInspectionReports" USING btree ("Id")'
                            ),
                            (
                                'report',
                                'IX_CrabLotInspectionReports_InspectorUserId_Status',
                                false,
                                false,
                                'CREATE INDEX "IX_CrabLotInspectionReports_InspectorUserId_Status" ON be."CrabLotInspectionReports" USING btree ("InspectorUserId", "Status")'
                            ),
                            (
                                'report',
                                'IX_CrabLotInspectionReports_ReviewedByUserId',
                                false,
                                false,
                                'CREATE INDEX "IX_CrabLotInspectionReports_ReviewedByUserId" ON be."CrabLotInspectionReports" USING btree ("ReviewedByUserId")'
                            ),
                            (
                                'report',
                                'UX_CrabLotInspectionReports_AssignmentRevision',
                                true,
                                false,
                                'CREATE UNIQUE INDEX "UX_CrabLotInspectionReports_AssignmentRevision" ON be."CrabLotInspectionReports" USING btree ("InspectionAssignmentId", "RevisionNumber")'
                            ),
                            (
                                'report',
                                'UX_CrabLotInspectionReports_CurrentReport',
                                true,
                                false,
                                $definition$CREATE UNIQUE INDEX "UX_CrabLotInspectionReports_CurrentReport" ON be."CrabLotInspectionReports" USING btree ("InspectionAssignmentId") WHERE (("Status")::text = ANY ((ARRAY['Submitted'::character varying, 'Accepted'::character varying])::text[]))$definition$
                            )
                        )
                        AS v
                        (
                            table_kind,
                            index_name,
                            is_unique,
                            is_primary,
                            definition
                        )
                    LOOP
                        target_table :=
                            CASE expected.table_kind
                                WHEN 'assignment' THEN assignment_table
                                ELSE report_table
                            END;

                        SELECT
                            i.indisunique AS is_unique,
                            i.indisprimary AS is_primary,
                            i.indisvalid AS is_valid,
                            i.indisready AS is_ready,
                            i.indislive AS is_live,
                            pg_get_indexdef(i.indexrelid) AS definition
                        INTO actual
                        FROM pg_index i
                        JOIN pg_class index_class
                            ON index_class.oid = i.indexrelid
                        WHERE i.indrelid = target_table
                            AND index_class.relname = expected.index_name;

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
                                'Unexpected inspection index definition: %',
                                expected.index_name;
                        END IF;
                    END LOOP;

                    IF
                    (
                        SELECT COUNT(*)
                        FROM pg_index
                        WHERE indrelid = assignment_table
                    ) <> 5
                    OR
                    (
                        SELECT COUNT(*)
                        FROM pg_index
                        WHERE indrelid = report_table
                    ) <> 5
                    THEN
                        RAISE EXCEPTION
                            'Unexpected inspection index inventory.';
                    END IF;

                    ------------------------------------------------------
                    -- COMMON CHECK CONSTRAINT VALIDATION
                    ------------------------------------------------------

                    FOR expected IN
                        SELECT *
                        FROM
                        (
                            VALUES
                            (
                                'assignment',
                                'CK_CrabLotInspectionAssignments_ModeInspector',
                                $definition$CHECK ("InspectionMode"::text = 'SelfInspection'::text AND "AssignedByUserId" = "InspectorUserId" OR "InspectionMode"::text = 'StaffInspection'::text AND "AssignedByUserId" <> "InspectorUserId")$definition$
                            ),
                            (
                                'report',
                                'CK_CrabLotInspectionReports_DeclaredQuantity',
                                $definition$CHECK ("DeclaredQuantity" > 0 AND "DeclaredDeadOnArrival" >= 0 AND "DeclaredDeadOnArrival" <= "DeclaredQuantity")$definition$
                            ),
                            (
                                'report',
                                'CK_CrabLotInspectionReports_GoodQuantity',
                                $definition$CHECK ("Result"::text <> 'Good'::text OR "ActualQuantity" > "ActualDeadOnArrival")$definition$
                            ),
                            (
                                'report',
                                'CK_CrabLotInspectionReports_Result',
                                $definition$CHECK ("Result"::text = ANY (ARRAY['Good'::character varying, 'Bad'::character varying]::text[]))$definition$
                            ),
                            (
                                'report',
                                'CK_CrabLotInspectionReports_ReviewState',
                                $definition$CHECK ("Status"::text = 'Submitted'::text AND "ReviewedByUserId" IS NULL AND "ReviewedAt" IS NULL OR ("Status"::text = ANY (ARRAY['Accepted'::character varying, 'ChangesRequested'::character varying]::text[])) AND "ReviewedByUserId" IS NOT NULL AND "ReviewedAt" IS NOT NULL)$definition$
                            ),
                            (
                                'report',
                                'CK_CrabLotInspectionReports_Revision',
                                $definition$CHECK ("RevisionNumber" >= 1)$definition$
                            ),
                            (
                                'report',
                                'CK_CrabLotInspectionReports_Status',
                                $definition$CHECK ("Status"::text = ANY (ARRAY['Submitted'::character varying, 'Accepted'::character varying, 'ChangesRequested'::character varying]::text[]))$definition$
                            )
                        )
                        AS v
                        (
                            table_kind,
                            constraint_name,
                            definition
                        )
                    LOOP
                        target_table :=
                            CASE expected.table_kind
                                WHEN 'assignment' THEN assignment_table
                                ELSE report_table
                            END;

                        SELECT
                            pg_get_constraintdef(c.oid, true)
                        INTO actual_definition
                        FROM pg_constraint c
                        WHERE c.conrelid = target_table
                            AND c.conname = expected.constraint_name
                            AND c.contype = 'c'
                            AND c.convalidated
                            AND NOT c.connoinherit;

                        IF NOT FOUND
                            OR actual_definition
                                IS DISTINCT FROM expected.definition
                        THEN
                            RAISE EXCEPTION
                                'Unexpected inspection check constraint: %',
                                expected.constraint_name;
                        END IF;
                    END LOOP;

                    ------------------------------------------------------
                    -- HISTORICAL SCHEMA RECONCILIATION
                    ------------------------------------------------------

                    IF schema_phase = 'historical' THEN

                        IF
                        (
                            SELECT COUNT(*)
                            FROM pg_constraint
                            WHERE conrelid = assignment_table
                            AND contype <> 'n'
                        ) <> 6
                        OR
                        (
                            SELECT COUNT(*)
                            FROM pg_constraint
                            WHERE conrelid = report_table
                            AND contype <> 'n'
                        ) <> 12
                        THEN
                            RAISE EXCEPTION
                                'Unexpected historical constraint inventory.';
                        END IF;

                        SELECT pg_get_constraintdef(c.oid, true)
                        INTO actual_definition
                        FROM pg_constraint c
                        WHERE c.conrelid = report_table
                            AND c.conname =
                                'CK_CrabLotInspectionReports_Quantity'
                            AND c.contype = 'c'
                            AND c.convalidated
                            AND NOT c.connoinherit;

                        IF NOT FOUND
                            OR actual_definition IS DISTINCT FROM
                                $definition$CHECK ("ActualQuantity" >= 0 AND "ActualDeadOnArrival" >= 0 AND "ActualDeadOnArrival" <= "ActualQuantity")$definition$
                        THEN
                            RAISE EXCEPTION
                                'Unexpected historical Quantity constraint.';
                        END IF;

                        SELECT pg_get_constraintdef(c.oid, true)
                        INTO actual_definition
                        FROM pg_constraint c
                        WHERE c.conrelid = report_table
                            AND c.conname =
                                'CK_CrabLotInspectionReports_RejectionReason'
                            AND c.contype = 'c'
                            AND c.convalidated
                            AND NOT c.connoinherit;

                        IF NOT FOUND
                            OR actual_definition IS DISTINCT FROM
                                $definition$CHECK ("Result"::text <> 'Bad'::text OR "RejectionReason" IS NOT NULL AND length(btrim("RejectionReason"::text)) > 0)$definition$
                        THEN
                            RAISE EXCEPTION
                                'Unexpected historical RejectionReason constraint.';
                        END IF;

                        -- Historical data is not rewritten automatically.
                        IF EXISTS
                        (
                            SELECT 1
                            FROM be."CrabLotInspectionAssignments"
                            WHERE
                                (
                                    "InspectionMode" = 'SelfInspection'
                                    AND
                                    (
                                        "FarmingAreaId" IS NOT NULL
                                        OR "Status" <> 'Completed'
                                    )
                                )
                                OR
                                (
                                    "InspectionMode" = 'StaffInspection'
                                    AND
                                    (
                                        "FarmingAreaId" IS NULL
                                        OR "Status" NOT IN
                                            ('Assigned', 'Completed')
                                    )
                                )
                        )
                        THEN
                            RAISE EXCEPTION
                                'Historical assignments require manual compatibility review.';
                        END IF;

                        IF EXISTS
                        (
                            SELECT 1
                            FROM be."CrabLotInspectionReports"
                            WHERE "ActualQuantity" <= 0
                                OR
                                (
                                    "Result" = 'Good'
                                    AND "RejectionReason" IS NOT NULL
                                )
                        )
                        THEN
                            RAISE EXCEPTION
                                'Historical reports violate target inspection rules.';
                        END IF;

                        -- Change 01: Whole-lot Manager self-inspection
                        -- does not require a single farming area.
                        ALTER TABLE be."CrabLotInspectionAssignments"
                            ALTER COLUMN "FarmingAreaId"
                            DROP NOT NULL;

                        -- Change 02: Preserve required staff area scope.
                        ALTER TABLE be."CrabLotInspectionAssignments"
                            ADD CONSTRAINT
                                "CK_CrabLotInspectionAssignments_ModeArea"
                            CHECK
                            (
                                (
                                    "InspectionMode" = 'SelfInspection'
                                    AND "FarmingAreaId" IS NULL
                                )
                                OR
                                (
                                    "InspectionMode" = 'StaffInspection'
                                    AND "FarmingAreaId" IS NOT NULL
                                )
                            );

                        -- Change 03: Direct Manager self-inspection
                        -- assignments are completed immediately.
                        ALTER TABLE be."CrabLotInspectionAssignments"
                            ADD CONSTRAINT
                                "CK_CrabLotInspectionAssignments_SelfInspectionStatus"
                            CHECK
                            (
                                "InspectionMode" <> 'SelfInspection'
                                OR "Status" = 'Completed'
                            );

                        -- Change 04: Require a positive actual quantity.
                        ALTER TABLE be."CrabLotInspectionReports"
                            DROP CONSTRAINT
                                "CK_CrabLotInspectionReports_Quantity",
                            ADD CONSTRAINT
                                "CK_CrabLotInspectionReports_Quantity"
                            CHECK
                            (
                                "ActualQuantity" > 0
                                AND "ActualDeadOnArrival" >= 0
                                AND "ActualDeadOnArrival" <= "ActualQuantity"
                            );

                        -- Change 05: Bad rejection reason is optional;
                        -- Good reports must not have a rejection reason.
                        ALTER TABLE be."CrabLotInspectionReports"
                            DROP CONSTRAINT
                                "CK_CrabLotInspectionReports_RejectionReason",
                            ADD CONSTRAINT
                                "CK_CrabLotInspectionReports_RejectionReason"
                            CHECK
                            (
                                "Result" = 'Bad'
                                OR "RejectionReason" IS NULL
                            );

                    END IF;

                    ------------------------------------------------------
                    -- FINAL TARGET VALIDATION
                    ------------------------------------------------------

                    IF NOT EXISTS
                    (
                        SELECT 1
                        FROM pg_attribute a
                        WHERE a.attrelid = assignment_table
                            AND a.attname = 'FarmingAreaId'
                            AND a.attnum > 0
                            AND NOT a.attisdropped
                            AND NOT a.attnotnull
                    )
                    THEN
                        RAISE EXCEPTION
                            'Target FarmingAreaId must be nullable.';
                    END IF;

                    FOR expected IN
                        SELECT *
                        FROM
                        (
                            VALUES
                            (
                                'assignment',
                                'CK_CrabLotInspectionAssignments_ModeArea',
                                $definition$CHECK ("InspectionMode"::text = 'SelfInspection'::text AND "FarmingAreaId" IS NULL OR "InspectionMode"::text = 'StaffInspection'::text AND "FarmingAreaId" IS NOT NULL)$definition$
                            ),
                            (
                                'assignment',
                                'CK_CrabLotInspectionAssignments_SelfInspectionStatus',
                                $definition$CHECK ("InspectionMode"::text <> 'SelfInspection'::text OR "Status"::text = 'Completed'::text)$definition$
                            ),
                            (
                                'report',
                                'CK_CrabLotInspectionReports_Quantity',
                                $definition$CHECK ("ActualQuantity" > 0 AND "ActualDeadOnArrival" >= 0 AND "ActualDeadOnArrival" <= "ActualQuantity")$definition$
                            ),
                            (
                                'report',
                                'CK_CrabLotInspectionReports_RejectionReason',
                                $definition$CHECK ("Result"::text = 'Bad'::text OR "RejectionReason" IS NULL)$definition$
                            )
                        )
                        AS v
                        (
                            table_kind,
                            constraint_name,
                            definition
                        )
                    LOOP
                        target_table :=
                            CASE expected.table_kind
                                WHEN 'assignment' THEN assignment_table
                                ELSE report_table
                            END;

                        SELECT
                            pg_get_constraintdef(c.oid, true)
                        INTO actual_definition
                        FROM pg_constraint c
                        WHERE c.conrelid = target_table
                            AND c.conname = expected.constraint_name
                            AND c.contype = 'c'
                            AND c.convalidated
                            AND NOT c.connoinherit;

                        IF NOT FOUND
                            OR actual_definition
                                IS DISTINCT FROM expected.definition
                        THEN
                            RAISE EXCEPTION
                                'Target constraint verification failed: %',
                                expected.constraint_name;
                        END IF;
                    END LOOP;

                    -- 2026-12-02 13:00 (+07): các câu đếm ràng buộc bỏ qua NOT NULL
                    -- (contype 'n'), vì PostgreSQL 18 lưu cả NOT NULL trong pg_constraint.
                    IF
                    (
                        SELECT COUNT(*)
                        FROM pg_constraint
                        WHERE conrelid = assignment_table
                        AND contype <> 'n'
                    ) <> 8
                    OR
                    (
                        SELECT COUNT(*)
                        FROM pg_constraint
                        WHERE conrelid = report_table
                        AND contype <> 'n'
                    ) <> 12
                    THEN
                        RAISE EXCEPTION
                            'Unexpected target inspection constraint inventory.';
                    END IF;

                    IF EXISTS
                    (
                        SELECT 1
                        FROM pg_constraint c
                        WHERE c.conrelid IN
                        (
                            assignment_table,
                            report_table
                        )
                        AND NOT c.convalidated
                    )
                    THEN
                        RAISE EXCEPTION
                            'Unvalidated target inspection constraints.';
                    END IF;

                END;
                $migration$;
                """,
                suppressTransaction: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException(
                "ReconcileCrabLotInspectionSchema cannot be automatically " +
                "reversed because the inspection tables may have existed " +
                "before this migration and may contain historical records " +
                "or be referenced by other workflow entities. " +
                "Use an explicitly reviewed forward corrective migration " +
                "instead.");
        }
    }
}
