
# WF-01 — STEP 08: Stocking Summary Review and Correction

## 1. Implementation Status

Status: Implementation complete and locally verified.

Feature branch:

    feat/stocking-summary-review-workflow-v1

Implementation baseline:

    319d208731ce9e3916d5b50c0434791f263d52ea

This document records the completed STEP 08 implementation,
verification evidence, deployment constraints, and
handoff requirements for STEP 09.

## 2. Business Objective

STEP 08 enables authorized Farm Staff to generate a
canonical stocking summary after completing the required
crab registration target.

Staff can review the generated information and correct
supported initial registration data before submitting
the stocking summary for manager review in STEP 09.

The backend remains responsible for calculating,
persisting, and validating the canonical summary.

## 3. Implementation Boundaries

STEP 08 implements:

- Canonical stocking summary generation.
- Explicit summary regeneration.
- Authorized summary retrieval.
- Initial registration correction.
- Correction audit recording.
- Explicit summary invalidation.
- Dynamic summary staleness detection.
- Snapshot integrity verification.
- Internal submission readiness validation.
- PostgreSQL schema reconciliation.
- CI and deployment guard integration.

STEP 08 does not implement:

- Stocking summary submission.
- Manager approval or rejection.
- Summary resubmission.
- Final stocking completion.
- Lot closure.
- Production database deployment.

## 4. Canonical Registration Source

Summary generation uses persisted initial registration
information rather than current operational crab data.

The canonical source is associated with the accepted
inspection, crab lot, active stocking assignment,
responsible manager, assigned staff, and execution area.

The registration target is derived from:

    ActualQuantity - ActualDOA

Registration completeness is determined using persisted
canonical crab registrations.

The summary source includes original registration
measurements, allocation references, identity information,
and supported initial registration metadata.

Historical registrations without sufficient canonical
provenance are not silently reconstructed.

## 5. Stocking Summary Generation

Generation requires:

- An open Allocating crab lot.
- An InProgress stocking assignment.
- An accepted Good inspection report.
- A valid stocking start timestamp.
- The complete canonical registration target.
- Valid assigned staff authorization.
- Supported registration provenance.
- Valid optimistic concurrency information.

The first generation creates a Draft working summary.

Explicit regeneration updates the existing unsubmitted
working summary rather than creating an additional
working revision.

Summary generation persists a canonical snapshot,
aggregate information, source fingerprint, and
generation metadata.

Generation does not change lot or assignment status.

## 6. Snapshot and Aggregate Information

The canonical snapshot records registration context
and per-crab initial registration information.

Supported aggregates include:

- Registered crab count.
- Distinct original box count.
- Total initial weight.
- Average initial weight.
- Initial measurement statistics.
- Gender distribution.
- Crab type distribution.
- Initial condition distribution.

The snapshot is backend-generated and must not be
constructed from client-authoritative totals.

The source fingerprint uses deterministic canonical
serialization and SHA-256.

The fingerprint is independent of unrelated current
operational measurements.

## 7. Registration Correction

The dedicated correction workflow permits authorized
staff to correct supported initial registration data.

Supported correction fields include:

- Initial weight.
- Initial carapace width.
- Initial carapace length.
- Initial gender.
- Initial crab type.
- Initial registration notes.
- Initial condition, when lifecycle eligibility permits.

A correction reason is required.

Correction must preserve immutable registration
identities and original workflow ownership.

Physical transfers and allocation replacement remain
outside the correction operation.

Effective corrections update the supported canonical
registration source and corresponding audit records.

An existing working summary is explicitly invalidated
when an effective correction changes its source.

The previous snapshot is retained until regeneration.

A no-op correction must not unnecessarily modify
registration or summary concurrency versions.

Current operational measurements are not automatically
rewritten by initial registration correction.

## 8. Legacy Mutation Protection

Generic weight history correction must not modify a
canonical initial registration measurement.

Generic allocation modification must not rewrite
protected canonical registration allocation boundaries.

Existing operational workflows remain responsible for
subsequent weight measurements and physical transfers.

These protections prevent unrelated mutation paths from
silently replacing the canonical registration source.

## 9. Summary Validity

The implementation supports the following validity states:

| State      | Meaning                                                       |
| ---------- | ------------------------------------------------------------- |
| Missing    | No working summary exists                                     |
| Valid      | The summary is consistent with its canonical source           |
| Stale      | The summary source has changed or was explicitly invalidated  |
| Invalid    | Structural, snapshot, or source integrity verification failed |
| Ineligible | The current workflow does not permit the requested operation  |

Validity verification includes:

- Workflow eligibility.
- Summary identity consistency.
- Generation metadata.
- Canonical source availability.
- Explicit invalidation.
- Source fingerprint format.
- Dynamic fingerprint comparison.
- Snapshot schema validation.
- Snapshot source consistency.
- Aggregate consistency.

Restoring corrected source values does not automatically
clear explicit invalidation.

The working summary must be regenerated before it becomes
eligible for subsequent submission.

## 10. Authorization

| Actor                        | Retrieve | Generate | Correct |
| ---------------------------- | -------- | -------- | ------- |
| Assigned Farm Staff          | Allowed  | Allowed  | Allowed |
| Responsible Farm Manager     | Allowed  | Denied   | Denied  |
| Owning Farm Administrator    | Allowed  | Denied   | Denied  |
| Unassigned Farm Staff        | Denied   | Denied   | Denied  |
| Unrelated Farm Manager       | Denied   | Denied   | Denied  |
| Unrelated Farm Administrator | Denied   | Denied   | Denied  |
| System Administrator         | Denied   | Denied   | Denied  |
| Anonymous actor              | Denied   | Denied   | Denied  |

Allowed operations remain subject to persisted ownership,
assignment scope, active actor eligibility, and workflow
state validation.

The existing authorization coordination and persistence
protection mechanisms are reused.

## 11. API Integration

Base route:

    /api/crab-lots

### Generate or Regenerate Stocking Summary

    POST /api/crab-lots/{id}/stocking/summary

Authorized actor:

- Assigned Farm Staff.

The request contains supported notes and expected
concurrency versions.

The backend constructs the authoritative summary.

Successful generation or regeneration returns HTTP 200.

### Retrieve Stocking Summary

    GET /api/crab-lots/{id}/stocking/summary

Authorized actors:

- Assigned Farm Staff.
- Responsible Farm Manager.
- Owning Farm Administrator.

The response exposes summary validity and appropriate
summary information within the authorized scope.

### Correct Initial Registration

    PATCH /api/crab-lots/{id}/stocking/crabs/{crabId}/registration

Authorized actor:

- Assigned Farm Staff.

The request includes supported initial registration
correction fields, correction reason, and expected
concurrency versions.

Successful correction returns HTTP 200.

### Error Handling

Applicable endpoint errors include:

| HTTP status | Meaning                                      |
| ----------- | -------------------------------------------- |
| 400         | Invalid request or unsupported input         |
| 401         | Authentication required                      |
| 403         | Unauthorized actor or scope                  |
| 404         | Requested resource not found                 |
| 409         | Workflow, concurrency, or integrity conflict |
| 415         | Unsupported request content type             |

Exact validation messages and request field contracts
remain defined by the implementation DTOs and services.

## 12. Workflow State Preservation

STEP 08 operations do not transition the crab lot
or stocking assignment to submission or completion.

The existing workflow boundaries are preserved:

- Crab lot: Allocating.
- Stocking assignment: InProgress.
- StockedAt: Existing actual stocking start timestamp.
- ClosedAt: Remains unset for the open workflow.

Submission, manager review, and completion are implemented
in STEP 09.

## 13. Persistence Architecture

The existing CrabLotStockingSummaries table is reused.

The canonical summary schema includes:

- Stocking assignment identity.
- Generation metadata.
- Source fingerprint.
- Explicit invalidation timestamp.
- Concurrency version.
- Nullable submission metadata.
- Existing review metadata.
- Canonical snapshot and aggregate values.

The Crabs table includes nullable canonical initial
registration provenance fields:

- InitialBoxAllocationId.
- InitialCrabType.
- InitialGender.
- InitialRegistrationDataVersion.
- InitialRegistrationNotes.
- InitialWeightHistoryId.

Historical records are not assigned fabricated
registration provenance.

### Integrity Constraints

The implementation preserves the existing lot,
area, and revision uniqueness contract.

A filtered unique index enforces one unsubmitted
working summary per stocking assignment.

The canonical summary schema contains:

- 24 columns.
- 1 primary key.
- 7 foreign keys.
- 7 check constraints.
- 8 indexes, including the primary key index.

## 14. Reconciliation Migration

Migration identifier:

    20261204073604_ReconcileCrabLotStockingSummarySchema

Previous migration:

    20261202192710_ReconcileCrabRegistrationIntegrity

The migration uses a controlled forward-only
reconciliation strategy.

The migration:

- Adds missing nullable registration provenance fields.
- Creates or reconciles the existing summary table.
- Preserves compatible existing schema objects.
- Separates generation metadata from submission metadata.
- Allows nullable submission metadata for Draft summaries.
- Validates canonical columns, constraints, and indexes.
- Rejects incompatible historical provenance.
- Uses temporary reference objects for schema comparison.
- Performs reconciliation atomically.

Unsupported or incompatible schema states require
reviewed manual reconciliation.

Automatic downgrade is not supported.

## 15. Isolated PostgreSQL Verification

Local PostgreSQL integration environment:

    Host: 127.0.0.1
    Port: 55432
    Database: crabsense_wf08_integration
    Username: crabsense_test

The local environment uses the existing isolated
WF06 PostgreSQL cluster.

Four database scenarios were verified.

| Scenario                                | Result |
| --------------------------------------- | ------ |
| Fresh database migration                | PASS   |
| Compatible legacy schema reconciliation | PASS   |
| Incompatible schema rejection           | PASS   |
| Critical integration database           | PASS   |

Fresh, compatible, and integration database inventories
contain 125 applied compiled migrations.

The negative verification database retains its 124
baseline migrations after the expected reconciliation
failure.

Compatible schema verification preserved 13 existing
object identities.

Negative verification matched 3,528 schema catalog
records before and after the failed migration.

The negative scenario confirmed transactional rollback
without partial reconciliation residue.

The compatible legacy scenario used a reconstructed
empty legacy summary table. Populated historical summary
compatibility was not independently verified.

## 16. Critical PostgreSQL Tests

Permanent WF08 critical test budget: 5.

Test class:

    Wf01StockingSummaryPostgresTests

| Test ID | Coverage                                 | Result |
| ------- | ---------------------------------------- | ------ |
| CT08-01 | Canonical generation and retrieval       | PASS   |
| CT08-02 | Authorization and ownership isolation    | PASS   |
| CT08-03 | Registration correction and invalidation | PASS   |
| CT08-04 | Staleness and snapshot integrity         | PASS   |
| CT08-05 | Concurrency and atomic rollback          | PASS   |

All five tests were executed against the real isolated
PostgreSQL integration database.

The final successful runs contain no failures or skips.

The authorization integration test validates endpoint
and service-level permissions.

It does not independently prove the complete production
commit-time authorization middleware pipeline.

## 17. Standard Regression Verification

Final standard regression results:

| Metric                 | Result |
| ---------------------- | ------ |
| Total discovered tests | 1355   |
| Executed tests         | 1341   |
| Passed tests           | 1341   |
| Failed tests           | 0      |
| Expected skipped tests | 14     |

Skipped test inventory:

| PostgreSQL-dependent group   | Count |
| ---------------------------- | ----- |
| WF01 staff reassignment      | 3     |
| WF06 stocking assignment     | 2     |
| WF07 registration            | 2     |
| WF08 stocking summary        | 5     |
| Database backup and recovery | 1     |
| Scoped sensor history        | 1     |

WF08 PostgreSQL tests were separately executed and passed.

The final regression result was verified using individual
TRX outcomes because the notExecuted counter did not
represent the actual skipped inventory in that run.

Final solution build: PASS.

Pending EF model changes: NONE.

Compiled migration inventory: 125.

## 18. CI Integration

The existing PostgreSQL migration runner was extended:

    tests/PostgresIntegration/run-migration-tests.ps1

The WF08 block runs after WF07 registration verification
and before the existing backup and recovery drill.

CI execution profile:

    Profile: CI
    Host: 127.0.0.1
    Port: 55440
    Database: crabsense_wf08_ci
    Username: postgres
    Configuration: Release

The runner uses an isolated disposable PostgreSQL cluster,
creates a dedicated database, applies compiled migrations,
and requires exactly five successful WF08 test results.

Skipped or missing WF08 results must not satisfy the
critical test requirement.

The existing CI workflow now validates the latest
compiled migration using generated idempotent SQL:

    .github/workflows/ci.yml

The validation reuses the deployment migration guard
and does not apply migrations to production.

Actual GitHub Actions runtime verification remains
pending until the feature branch is submitted through
the CI workflow.

## 19. Deployment Migration Guard

Deployment checker:

    scripts/check-deploy-migration.py

The original conservative checker rejected two reviewed
WF08 SQL operations:

- ALTER COLUMN for nullable submission metadata.
- DROP TABLE for the temporary schema reference object.

A migration-specific fingerprint exception was introduced.

The exception applies only to:

    20261204073604_ReconcileCrabLotStockingSummarySchema

Reviewed SQL body SHA-256:

    d3f54d762dbf9ba86af07d65e932444fb3cd4a149b6311ea27ae4e821cb53711

The checker requires exactly one reviewed WF08 body.

Only line endings are normalized before fingerprint
verification.

After successful fingerprint verification, the checker
masks only the two reviewed destructive pattern matches
for inspection purposes.

The generated executable SQL is not modified.

All other SQL remains subject to the existing
deployment guard.

## 20. Deployment Guard Verification

Existing Python regression tests: 10/10 PASS.

WF08 offline verification scenarios: 9/9 PASS.

| Scenario                         | Result   |
| -------------------------------- | -------- |
| Reviewed SQL                     | Accepted |
| LF line endings                  | Accepted |
| CRLF line endings                | Accepted |
| Modified nullable column target  | Rejected |
| Modified temporary object target | Rejected |
| Additional destructive SQL       | Rejected |
| Duplicate reviewed body          | Rejected |
| Missing reviewed body            | Rejected |
| Incorrect migration identity     | Rejected |

The offline scenarios did not execute SQL.

No additional permanent Python test files were added.

The checker remains a conservative pattern-based
deployment guard rather than a comprehensive SQL parser.

The CI validation checks the latest migration pair,
not every pending production migration.

## 21. Known Limitations and Deferred Verification

- A pre-existing CS8601 warning in FarmingService
  remains outside the STEP 08 implementation scope.

- Complete production commit-time authorization
  middleware verification was not independently
  established by the WF08 critical tests.

- Populated historical summary compatibility was not
  separately verified.

- Linux Release CI execution remains pending.

- The new YAML step has been source-reviewed locally,
  but actual GitHub Actions execution is still required.

- Offline negative deployment guard scenarios are not
  persisted as additional permanent CI tests.

- Local verification does not establish compatibility
  with every possible shared production schema state.

- Shared Supabase migration deployment has not been
  performed or authorized.

## 22. Production Deployment Restrictions

The existing deployment workflow may run automatically
after a successful main-branch CI execution.

The production deployment process includes a database
backup and EF migration bundle execution.

Consequently, merging this feature branch into main
may initiate production schema changes.

Feature branch publication and pull request verification
must remain separate from production deployment approval.

Do not merge or manually deploy until the responsible
project owner has authorized production migration
execution and reviewed the target database state.

Existing deployment safety gates must not be bypassed.

## 23. STEP 09 Handoff

STEP 09 must implement the subsequent stocking summary
submission and manager review workflow.

Reuse the existing:

- Canonical stocking summary entity.
- Stocking summary service.
- Registration source resolver.
- Snapshot and fingerprint contracts.
- Summary validity validator.
- Submission readiness validation.
- Authorization and assignment scope.
- Optimistic concurrency mechanisms.
- Existing audit infrastructure.
- Reconciled PostgreSQL schema.

STEP 09 must not introduce a second canonical summary
calculation or parallel summary table.

Submission must validate the current canonical source
and working summary within the appropriate transaction
boundary.

Business decisions for submission, rejection,
resubmission, manager approval, revision lifecycle,
and completion must be confirmed before implementation.

The existing separation between stocking completion
and crab lot closure must be preserved.

## 24. Final Local Verification Summary

| Verification                              | Result        |
| ----------------------------------------- | ------------- |
| Core implementation                       | Complete      |
| Solution build                            | PASS          |
| Standard regression                       | 1341 passed   |
| Critical PostgreSQL tests                 | 5/5 PASS      |
| Python guard regression                   | 10/10 PASS    |
| Offline guard verification                | 9/9 PASS      |
| Isolated database scenarios               | 4/4 PASS      |
| EF migration inventory                    | 125/125       |
| Pending EF model changes                  | 0             |
| Compatible object identities preserved    | 13/13         |
| Negative rollback catalog records matched | 3528/3528     |
| Permanent WF08 tests                      | 5             |
| Implementation files before documentation | 38            |
| Shared database deployment                | Not performed |
| Remote CI execution                       | Pending       |
| Feature commit and publication            | Pending       |

## CI Compatibility Hotfix - PostgreSQL Constraint Catalog

### Background

The initial STEP 08 implementation passed local PostgreSQL 17.10 migration verification.

The pull request database job subsequently failed during the clean migration scenario with:

    P0001: WF08: Unexpected stocking summary constraint inventory.

PostgreSQL 18 represents table-level NOT NULL constraints in pg_constraint, unlike PostgreSQL 17.

This catalog difference is the leading explanation for the observed CI failure. The actual CI server version remains subject to confirmation.

### Migration Correction

Migration identity:

    20261204073604_ReconcileCrabLotStockingSummarySchema

The final constraint inventory query now excludes NOT NULL catalog records:

    SELECT count(*)
    FROM pg_constraint c
    WHERE c.conrelid = summary_table
    AND c.contype <> 'n'

The expected non-NOT-NULL constraint count remains 15.

The migration continues to validate:

- One canonical primary key.
- Seven canonical foreign keys.
- Seven canonical check constraints.
- Eight canonical indexes.
- Exact column types and nullability.
- Expected index definitions.
- Transactional reconciliation integrity.

Column nullability remains independently validated through pg_attribute.attnotnull.

No business rules, entity definitions, API contracts, EF model snapshot, or migration designer changes were required.

The existing migration identity is preserved.

This correction assumes that the migration has not been deployed to a shared or production database.

### Reviewed Deployment Fingerprint

The corrected generated SQL was compared against the previously reviewed deployment SQL.

Only five added lines were permitted:

- Three explanatory comment lines.
- One blank line.
- One constraint type filtering predicate.

All remaining SQL body content and the surrounding migration wrapper were verified as identical.

Previous normalized SQL body SHA-256:

    d3f54d762dbf9ba86af07d65e932444fb3cd4a149b6311ea27ae4e821cb53711

Corrected normalized SQL body SHA-256:

    e5a808db7f5cde2d207dee7a900befc9c211eb181fd4816b2e44d4ac2dffdd12

Corrected deployment SQL artifact SHA-256:

    8DC69BF60956216814F21BE16281849CC200593A27DB96E939C85F3357C0F6E9

The deployment guard accepts only the corrected reviewed fingerprint for this migration identity.

The previous fingerprint is no longer accepted.

All existing guard logic and migration-specific exceptions were preserved.

### Deployment Guard Verification

| Verification | Result |
| --- | --- |
| Existing Python regression | 10/10 PASS |
| Focused offline scenarios | 6/6 PASS |
| Corrected reviewed SQL | Accepted |
| Corrected SQL with CRLF | Accepted |
| Previous migration SQL | Rejected |
| Modified compatibility predicate | Rejected |
| Additional destructive SQL | Rejected |
| Incorrect migration identity | Rejected |

Negative SQL scenarios were evaluated as strings by the deployment checker and were not executed against a database.

### Isolated PostgreSQL Verification

Dedicated database: crabsense_wf08_ci_fix.

Environment:

- PostgreSQL server: 17.10.
- Host: 127.0.0.1.
- Port: 55432.
- User: crabsense_test.
- Isolated cluster: CrabSense-WF06-PG.

The database was created from template0 and migrated to the 124-migration baseline before applying the corrected WF08 migration.

The previously verified fresh database was used as the canonical schema reference.

| Verification | Result |
| --- | --- |
| Release build | PASS |
| Baseline migration identities | 124/124 MATCH |
| Final migration identities | 125/125 MATCH |
| Corrected WF08 migration | PASS |
| Canonical summary columns | 24/24 |
| Primary keys | 1/1 |
| Foreign keys | 7/7 |
| Check constraints | 7/7 |
| Non-NOT-NULL constraints | 15/15 |
| Indexes | 8/8 |
| Canonical schema definitions | 47/47 MATCH |
| Registration provenance definitions | 6/6 MATCH |
| Temporary reference object residue | 0 |
| Existing database inventory | Preserved |
| Reference migration history | Preserved |
| Reference schema definitions | Preserved |

The dedicated hotfix database is retained as verification evidence.

No shared Supabase migration was executed.

### CI Diagnostics

The existing PostgreSQL migration test runner now reports:

- POSTGRESQL_SERVER_VERSION.
- POSTGRESQL_SERVER_VERSION_NUM.
- POSTGRESQL_BIN_DIRECTORY.

These diagnostics identify the actual PostgreSQL server selected by the CI environment.

No mandatory CI verification was removed or bypassed.

### Verification Limits

The corrected migration passed targeted execution on PostgreSQL 17.10.

PostgreSQL 18 execution remains unverified until the corresponding remote CI job or an isolated PostgreSQL 18 environment successfully executes the migration.

The local schema comparison covers the canonical stocking summary table and six registration provenance columns rather than the complete database catalog.

Existing database inventory and reference schema protection do not constitute full historical business data comparison.

The five existing WF08 critical PostgreSQL integration tests were not reexecuted locally for this catalog-only hotfix. Their execution remains mandatory in the CI runner.

No new permanent tests were introduced.

Previously recorded STEP 08 business rules, security boundaries, migration restrictions, and implementation limitations remain applicable.

Remote CI success and production deployment authorization must be confirmed before merging into main.
