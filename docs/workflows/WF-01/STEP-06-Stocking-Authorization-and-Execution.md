# WF-01 STEP 06 — Stocking Authorization and Execution

## 1. Implementation Overview

- Workflow: WF-01 — Inbound Crab Lot Lifecycle
- Step: 06 — Stocking Authorization and Execution
- Branch: `feat/stocking-authorization-workflow-v1`
- Baseline commit: `76a5442f93b31cfa102235717c4bc1c3d7b31bd2`
- Verification date: December 3, 2026
- Implementation status: Completed
- Local runtime verification: Passed
- CI/CD runtime acceptance: Conditional
- Shared database deployment: Not authorized

STEP 06 establishes independent stocking authorization following the successful completion of canonical crab lot inspection.

The implementation supports stocking assignment, pre-start reassignment, execution authorization, physical capacity validation, and scoped stocking reads.

Individual crab registration, QR generation, physical box allocation, and stocking summary submission remain outside this implementation scope.

## 2. Prerequisites

STEP 06 builds on the following completed workflow foundations:

- Farm ownership and area authorization.
- Staff assignment and reassignment.
- Canonical crab lot lifecycle transitions.
- Inbound crab lot validation.
- Direct Manager inspection.
- Delegated Staff inspection and Manager review.
- Transaction and optimistic concurrency protection.

Stocking operations must not bypass these existing foundations.

## 3. Approved Business Rules

| ID       | Business rule                                                                                           |
| -------- | ------------------------------------------------------------------------------------------------------- |
| BR-06-01 | Stocking requires a canonical completed inspection with an accepted Good report.                        |
| BR-06-02 | Stocking authorization is independent from inspection assignment.                                       |
| BR-06-03 | The responsible stocking Manager must be the responsible inspection Manager.                            |
| BR-06-04 | Each crab lot has at most one stocking assignment and one stocking execution area.                      |
| BR-06-05 | Stocking target quantity is derived from the accepted report's actual live quantity.                    |
| BR-06-06 | Physical capacity is validated without reserving boxes.                                                 |
| BR-06-07 | Only the currently assigned and authorized Staff member may start stocking.                             |
| BR-06-08 | Stocking reassignment is permitted only before execution starts.                                        |
| BR-06-09 | Effective stocking mutations require transaction safety, concurrency protection, and audit persistence. |
| BR-06-10 | Existing compatible database schema must be reused through forward reconciliation.                      |

## 4. Canonical Inspection Resolution

The accepted inspection resolver validates:

- Exactly one canonical completed inspection assignment.
- Valid inspection mode and participant identities.
- Valid inspection area linkage for delegated inspection.
- Sequential report revision history.
- Historical revisions in ChangesRequested status.
- Latest report in Accepted status.
- Good inspection result.
- Responsible Manager review metadata.
- Immutable declared quantity consistency.
- Valid actual inspection quantities.
- Positive actual live quantity.
- Valid UTC lifecycle timestamps.

Historical inspector employment and current area membership are not required to validate an already accepted inspection.

Current operational authorization is evaluated independently.

The stocking target is calculated as:

`TargetQuantity = ActualQuantity - ActualDeadOnArrival`

Declared inbound quantities must not replace accepted actual inspection quantities.

## 5. Stocking Assignment Domain

The canonical stocking assignment entity is `CrabLotStockingAssignment`.

Supported lifecycle statuses:

| Status           | Description                                                            |
| ---------------- | ---------------------------------------------------------------------- |
| Assigned         | Stocking authorization has been granted but execution has not started. |
| InProgress       | The currently assigned Staff member has started stocking.              |
| SummarySubmitted | Reserved for the subsequent stocking summary workflow.                 |
| Completed        | Reserved for subsequent workflow completion.                           |

STEP 06 implements assignment creation, reassignment, and the Assigned-to-InProgress transition.

The remaining lifecycle transitions are not implemented in this step.

Assignment identity, accepted inspection report linkage, responsible Manager identity, and target quantity remain immutable during reassignment and execution.

## 6. Authorization Boundaries

### 6.1. Manager authorization

The responsible Manager must:

- Have an active account.
- Belong to the correct Farm Administrator.
- Retain authorization over the complete declared lot area scope.
- Match the responsible Manager of the accepted inspection.

A different Manager cannot take over stocking authorization merely because that Manager has overlapping area access.

### 6.2. Staff authorization

The selected Staff member must:

- Have an active account.
- Belong to the correct Farm Administrator.
- Have one valid current operational area membership.
- Belong to the responsible Manager.
- Match the selected stocking execution area.

The execution area must belong to the crab lot.

### 6.3. Reassignment

Reassignment is permitted only before stocking starts.

An effective reassignment advances the applicable concurrency versions and revokes the previous Staff member's task-specific access.

An identical reassignment request is treated as a no-op after successful validation.

Reassignment does not transfer the responsible Manager or modify historical inspection records.

## 7. Physical Capacity Validation

Physical stocking capacity is evaluated within the selected execution area.

Capacity validation considers operational farming areas, rows, boxes, occupancy, existing open allocations, and relevant live crab records.

The entire target quantity must fit within the selected execution area.

Capacity is revalidated during:

- Initial stocking assignment.
- Stocking reassignment.
- Start stocking.

Capacity validation does not create reservations, physical allocations, or crab records.

Available capacity is a point-in-time observation and is not guaranteed to remain available for subsequent operations.

## 8. Stocking Execution

Only the currently assigned and authorized Staff member may start stocking.

A successful StartStocking operation:

1. Revalidates canonical inspection eligibility.
2. Revalidates current Staff and Manager authorization.
3. Validates expected lot and assignment concurrency versions.
4. Revalidates available physical capacity.
5. Transitions the assignment to InProgress.
6. Sets the assignment StartedAt timestamp.
7. Sets the lot StockedAt timestamp.
8. Advances the lot and assignment concurrency versions.
9. Persists the operation audit record atomically.

The crab lot remains in Allocating status.

The operation does not set ClosedAt, register crabs, reserve boxes, or create physical allocations.

## 9. Transaction and Concurrency Protection

Stocking mutations execute through the existing serializable UnitOfWork transaction boundary.

The implementation preserves:

- Optimistic concurrency validation.
- Explicit expected concurrency versions.
- Unique stocking assignment enforcement.
- Atomic audit persistence.
- Rollback on persistence failure.
- Existing authorization coordination.
- Existing authorization commit protection.

Effective mutations advance the applicable concurrency versions.

Duplicate assignment and concurrent modification conflicts are rejected.

No-op reassignment does not create audit records or advance versions.

## 10. Timestamp Integrity

A successful StartStocking operation uses one canonical UTC business timestamp for:

- CrabLot.StockedAt.
- CrabLot.UpdatedAt.
- CrabLotStockingAssignment.StartedAt.
- CrabLotStockingAssignment.UpdatedAt.

AppDbContext preserves valid explicitly changed modification timestamps for canonical workflow entities.

Ordinary updates and unrelated entities retain existing automatic UpdatedAt behavior.

For historical delegated Staff inspections, Report.ReviewedAt remains the authoritative acceptance timestamp.

Assignment.UpdatedAt may equal or follow Report.ReviewedAt because previous persistence behavior could replace the explicitly assigned modification timestamp.

Missing timestamps, invalid UTC timestamps, and invalid chronological ordering remain rejected.

Domain-level inspection completion continues to require the same business timestamp as report acceptance.

## 11. API Contract

Base route: `/api/crab-lots`

| Method | Route                     | Authorized actor                                 |
| ------ | ------------------------- | ------------------------------------------------ |
| POST   | `/{id}/stocking/assign`   | Responsible Farm Manager                         |
| PATCH  | `/{id}/stocking/reassign` | Responsible Farm Manager                         |
| POST   | `/{id}/stocking/start`    | Currently assigned Farm Staff                    |
| GET    | `/{id}/stocking`          | Authorized responsible Manager or assigned Staff |
| GET    | `/stocking-tasks`         | Authorized Farm Manager or Farm Staff            |

Stocking assignment requests require the expected lot concurrency version.

Reassignment and start requests additionally require the expected stocking assignment concurrency version.

The existing endpoint `GET /api/crab-lots/{id}/inspections` exposes `CrabLotConcurrencyVersion` before a stocking assignment exists.

Clients must reload the authorized current workflow state following a concurrency conflict.

Stocking read operations do not modify persisted state.

Stocking task reads are scoped to current task authorization. The initial implementation is unpaginated and may perform per-task authorization queries.

## 12. Registration and Closure Boundaries

Legacy crab registration remains blocked for lots participating in the canonical inspection workflow.

STEP 06 does not enable individual crab registration through existing legacy registration APIs.

Canonical workflow lots cannot be closed while their stocking assignment remains unfinished.

Stocking completion and lot closure remain independent business operations.

ClosedAt is not set during stocking assignment, reassignment, or start.

Subsequent workflow steps must preserve these boundaries.

## 13. Database Schema Reconciliation

Migration:

`20261202103129_ReconcileCrabLotStockingAssignmentSchema`

Strategy: Schema Reuse and Forward Reconciliation.

The migration:

- Creates the canonical stocking assignment table if it is missing.
- Preserves an existing compatible table.
- Validates the canonical column inventory.
- Validates primary and foreign keys.
- Validates check constraints.
- Validates index definitions.
- Rejects unexpected user-defined triggers and unsupported inheritance.
- Executes inside the migration transaction.
- Uses transaction-scoped advisory locking.
- Uses a temporary reference table for check constraint comparison.
- Records migration history after successful reconciliation.

Canonical schema inventory:

| Component                      | Count |
| ------------------------------ | ----: |
| Columns                        |    14 |
| Primary key                    |     1 |
| Foreign keys                   |     5 |
| Check constraints              |     5 |
| Indexes, including primary key |     6 |

The unique index `UX_CrabLotStockingAssignments_CrabLotId` enforces one stocking assignment per lot.

Automatic downgrade is intentionally unsupported to avoid destructive reversal of reused schema and historical records.

No historical migration was removed, renamed, or rewritten.

## 14. PostgreSQL Verification

Verification was performed using isolated PostgreSQL 17.10 infrastructure.

| Scenario                                          | Result |
| ------------------------------------------------- | ------ |
| Missing stocking assignment table                 | Passed |
| Existing compatible stocking assignment table     | Passed |
| Incompatible schema rejection and rollback        | Passed |
| Complete EF migration chain                       | Passed |
| Canonical timestamp persistence                   | Passed |
| Concurrent assignment conflict                    | Passed |
| Persistence failure and atomic rollback           | Passed |
| Local execution profile after fixture enhancement | Passed |

The complete migration chain contains 123 migrations.

The latest migration is `20261202103129_ReconcileCrabLotStockingAssignmentSchema`.

The shared Supabase database was not updated during this implementation.

## 15. Critical Test Coverage

Five executable critical tests were added.

| ID    | Test coverage                                                                          | Result |
| ----- | -------------------------------------------------------------------------------------- | ------ |
| CT-01 | Canonical inspection eligibility and physical capacity                                 | Passed |
| CT-02 | Reassignment, no-op handling, and previous Staff access revocation                     | Passed |
| CT-03 | Real PostgreSQL StartStocking persistence, timestamp integrity, and closure protection | Passed |
| CT-04 | Scoped stocking reads and read-only integrity                                          | Passed |
| CT-05 | Real PostgreSQL concurrent assignment and atomic rollback                              | Passed |

Test files:

- `CrabLotStockingWorkflowTests.cs`
- `Wf01StockingPostgresTests.cs`

Existing closure-related test fixtures were updated to support the canonical stocking repository dependency.

No additional executable tests were introduced beyond the five-test implementation budget.

An initial CT-03 execution failed because its expected closure error message did not match the actual production message. The assertion was corrected without changing the production closure behavior or HTTP conflict requirement.

CT-03 subsequently passed.

## 16. Persisted Evidence Checkpoint

The isolated database was inspected after the focused PostgreSQL test executions.

| Evidence                        | Observed count |
| ------------------------------- | -------------: |
| Crab lots                       |              4 |
| Inspection assignments          |              4 |
| Accepted inspection reports     |              4 |
| Stocking assignments            |              4 |
| Assigned stocking assignments   |              2 |
| InProgress stocking assignments |              2 |
| Physical boxes                  |             56 |
| Stocking audit records          |              6 |
| Registered crabs                |              0 |
| Physical box allocations        |              0 |
| Occupied boxes                  |              0 |
| Integrity violations            |              0 |

All four stocking assignments used an accepted actual live quantity of six crabs.

Both InProgress assignments preserved exact equality across the four canonical stocking timestamps.

These counts represent the focused verification checkpoint before the final full regression. Subsequent test executions may add independent synthetic scenarios.

## 17. Final Regression

Final solution build: Passed.

| Metric                     | STEP 05 baseline | STEP 06 final |
| -------------------------- | ---------------: | ------------: |
| Total tests                |             1325 |          1330 |
| Passed                     |             1320 |          1325 |
| Failed                     |                0 |             0 |
| Skipped                    |                5 |             5 |
| WF06 critical tests passed |   Not applicable |             5 |
| EF migrations              |              122 |           123 |
| Pending EF model changes   |                0 |             0 |

All five WF06 critical tests executed and passed during the final full regression.

The five skipped tests belong to existing environment-dependent PostgreSQL integration suites covering Staff reassignment, scoped sensor history, and backup recovery.

One nullable reference assignment warning remains in `FarmingService.cs`, CS8601 at line 1036. It appeared during earlier STEP 06 builds and was not modified as part of this workflow.

Git diff verification passed.

## 18. CI/CD Integration

The existing PostgreSQL migration runner was extended to execute the two WF06 PostgreSQL critical tests.

The integration uses a dedicated disposable database and mandatory TRX verification.

The fixture supports explicitly validated Local and CI execution profiles.

Safety checks include:

- Fixed loopback host.
- Expected port, database, and username.
- Actual PostgreSQL server identity.
- Expected cluster directory.
- Complete applied migration history.
- Presence of the canonical stocking reconciliation migration.

Migration readiness is no longer dependent on a fixed historical migration count.

CI source review and PowerShell syntax validation passed.

The updated test fixture compiled successfully and the Local profile passed final regression.

Actual Linux CI execution remains pending.

## 19. Compatibility Risk Register

| Risk                                         | Assessment                                                                                |
| -------------------------------------------- | ----------------------------------------------------------------------------------------- |
| Forward-only migration and rollback strategy | Static compatibility passed.                                                              |
| Linux migration bundle execution             | Pending actual CI verification.                                                           |
| Production database role permissions         | Not verified.                                                                             |
| PostgreSQL version compatibility             | PostgreSQL 17.10 runtime verified; other versions require verification.                   |
| Mandatory CI stocking test execution         | Implemented; actual CI execution pending.                                                 |
| Feature branch deployment restrictions       | Source-level verification passed.                                                         |
| Historical delegated inspection timestamps   | Compatibility correction implemented; dedicated historical runtime scenario not executed. |
| Initial lot concurrency version              | Existing authorized inspection read contract verified.                                    |
| Deployment SQL guard                         | Static compatibility reviewed; actual Python execution not completed.                     |

The local PostgreSQL verification used a superuser account and does not establish production database permission readiness.

## 20. Deferred Scope

The following remain outside STEP 06:

- Individual crab registration.
- QR and individual crab identifier generation.
- Physical box allocation.
- Stocking summary submission and revision.
- Manager stocking summary approval.
- Final stocking completion.
- Post-start Staff reassignment or exceptional task recovery.
- Stocking task pagination and query optimization.
- Final reconciliation of legacy closure statistics with accepted inspection target quantities.

Subsequent steps must reuse canonical accepted inspection and stocking authorization rather than introduce competing workflow entities.

## 21. Deployment Decision

Local implementation acceptance: PASS.

Local build and regression acceptance: PASS.

Local PostgreSQL runtime acceptance: PASS.

EF model and migration acceptance: PASS.

CI/CD runtime acceptance: CONDITIONAL.

Shared database deployment: NO-GO.

Feature branch publication is permitted for review. Merging into the deployment branch and applying the migration to the shared database require separate deployment readiness confirmation.

## 22. Next Implementation Step

STEP 07 — Crab Registration and Box Allocation.

STEP 07 must use the active canonical stocking assignment as the authorization boundary for registration.

It must preserve accepted actual live quantity, current Staff authorization, execution area restrictions, physical box availability, transaction safety, concurrency protection, and audit integrity.

The remaining lifecycle details must be finalized through the STEP 07 business rule and source audit before implementation.
