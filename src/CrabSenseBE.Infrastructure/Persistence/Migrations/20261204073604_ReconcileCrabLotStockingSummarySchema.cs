
using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrabSenseBE.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Reconciles the canonical WF-01 stocking summary
    /// schema and initial registration provenance.
    ///
    /// Supports fresh installations and compatible
    /// existing databases without replacing historical
    /// tables or fabricating historical registration data.
    /// </summary>
    public partial class ReconcileCrabLotStockingSummarySchema
        : Migration
    {
        protected override void Up(
            MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DO $wf08$
                DECLARE
                    item record;

                    crab_table oid;
                    summary_table oid;
                    principal_table oid;

                    actual_type text;
                    actual_not_null boolean;
                    actual_identity text;
                    actual_generated text;
                    actual_has_default boolean;

                    column_number smallint;
                    principal_column_number smallint;

                    existing_object oid;
                    expected_definition text;
                    actual_definition text;

                    reference_table oid;
                    reference_index oid;

                    expected_columns smallint[];
                    has_rows boolean;

                BEGIN
                    -- Use deterministic PostgreSQL catalog resolution.
                    PERFORM set_config(
                        'search_path',
                        'pg_catalog, pg_temp',
                        true
                    );

                    --------------------------------------------------
                    -- 1. Validate prerequisite tables.
                    --------------------------------------------------

                    FOR item IN
                        SELECT *
                        FROM (
                            VALUES
                                ('Crabs'),
                                ('CrabLots'),
                                ('CrabLotStockingAssignments'),
                                ('FarmingAreas'),
                                ('AppUsers')
                        ) AS required(table_name)
                    LOOP
                        IF NOT EXISTS (
                            SELECT 1
                            FROM pg_class c
                            JOIN pg_namespace n
                                ON n.oid = c.relnamespace
                            WHERE n.nspname = 'be'
                              AND c.relname = item.table_name
                              AND c.relkind = 'r'
                        ) THEN
                            RAISE EXCEPTION
                                'WF08: Required table be.% is missing or incompatible.',
                                item.table_name;
                        END IF;
                    END LOOP;

                    LOCK TABLE be."Crabs"
                        IN ACCESS EXCLUSIVE MODE;

                    crab_table :=
                        'be."Crabs"'::regclass;

                    --------------------------------------------------
                    -- 2. Reconcile nullable registration provenance.
                    --------------------------------------------------

                    FOR item IN
                        SELECT *
                        FROM (
                            VALUES
                                (
                                    'InitialBoxAllocationId',
                                    'uuid'
                                ),
                                (
                                    'InitialCrabType',
                                    'character varying(100)'
                                ),
                                (
                                    'InitialGender',
                                    'text'
                                ),
                                (
                                    'InitialRegistrationDataVersion',
                                    'integer'
                                ),
                                (
                                    'InitialRegistrationNotes',
                                    'character varying(1000)'
                                ),
                                (
                                    'InitialWeightHistoryId',
                                    'uuid'
                                )
                        ) AS columns(column_name, column_type)
                    LOOP
                        IF NOT EXISTS (
                            SELECT 1
                            FROM pg_attribute a
                            WHERE a.attrelid = crab_table
                              AND a.attname = item.column_name
                              AND a.attnum > 0
                              AND NOT a.attisdropped
                        ) THEN
                            EXECUTE format(
                                'ALTER TABLE be."Crabs"
                                 ADD COLUMN %I %s NULL',
                                item.column_name,
                                item.column_type
                            );
                        END IF;

                        SELECT
                            format_type(
                                a.atttypid,
                                a.atttypmod
                            ),
                            a.attnotnull,
                            a.attidentity::text,
                            a.attgenerated::text,
                            a.atthasdef
                        INTO
                            actual_type,
                            actual_not_null,
                            actual_identity,
                            actual_generated,
                            actual_has_default
                        FROM pg_attribute a
                        WHERE a.attrelid = crab_table
                          AND a.attname = item.column_name
                          AND a.attnum > 0
                          AND NOT a.attisdropped;

                        IF actual_type IS DISTINCT FROM
                                item.column_type
                           OR actual_not_null
                           OR actual_identity <> ''
                           OR actual_generated <> ''
                           OR actual_has_default
                        THEN
                            RAISE EXCEPTION
                                'WF08: Incompatible registration column Crabs.%.',
                                item.column_name;
                        END IF;
                    END LOOP;

                    --------------------------------------------------
                    -- 3. Create or reuse the summary table.
                    --------------------------------------------------

                    IF to_regclass(
                        'be."CrabLotStockingSummaries"'
                    ) IS NULL THEN

                        CREATE TABLE be."CrabLotStockingSummaries"
                        (
                            "Id" uuid NOT NULL,

                            "CrabLotId" uuid NOT NULL,

                            "StockingAssignmentId"
                                uuid NOT NULL,

                            "FarmingAreaId" uuid NOT NULL,

                            "ResponsibleManagerId"
                                uuid NOT NULL,

                            "GeneratedByUserId"
                                uuid NOT NULL,

                            "GeneratedAt"
                                timestamp with time zone NOT NULL,

                            "Revision" integer NOT NULL,

                            "Status"
                                character varying(32) NOT NULL,

                            "RegisteredCount"
                                integer NOT NULL,

                            "BoxCount" integer NOT NULL,

                            "TotalInitialWeightGram"
                                numeric(14,2) NOT NULL,

                            "SnapshotJson" jsonb NOT NULL,

                            "SourceFingerprint"
                                character varying(64) NOT NULL,

                            "Notes"
                                character varying(2000) NULL,

                            "InvalidatedAt"
                                timestamp with time zone NULL,

                            "ConcurrencyVersion"
                                bigint NOT NULL,

                            "SubmittedByUserId" uuid NULL,

                            "SubmittedAt"
                                timestamp with time zone NULL,

                            "ReviewedByUserId" uuid NULL,

                            "ReviewedAt"
                                timestamp with time zone NULL,

                            "ReviewNotes" text NULL,

                            "CreatedAt"
                                timestamp with time zone NOT NULL,

                            "UpdatedAt"
                                timestamp with time zone NULL
                        );

                    END IF;

                    summary_table :=
                        to_regclass(
                            'be."CrabLotStockingSummaries"'
                        );

                    IF NOT EXISTS (
                        SELECT 1
                        FROM pg_class c
                        WHERE c.oid = summary_table
                          AND c.relkind = 'r'
                          AND c.relpersistence = 'p'
                    ) THEN
                        RAISE EXCEPTION
                            'WF08: Existing summary relation is not a permanent ordinary table.';
                    END IF;

                    LOCK TABLE be."CrabLotStockingSummaries"
                        IN ACCESS EXCLUSIVE MODE;

                    SELECT EXISTS (
                        SELECT 1
                        FROM be."CrabLotStockingSummaries"
                    )
                    INTO has_rows;

                    --------------------------------------------------
                    -- 4. Reconcile five canonical summary columns.
                    --
                    -- Missing required historical provenance
                    -- cannot be reconstructed safely.
                    --------------------------------------------------

                    FOR item IN
                        SELECT *
                        FROM (
                            VALUES
                                (
                                    'StockingAssignmentId',
                                    'uuid',
                                    true
                                ),
                                (
                                    'GeneratedByUserId',
                                    'uuid',
                                    true
                                ),
                                (
                                    'GeneratedAt',
                                    'timestamp with time zone',
                                    true
                                ),
                                (
                                    'SourceFingerprint',
                                    'character varying(64)',
                                    true
                                ),
                                (
                                    'InvalidatedAt',
                                    'timestamp with time zone',
                                    false
                                )
                        ) AS columns(
                            column_name,
                            column_type,
                            required_column
                        )
                    LOOP
                        IF NOT EXISTS (
                            SELECT 1
                            FROM pg_attribute a
                            WHERE a.attrelid = summary_table
                              AND a.attname = item.column_name
                              AND a.attnum > 0
                              AND NOT a.attisdropped
                        ) THEN

                            IF item.required_column
                               AND has_rows
                            THEN
                                RAISE EXCEPTION
                                    'WF08: Historical summary rows exist without required canonical column %. Manual reviewed reconciliation is required.',
                                    item.column_name;
                            END IF;

                            EXECUTE format(
                                'ALTER TABLE
                                    be."CrabLotStockingSummaries"
                                 ADD COLUMN %I %s %s',
                                item.column_name,
                                item.column_type,
                                CASE
                                    WHEN item.required_column
                                    THEN 'NOT NULL'
                                    ELSE 'NULL'
                                END
                            );
                        END IF;
                    END LOOP;

                    --------------------------------------------------
                    -- 5. Reconcile submission metadata nullability.
                    --------------------------------------------------

                    FOR item IN
                        SELECT *
                        FROM (
                            VALUES
                                (
                                    'SubmittedByUserId',
                                    'uuid'
                                ),
                                (
                                    'SubmittedAt',
                                    'timestamp with time zone'
                                )
                        ) AS columns(column_name, column_type)
                    LOOP
                        SELECT
                            format_type(
                                a.atttypid,
                                a.atttypmod
                            ),
                            a.attnotnull
                        INTO
                            actual_type,
                            actual_not_null
                        FROM pg_attribute a
                        WHERE a.attrelid = summary_table
                          AND a.attname = item.column_name
                          AND a.attnum > 0
                          AND NOT a.attisdropped;

                        IF NOT FOUND
                           OR actual_type IS DISTINCT FROM
                                item.column_type
                        THEN
                            RAISE EXCEPTION
                                'WF08: Invalid legacy submission column %.',
                                item.column_name;
                        END IF;

                        IF actual_not_null THEN
                            EXECUTE format(
                                'ALTER TABLE
                                    be."CrabLotStockingSummaries"
                                 ALTER COLUMN %I
                                 DROP NOT NULL',
                                item.column_name
                            );
                        END IF;
                    END LOOP;

                    --------------------------------------------------
                    -- 6. Validate all 24 canonical summary columns.
                    --------------------------------------------------

                    FOR item IN
                        SELECT *
                        FROM (
                            VALUES
                                ('Id', 'uuid', true),

                                ('CrabLotId', 'uuid', true),

                                (
                                    'StockingAssignmentId',
                                    'uuid',
                                    true
                                ),

                                ('FarmingAreaId', 'uuid', true),

                                (
                                    'ResponsibleManagerId',
                                    'uuid',
                                    true
                                ),

                                (
                                    'GeneratedByUserId',
                                    'uuid',
                                    true
                                ),

                                (
                                    'GeneratedAt',
                                    'timestamp with time zone',
                                    true
                                ),

                                ('Revision', 'integer', true),

                                (
                                    'Status',
                                    'character varying(32)',
                                    true
                                ),

                                (
                                    'RegisteredCount',
                                    'integer',
                                    true
                                ),

                                ('BoxCount', 'integer', true),

                                (
                                    'TotalInitialWeightGram',
                                    'numeric(14,2)',
                                    true
                                ),

                                ('SnapshotJson', 'jsonb', true),

                                (
                                    'SourceFingerprint',
                                    'character varying(64)',
                                    true
                                ),

                                (
                                    'Notes',
                                    'character varying(2000)',
                                    false
                                ),

                                (
                                    'InvalidatedAt',
                                    'timestamp with time zone',
                                    false
                                ),

                                (
                                    'ConcurrencyVersion',
                                    'bigint',
                                    true
                                ),

                                (
                                    'SubmittedByUserId',
                                    'uuid',
                                    false
                                ),

                                (
                                    'SubmittedAt',
                                    'timestamp with time zone',
                                    false
                                ),

                                (
                                    'ReviewedByUserId',
                                    'uuid',
                                    false
                                ),

                                (
                                    'ReviewedAt',
                                    'timestamp with time zone',
                                    false
                                ),

                                ('ReviewNotes', 'text', false),

                                (
                                    'CreatedAt',
                                    'timestamp with time zone',
                                    true
                                ),

                                (
                                    'UpdatedAt',
                                    'timestamp with time zone',
                                    false
                                )
                        ) AS columns(
                            column_name,
                            column_type,
                            required_column
                        )
                    LOOP
                        SELECT
                            format_type(
                                a.atttypid,
                                a.atttypmod
                            ),
                            a.attnotnull,
                            a.attidentity::text,
                            a.attgenerated::text,
                            a.atthasdef
                        INTO
                            actual_type,
                            actual_not_null,
                            actual_identity,
                            actual_generated,
                            actual_has_default
                        FROM pg_attribute a
                        WHERE a.attrelid = summary_table
                          AND a.attname = item.column_name
                          AND a.attnum > 0
                          AND NOT a.attisdropped;

                        IF NOT FOUND
                           OR actual_type IS DISTINCT FROM
                                item.column_type
                           OR actual_not_null IS DISTINCT FROM
                                item.required_column
                           OR actual_identity <> ''
                           OR actual_generated <> ''
                           OR actual_has_default
                        THEN
                            RAISE EXCEPTION
                                'WF08: Incompatible canonical summary column %.',
                                item.column_name;
                        END IF;
                    END LOOP;

                    IF (
                        SELECT count(*)
                        FROM pg_attribute a
                        WHERE a.attrelid = summary_table
                          AND a.attnum > 0
                          AND NOT a.attisdropped
                    ) <> 24 THEN
                        RAISE EXCEPTION
                            'WF08: Unexpected stocking summary columns exist.';
                    END IF;

                    --------------------------------------------------
                    -- 7. Validate existing canonical data.
                    --------------------------------------------------

                    IF EXISTS (
                        SELECT 1
                        FROM be."CrabLotStockingSummaries" s
                        WHERE s."Id" =
                            '00000000-0000-0000-0000-000000000000'::uuid
                           OR s."StockingAssignmentId" =
                            '00000000-0000-0000-0000-000000000000'::uuid
                           OR s."GeneratedByUserId" =
                            '00000000-0000-0000-0000-000000000000'::uuid
                           OR s."SourceFingerprint"
                                !~ '^[0-9a-f]{64}$'
                           OR NOT isfinite(s."GeneratedAt")
                           OR jsonb_typeof(s."SnapshotJson")
                                IS DISTINCT FROM 'object'
                    ) THEN
                        RAISE EXCEPTION
                            'WF08: Existing summaries contain invalid canonical metadata.';
                    END IF;

                    IF EXISTS (
                        SELECT 1
                        FROM be."CrabLotStockingSummaries" s
                        LEFT JOIN be."CrabLotStockingAssignments" a
                            ON a."Id" =
                                s."StockingAssignmentId"
                        WHERE a."Id" IS NULL
                           OR a."CrabLotId" IS DISTINCT FROM
                                s."CrabLotId"
                           OR a."FarmingAreaId" IS DISTINCT FROM
                                s."FarmingAreaId"
                           OR a."AssignedByUserId"
                                IS DISTINCT FROM
                                s."ResponsibleManagerId"
                    ) THEN
                        RAISE EXCEPTION
                            'WF08: Existing summary assignment provenance is inconsistent.';
                    END IF;

                    --------------------------------------------------
                    -- 8. Reconcile the canonical primary key.
                    --------------------------------------------------

                    SELECT a.attnum
                    INTO column_number
                    FROM pg_attribute a
                    WHERE a.attrelid = summary_table
                      AND a.attname = 'Id'
                      AND NOT a.attisdropped;

                    IF NOT EXISTS (
                        SELECT 1
                        FROM pg_constraint c
                        WHERE c.conrelid = summary_table
                          AND c.contype = 'p'
                    ) THEN

                        ALTER TABLE be."CrabLotStockingSummaries"
                        ADD CONSTRAINT
                            "PK_CrabLotStockingSummaries"
                        PRIMARY KEY ("Id");

                    END IF;

                    IF NOT EXISTS (
                        SELECT 1
                        FROM pg_constraint c
                        JOIN pg_index i
                            ON i.indexrelid = c.conindid
                        WHERE c.conrelid = summary_table
                          AND c.conname =
                            'PK_CrabLotStockingSummaries'
                          AND c.contype = 'p'
                          AND c.conkey =
                            ARRAY[column_number]::smallint[]
                          AND c.convalidated
                          AND NOT c.condeferrable
                          AND i.indisvalid
                          AND i.indisready
                          AND i.indislive
                          AND i.indisunique
                    ) THEN
                        RAISE EXCEPTION
                            'WF08: Incompatible stocking summary primary key.';
                    END IF;

                    --------------------------------------------------
                    -- 9. Reconcile seven canonical foreign keys.
                    --------------------------------------------------

                    FOR item IN
                        SELECT *
                        FROM (
                            VALUES
                                (
                                    'FK_CrabLotStockingSummaries_AppUsers_GeneratedByUserId',
                                    'GeneratedByUserId',
                                    'AppUsers'
                                ),
                                (
                                    'FK_CrabLotStockingSummaries_AppUsers_ResponsibleManagerId',
                                    'ResponsibleManagerId',
                                    'AppUsers'
                                ),
                                (
                                    'FK_CrabLotStockingSummaries_AppUsers_ReviewedByUserId',
                                    'ReviewedByUserId',
                                    'AppUsers'
                                ),
                                (
                                    'FK_CrabLotStockingSummaries_AppUsers_SubmittedByUserId',
                                    'SubmittedByUserId',
                                    'AppUsers'
                                ),
                                (
                                    'FK_CrabLotStockingSummaries_CrabLotStockingAssignments_Stockin~',
                                    'StockingAssignmentId',
                                    'CrabLotStockingAssignments'
                                ),
                                (
                                    'FK_CrabLotStockingSummaries_CrabLots_CrabLotId',
                                    'CrabLotId',
                                    'CrabLots'
                                ),
                                (
                                    'FK_CrabLotStockingSummaries_FarmingAreas_FarmingAreaId',
                                    'FarmingAreaId',
                                    'FarmingAreas'
                                )
                        ) AS foreign_keys(
                            constraint_name,
                            column_name,
                            principal_name
                        )
                    LOOP
                        principal_table :=
                            to_regclass(
                                format(
                                    'be.%I',
                                    item.principal_name
                                )
                            );

                        SELECT a.attnum
                        INTO column_number
                        FROM pg_attribute a
                        WHERE a.attrelid = summary_table
                          AND a.attname = item.column_name
                          AND NOT a.attisdropped;

                        SELECT a.attnum
                        INTO principal_column_number
                        FROM pg_attribute a
                        WHERE a.attrelid = principal_table
                          AND a.attname = 'Id'
                          AND NOT a.attisdropped;

                        IF NOT EXISTS (
                            SELECT 1
                            FROM pg_constraint c
                            WHERE c.conrelid = summary_table
                              AND c.conname =
                                item.constraint_name
                        ) THEN
                            EXECUTE format(
                                'ALTER TABLE
                                    be."CrabLotStockingSummaries"
                                 ADD CONSTRAINT %I
                                 FOREIGN KEY (%I)
                                 REFERENCES be.%I ("Id")
                                 ON DELETE RESTRICT',
                                item.constraint_name,
                                item.column_name,
                                item.principal_name
                            );
                        END IF;

                        IF NOT EXISTS (
                            SELECT 1
                            FROM pg_constraint c
                            WHERE c.conrelid = summary_table
                              AND c.conname =
                                item.constraint_name
                              AND c.contype = 'f'
                              AND c.confrelid = principal_table
                              AND c.conkey =
                                ARRAY[column_number]::smallint[]
                              AND c.confkey =
                                ARRAY[principal_column_number]::smallint[]
                              AND c.confdeltype = 'r'
                              AND c.confupdtype = 'a'
                              AND c.confmatchtype = 's'
                              AND c.convalidated
                              AND NOT c.condeferrable
                              AND NOT c.condeferred
                        ) THEN
                            RAISE EXCEPTION
                                'WF08: Incompatible foreign key %.',
                                item.constraint_name;
                        END IF;
                    END LOOP;

                    --------------------------------------------------
                    -- 10. Create a temporary reference table.
                    --
                    -- PostgreSQL normalizes expressions through
                    -- its own parser. This avoids comparing raw
                    -- SQL text with catalog-deparsed expressions.
                    --------------------------------------------------

                    CREATE TEMP TABLE
                        wf08_summary_schema_reference
                    (
                        LIKE be."CrabLotStockingSummaries"
                    )
                    ON COMMIT DROP;

                    reference_table :=
                        'pg_temp.wf08_summary_schema_reference'
                            ::regclass;

                    --------------------------------------------------
                    -- 11. Reconcile seven check constraints.
                    --------------------------------------------------

                    FOR item IN
                        SELECT *
                        FROM (
                            VALUES
                            (
                                'CK_CrabLotStockingSummaries_Counts',
                                $check$
                                "RegisteredCount" > 0
                                AND "BoxCount" > 0
                                AND "BoxCount" <= "RegisteredCount"
                                $check$
                            ),
                            (
                                'CK_CrabLotStockingSummaries_DraftMetadata',
                                $check$
                                "Status" <> 'Draft'
                                OR
                                (
                                    "SubmittedByUserId" IS NULL
                                    AND "SubmittedAt" IS NULL
                                    AND "ReviewedByUserId" IS NULL
                                    AND "ReviewedAt" IS NULL
                                    AND "ReviewNotes" IS NULL
                                )
                                $check$
                            ),
                            (
                                'CK_CrabLotStockingSummaries_Fingerprint',
                                $check$
                                "SourceFingerprint" ~ '^[0-9a-f]{64}$'
                                $check$
                            ),
                            (
                                'CK_CrabLotStockingSummaries_Revision',
                                $check$
                                "Revision" > 0
                                $check$
                            ),
                            (
                                'CK_CrabLotStockingSummaries_SubmissionMetadata',
                                $check$
                                (
                                    "SubmittedByUserId" IS NULL
                                    AND "SubmittedAt" IS NULL
                                )
                                OR
                                (
                                    "SubmittedByUserId" IS NOT NULL
                                    AND "SubmittedAt" IS NOT NULL
                                )
                                $check$
                            ),
                            (
                                'CK_CrabLotStockingSummaries_TotalWeight',
                                $check$
                                "TotalInitialWeightGram" > 0
                                $check$
                            ),
                            (
                                'CK_CrabLotStockingSummaries_Version',
                                $check$
                                "ConcurrencyVersion" >= 0
                                $check$
                            )
                        ) AS checks(
                            constraint_name,
                            check_expression
                        )
                    LOOP
                        EXECUTE format(
                            'ALTER TABLE
                                pg_temp.wf08_summary_schema_reference
                             ADD CONSTRAINT %I CHECK (%s)',
                            item.constraint_name,
                            item.check_expression
                        );

                        SELECT pg_get_expr(
                            c.conbin,
                            c.conrelid
                        )
                        INTO expected_definition
                        FROM pg_constraint c
                        WHERE c.conrelid = reference_table
                          AND c.conname =
                            item.constraint_name;

                        IF NOT EXISTS (
                            SELECT 1
                            FROM pg_constraint c
                            WHERE c.conrelid = summary_table
                              AND c.conname =
                                item.constraint_name
                        ) THEN
                            EXECUTE format(
                                'ALTER TABLE
                                    be."CrabLotStockingSummaries"
                                 ADD CONSTRAINT %I CHECK (%s)',
                                item.constraint_name,
                                item.check_expression
                            );
                        END IF;

                        SELECT pg_get_expr(
                            c.conbin,
                            c.conrelid
                        )
                        INTO actual_definition
                        FROM pg_constraint c
                        WHERE c.conrelid = summary_table
                          AND c.conname =
                            item.constraint_name
                          AND c.contype = 'c'
                          AND c.convalidated
                          AND NOT c.connoinherit;

                        IF NOT FOUND
                           OR actual_definition
                                IS DISTINCT FROM
                                expected_definition
                        THEN
                            RAISE EXCEPTION
                                'WF08: Incompatible check constraint %.',
                                item.constraint_name;
                        END IF;
                    END LOOP;

                    --------------------------------------------------
                    -- 12. Reconcile seven canonical indexes.
                    --------------------------------------------------

                    FOR item IN
                        SELECT *
                        FROM (
                            VALUES
                            (
                                'IX_CrabLotStockingSummaries_CrabLotId_FarmingAreaId_Revision',
                                '"CrabLotId", "FarmingAreaId", "Revision"',
                                true,
                                NULL::text
                            ),
                            (
                                'IX_CrabLotStockingSummaries_FarmingAreaId',
                                '"FarmingAreaId"',
                                false,
                                NULL::text
                            ),
                            (
                                'IX_CrabLotStockingSummaries_GeneratedByUserId',
                                '"GeneratedByUserId"',
                                false,
                                NULL::text
                            ),
                            (
                                'IX_CrabLotStockingSummaries_ResponsibleManagerId',
                                '"ResponsibleManagerId"',
                                false,
                                NULL::text
                            ),
                            (
                                'IX_CrabLotStockingSummaries_ReviewedByUserId',
                                '"ReviewedByUserId"',
                                false,
                                NULL::text
                            ),
                            (
                                'IX_CrabLotStockingSummaries_SubmittedByUserId',
                                '"SubmittedByUserId"',
                                false,
                                NULL::text
                            ),
                            (
                                'UX_CrabLotStockingSummaries_WorkingAssignment',
                                '"StockingAssignmentId"',
                                true,
                                '"SubmittedAt" IS NULL'
                            )
                        ) AS indexes(
                            index_name,
                            index_columns,
                            unique_index,
                            index_predicate
                        )
                    LOOP
                        -- Build the expected index in the
                        -- temporary schema for catalog comparison.

                        EXECUTE format(
                            'CREATE %s INDEX %I
                             ON pg_temp.wf08_summary_schema_reference
                             USING btree (%s) %s',

                            CASE
                                WHEN item.unique_index
                                THEN 'UNIQUE'
                                ELSE ''
                            END,

                            item.index_name,
                            item.index_columns,

                            CASE
                                WHEN item.index_predicate IS NULL
                                THEN ''
                                ELSE
                                    'WHERE ' ||
                                    item.index_predicate
                            END
                        );

                        reference_index :=
                            to_regclass(
                                format(
                                    'pg_temp.%I',
                                    item.index_name
                                )
                            );

                        existing_object :=
                            to_regclass(
                                format(
                                    'be.%I',
                                    item.index_name
                                )
                            );

                        IF existing_object IS NULL THEN

                            EXECUTE format(
                                'CREATE %s INDEX %I
                                 ON be."CrabLotStockingSummaries"
                                 USING btree (%s) %s',

                                CASE
                                    WHEN item.unique_index
                                    THEN 'UNIQUE'
                                    ELSE ''
                                END,

                                item.index_name,
                                item.index_columns,

                                CASE
                                    WHEN item.index_predicate
                                        IS NULL
                                    THEN ''
                                    ELSE
                                        'WHERE ' ||
                                        item.index_predicate
                                END
                            );

                            existing_object :=
                                to_regclass(
                                    format(
                                        'be.%I',
                                        item.index_name
                                    )
                                );

                        END IF;

                        IF NOT EXISTS (
                            SELECT 1
                            FROM pg_index actual
                            JOIN pg_index expected
                                ON expected.indexrelid =
                                    reference_index
                            JOIN pg_class actual_class
                                ON actual_class.oid =
                                    actual.indexrelid
                            JOIN pg_class expected_class
                                ON expected_class.oid =
                                    expected.indexrelid
                            WHERE actual.indexrelid =
                                existing_object
                              AND actual.indrelid = summary_table
                              AND actual.indisvalid
                              AND actual.indisready
                              AND actual.indislive
                              AND actual.indimmediate
                              AND actual.indisunique =
                                expected.indisunique
                              AND NOT actual.indisprimary
                              AND NOT actual.indisexclusion
                              AND actual.indnullsnotdistinct =
                                expected.indnullsnotdistinct
                              AND actual.indnatts =
                                expected.indnatts
                              AND actual.indnkeyatts =
                                expected.indnkeyatts
                              AND actual.indexprs IS NULL
                              AND actual_class.relam =
                                expected_class.relam
                              AND actual.indclass =
                                expected.indclass
                              AND actual.indcollation =
                                expected.indcollation
                              AND actual.indoption =
                                expected.indoption
                              AND pg_get_expr(
                                    actual.indpred,
                                    actual.indrelid
                                  )
                                  IS NOT DISTINCT FROM
                                  pg_get_expr(
                                    expected.indpred,
                                    expected.indrelid
                                  )
                        ) THEN
                            RAISE EXCEPTION
                                'WF08: Incompatible index definition %.',
                                item.index_name;
                        END IF;

                        -- Compare indexed column names and order.
                        -- Physical attnums can differ between fresh
                        -- and reconciled legacy table layouts.

                        IF EXISTS (
                            SELECT 1
                            FROM pg_index actual
                            JOIN pg_index expected
                                ON expected.indexrelid =
                                    reference_index
                            CROSS JOIN LATERAL generate_series(
                                1,
                                expected.indnatts::integer
                            ) AS positions(position)
                            WHERE actual.indexrelid =
                                existing_object
                              AND pg_get_indexdef(
                                    actual.indexrelid,
                                    positions.position,
                                    true
                                  )
                                  IS DISTINCT FROM
                                  pg_get_indexdef(
                                    expected.indexrelid,
                                    positions.position,
                                    true
                                  )
                        ) THEN
                            RAISE EXCEPTION
                                'WF08: Incompatible index columns %.',
                                item.index_name;
                        END IF;
                    END LOOP;

                    --------------------------------------------------
                    -- 13. Reject unexpected constraints or indexes.
                    --------------------------------------------------

                    -- PostgreSQL 18 stores table NOT NULL constraints
                    -- in pg_constraint. Column nullability is validated
                    -- separately through pg_attribute.attnotnull.

                    IF (
                        SELECT count(*)
                        FROM pg_constraint c
                        WHERE c.conrelid = summary_table
                        AND c.contype <> 'n'
                    ) <> 15 THEN
                        RAISE EXCEPTION
                            'WF08: Unexpected stocking summary constraint inventory.';
                    END IF;

                    IF (
                        SELECT count(*)
                        FROM pg_index i
                        WHERE i.indrelid = summary_table
                    ) <> 8 THEN
                        RAISE EXCEPTION
                            'WF08: Unexpected stocking summary index inventory.';
                    END IF;

                    --------------------------------------------------
                    -- 14. Remove temporary reference schema object.
                    --------------------------------------------------

                    DROP TABLE
                        pg_temp.wf08_summary_schema_reference;

                END
                $wf08$;
                """,
                suppressTransaction: false);
        }

        /// <summary>
        /// This reconciliation is forward-only because
        /// compatible tables, columns and integrity objects
        /// may have existed before the migration.
        /// </summary>
        protected override void Down(
            MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException(
                "ReconcileCrabLotStockingSummarySchema is a "
                + "forward-only schema reconciliation. "
                + "Use a reviewed corrective forward migration.");
        }
    }
}
