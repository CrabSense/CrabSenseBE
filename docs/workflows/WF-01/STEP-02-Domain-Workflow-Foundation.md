# WF-01 — STEP 02: Domain Rules, Status Transitions & Workflow Foundation

## 1. Overview

- Workflow: WF-01 — Crab Lot Stocking Workflow
- Step: STEP 02
- Implementation status: Completed
- Regression status: Passed with deferred PostgreSQL integration tests
- Production deployment status: Not ready
- Branch: feat/domain-workflow-foundation
- Baseline commit: 9e7a3e1
- Verification date: 2026-12-01

STEP 02 establishes the domain and application foundations
required for the controlled Crab Lot inbound and stocking
workflow.

The implementation separates persisted workflow status,
stocking start time, and farming lifecycle closure.

STEP 02 does not implement the complete inspection,
stocking authorization, registration approval, or stocking
summary workflow.

## 2. Objectives

- Centralize Crab Lot workflow statuses.
- Define permitted workflow state transitions.
- Prevent direct workflow status mutation through generic CRUD.
- Prevent premature assignment of StockedAt.
- Remove quantity-based automatic workflow completion.
- Preserve independence between Completed and ClosedAt.
- Protect registration against restricted workflow states.
- Maintain existing ownership and area authorization.
- Minimize schema changes and regression testing overhead.

## 3. Confirmed Business Rules

### BR-01 — Farm Manager Ownership

A Farm Manager belongs to exactly one Farm Administrator.

A Farm Manager may manage multiple authorized Farming Areas
under the applicable ownership restrictions.

### BR-02 — Crab Lot Area Scope

A Crab Lot may belong to multiple Farming Areas.

Full management operations require authorization over
the entire applicable Crab Lot area scope.

Partial reads must preserve existing data redaction rules.

### BR-03 — Staff Reassignment

Staff reassignment is permitted.

Operational task reassignment and task lifecycle handling
are separate business processes.

Existing authorization revocation protections remain
applicable.

### BR-04 — StockedAt

StockedAt represents the time when authorized Farm Staff
actually starts stocking.

StockedAt must not be automatically derived from ImportDate.

New Crab Lots are created with StockedAt set to null.

Generic CRUD requests cannot change StockedAt.

The dedicated Start Stocking operation is deferred to
a later WF-01 implementation step.

### BR-05 — Completed and ClosedAt Independence

Completed represents successful completion of the inbound
and stocking workflow.

ClosedAt represents closure of the farming lifecycle.

These are independent business concepts.

Closing a Crab Lot must not automatically change its
workflow status to Completed.

## 4. Domain Workflow Statuses

The following canonical persisted statuses are supported:

| Status          | Description                             |
| --------------- | --------------------------------------- |
| Pending         | Awaiting inspection and approval        |
| Allocating      | Accepted for stocking operations        |
| PendingApproval | Stocking summary awaiting approval      |
| Completed       | Stocking workflow successfully approved |
| Cancelled       | Inbound workflow cancelled              |

Closed is not a persisted WF-01 workflow status.

Closed remains available as an API lifecycle display value
when ClosedAt has been recorded.

The existing string-based persistence representation
has been retained.

## 5. State Transition Matrix

| Current State   | Next State      | Business Trigger                  |
| --------------- | --------------- | --------------------------------- |
| Pending         | Allocating      | Accepted Good inspection          |
| Pending         | Cancelled       | Accepted Bad inspection           |
| Allocating      | PendingApproval | Valid stocking summary submission |
| PendingApproval | Allocating      | Manager requests corrections      |
| PendingApproval | Completed       | Manager approves stocking summary |

All other transitions are rejected by the domain
transition rules.

Completed and Cancelled are terminal workflow states.

Closed lots cannot perform further workflow transitions
through the entity-based transition validation rule.

The transition matrix defines structural state eligibility.

Actual actor authorization, accepted report validation,
assignment validation, registration completion checks,
and transactional persistence must be implemented by
the dedicated application operations.

## 6. Domain Implementation

### 6.1. CrabLotStatuses

File:

src/CrabSenseBE.Domain/Enums/CrabLotStatuses.cs

Responsibilities:

- Define canonical workflow status constants.
- Recognize supported legacy status aliases.
- Normalize known status values.
- Reject unknown values without defaulting to Pending.
- Identify terminal workflow states.

Normalization does not automatically modify historical
database records.

### 6.2. CrabLotWorkflowRules

File:

src/CrabSenseBE.Domain/Rules/CrabLotWorkflowRules.cs

Responsibilities:

- Validate permitted workflow transitions.
- Protect closed lots from workflow transitions.
- Determine domain-level stocking start eligibility.
- Determine domain-level registration eligibility.
- Identify successful workflow completion.

Domain eligibility is not a substitute for authorization,
capacity validation, inspection approval, or stocking
assignment validation.

### 6.3. CrabLot Entity

File:

src/CrabSenseBE.Domain/Entities/FarmEntities.cs

Changes:

- Use CrabLotStatuses.Pending as the default status.
- Clarify StockedAt semantics.
- Clarify ClosedAt semantics.
- Preserve existing entity property types.
- Preserve existing navigation properties.
- Preserve ConcurrencyVersion.

Public setters remain available for compatibility with
existing persistence and application code.

Workflow mutation protection is therefore enforced by
application services rather than universally enforced
by entity encapsulation.

## 7. Application Integration

### 7.1. Crab Lot Creation

New Crab Lots are initialized with:

- Status = Pending
- StockedAt = null
- ClosedAt = null

ImportDate remains independent of StockedAt.

Client-supplied StockedAt values are rejected.

The existing declared quantity, DOA, weight, cost,
image, audit, and area association behavior is retained.

### 7.2. Generic Update Protection

Generic Crab Lot updates cannot directly change:

- Workflow status.
- Stocking start timestamp.

Supported unchanged values may be accepted for request
compatibility.

Invalid workflow status values are rejected.

Valid but unauthorized workflow field changes are rejected
before ordinary entity mutation.

Dedicated workflow operations must perform future
status transitions and stocking start updates.

### 7.3. Workflow Status Resolution

Persisted workflow status is no longer inferred from
the number of registered crabs.

Registering the declared quantity does not automatically
complete the stocking workflow.

Unknown stored status values are not silently converted
to Pending.

### 7.4. Farming Lifecycle Closure

Existing Close Lot behavior is retained, including:

- Full area authorization.
- Closed lot protection.
- Cancelled lot protection.
- Stocking timestamp validation.
- Harvest reservation protection.
- Closure snapshot calculation.
- Optimistic concurrency handling.

Closing a lot preserves its existing persisted
workflow status.

### 7.5. Registration Protection

Registration is rejected for:

- Closed lots.
- Cancelled lots.
- Completed lots.
- PendingApproval lots.
- Lots with unsupported workflow statuses.

Existing capacity and area validation remain applicable.

Pending and Allocating lots remain temporarily eligible
for legacy registration.

This transitional compatibility is not the final
WF-01 authorization policy.

### 7.6. Automatic Registration Candidate Selection

A shared IsRegistrationCandidate predicate has been
introduced in CrabLotRegistrationGuard.

The predicate is used by:

- BoxDetailService mobile registration.
- SyncStubControllers automatic lot selection.

Completed, PendingApproval, Cancelled, closed, and
unsupported-status lots are excluded from automatic
registration selection.

Existing final registration guards remain in place.

IsOpen retains its farming lifecycle meaning.

Existing missing-crab recovery operations may continue
to use IsOpen because they do not register a new crab.

## 8. API Compatibility

CrabLotDto now includes an optional WorkflowStatus field.

The existing Status field retains Closed as the
lifecycle display value for closed lots.

For non-closed, fully scoped lots, Status reflects
the persisted workflow status.

Partial-scope responses retain existing scoped display
behavior and do not expose the full WorkflowStatus.

Existing API routes and request DTO fields are retained.

StockedAt and Status remain present in request DTOs
for structural compatibility, but unauthorized changes
are rejected by the application service.

Frontend behavior compatibility has not been fully
verified.

Legacy clients that submit StockedAt during creation
or submit a derived status during updates may require
changes.

## 9. Registration Caller Review

The following registration paths were reviewed:

- FarmingService single registration.
- FarmingService bulk registration.
- BoxDetailService mobile registration.
- SyncStubControllers offline registration.

Single and bulk registration contain references to
EnsureLotCapacityAsync, which delegates to
CrabLotRegistrationGuard.EnsureCanRegisterAsync.

Mobile and offline registration retain final
registration validation.

Automatic selection uses the shared candidate predicate.

This source review is not an exhaustive transactional
or concurrency verification of all registration paths.

Full registration authorization and atomic workflow
integration remain deferred.

## 10. Database and Migration Verification

No persisted property types, relationships, or
Infrastructure mappings were intentionally changed.

EF Model verification result:

No changes have been made to the model since the
last migration.

Exit code: 0

Migration inventory verification passed.

Latest migration:

20261130171925_AddEmployeeFarmAdministratorOwnership

No new migration was created.

No existing migration was removed or regenerated.

No database update was performed as part of STEP 02.

Migration inventory was inspected without connecting
to the database.

The live database migration history was not independently
verified by this STEP 02 check.

## 11. Authorization and Security Preservation

STEP 01 ownership and area authorization foundations
remain unchanged by the STEP 02 implementation.

No intentional changes were made to:

- FarmOwnershipGuard.
- FarmAreaScope.
- AuthorizationCoordinationMiddleware.
- AuthorizationTransactionInterceptor.
- UnitOfWork transaction architecture.
- AppDbContext mappings.
- Existing authorization migrations.

Completed lots remain subject to applicable active-lot
management protection until lifecycle closure.

This preservation assessment is based on source scope
and regression results, not a new PostgreSQL security
integration execution.

## 12. Testing Strategy

STEP 02 follows Fast Implementation Mode and
Risk-Based Testing.

Only four new test cases were introduced.

Existing tests were enhanced where practical.

New tests:

1. ValidWorkflowTransitions_AreAllowed
2. InvalidTransitionsAndLifecycleStates_AreProtected
3. UpdateLot_WorkflowFieldsCannotBeChangedDirectly
4. CreateCrab_ProtectedWorkflowStates_AreRejectedWithoutMutation

Additional existing test coverage includes:

- New lots do not receive StockedAt.
- Client-supplied creation timestamps are rejected.
- Registration count does not imply workflow completion.
- ClosedAt does not automatically complete the workflow.
- Closed lot protections remain applicable.
- Area authorization remains applicable.

## 13. Regression Corrections

### 13.1. Test Namespace Collision

The new workflow test namespace initially conflicted
with existing relative Domain.Enums references.

The namespace was changed to:

CrabSenseBE.UnitTests.Workflow

No production code change was required.

### 13.2. Legacy Permission Test Fixture

CrabLotPermissionTests previously assumed that a newly
created lot automatically received StockedAt.

The fixture was updated to:

- Verify that newly created lots have null StockedAt.
- Verify that closure before stocking starts is rejected.
- Arrange an already-started stocking state in memory.
- Preserve existing closure and authorization assertions.

The fixture directly prepares the test entity state
because the dedicated Start Stocking operation has not
yet been implemented.

This is not a production workflow bypass.

### 13.3. Automatic Lot Selection Compatibility

Mobile and offline registration candidate filtering
was aligned with the transitional registration policy.

This prevents restricted lots from being incorrectly
included in automatic selection.

No additional test cases were introduced for this
correction.

Dedicated end-to-end candidate selection coverage
has not been independently confirmed.

## 14. Final Verification Results

### 14.1. Build and Targeted Tests

Release Build: Passed

Initial targeted regression:

- Total: 59
- Passed: 58
- Failed: 1

The failed permission test fixture was corrected.

Focused retest: Passed

### 14.2. Final Full Regression

| Metric               |     Result |
| -------------------- | ---------: |
| Total tests          |       1191 |
| Executed tests       |       1186 |
| Passed               |       1186 |
| Failed               |          0 |
| Skipped              |          5 |
| New test cases       |          4 |
| Duration             | 12 seconds |
| Regression exit code |          0 |

Result: PASSED WITH DEFERRED INTEGRATION VERIFICATION

All executed tests passed.

### 14.3. Deferred PostgreSQL Integration Tests

The following tests were skipped during STEP 02:

1. ScopedSensorHistoryPostgresTests.
   AuthenticatedIngestAndScopedHistoryUseMigratedPostgres

2. DatabaseBackupRecoveryPostgresTests.
   RealBackupRestorePreservesMigratedDataAndRejectsTruncatedArchive

3. Wf01StaffReassignmentPostgresTests.
   StaffReassignment_PersistenceFailure_RollsBackAllChanges

4. Wf01StaffReassignmentPostgresTests.
   StaffReassignment_ValidRequest_PersistsAtomically

5. Wf01StaffReassignmentPostgresTests.
   CoordinationLockLoss_RevokedStaffMustNotCommitStaleMutation

The first two tests were already deferred in STEP 01E.

The three Staff Reassignment PostgreSQL tests passed
during STEP 01E but were skipped in the STEP 02 run.

The specific skip reasons were not recorded in the
STEP 02 verification report.

These tests must not be reported as newly passed
in STEP 02.

Dedicated integration verification is deferred to
an appropriate later checkpoint.

## 15. Changed Files

### Production Files

- src/CrabSenseBE.Domain/Enums/CrabLotStatuses.cs
- src/CrabSenseBE.Domain/Rules/CrabLotWorkflowRules.cs
- src/CrabSenseBE.Domain/Entities/FarmEntities.cs
- src/CrabSenseBE.Application/DTOs/Farm/FarmExtraDtos.cs
- src/CrabSenseBE.Application/Services/FarmLotService.cs
- src/CrabSenseBE.Application/Services/CrabLotRegistrationGuard.cs
- src/CrabSenseBE.Application/Services/BoxDetailService.cs
- src/CrabSenseBE.Api/Controllers/SyncStubControllers.cs

### Test Files

- tests/CrabSenseBE.UnitTests/Domain/CrabLotWorkflowRulesTests.cs
- tests/CrabSenseBE.UnitTests/Application/FarmLotServiceTests.cs
- tests/CrabSenseBE.UnitTests/Application/ClosedCrabLotRegistrationTests.cs
- tests/CrabSenseBE.UnitTests/Application/CrabLotCloseSnapshotTests.cs
- tests/CrabSenseBE.UnitTests/Api/CrabLotPermissionTests.cs

### Documentation

- docs/workflows/WF-01/STEP-02-Domain-Workflow-Foundation.md

Total expected files: 14

- Modified existing files: 10
- New files: 4

## 16. Known Limitations and Deferred Work

The following work remains outstanding:

- Dedicated Inspection Assignment operations.
- Farm Staff Inspection Report operations.
- Farm Manager Inspection Review operations.
- Dedicated workflow transition persistence.
- Stocking Assignment and Start Stocking authorization.
- Full registration eligibility enforcement.
- Accepted inspection quantity and DOA integration.
- Stocking progress and completion validation.
- Stocking Summary generation and approval.
- Legacy Crab Lot status and timestamp reconciliation.
- Frontend behavior compatibility verification.
- Deferred PostgreSQL integration verification.

Legacy registration remains temporarily available for
Pending and Allocating lots without full inspection
and stocking prerequisites.

New lots cannot be closed until a valid StockedAt
timestamp has been established.

Historical persisted statuses may differ from the
previous quantity-derived API display values.

STEP 02 is not a production-ready standalone release
of WF-01.

Do not automatically backfill historical timestamps,
rewrite migration history, or restore quantity-based
automatic completion to address transitional gaps.

## 17. Acceptance Status

| Acceptance Criterion          | Result                                    |
| ----------------------------- | ----------------------------------------- |
| Domain workflow foundation    | Completed                                 |
| Status transition matrix      | Completed                                 |
| Generic update protection     | Completed                                 |
| StockedAt creation protection | Completed                                 |
| Independent lifecycle closure | Completed                                 |
| Registration state protection | Completed with transitional compatibility |
| Automatic candidate filtering | Completed                                 |
| EF Model consistency          | Passed                                    |
| Migration inventory           | Passed                                    |
| Full regression               | Passed                                    |
| PostgreSQL integration rerun  | Deferred                                  |
| Production readiness          | Not ready                                 |

## 18. Next Step

STEP 03 — Create Crab Lot & Validation

STEP 03 must build upon the domain and application
foundation established in STEP 02.

The next implementation step should focus on controlled
Crab Lot creation, input validation, ownership,
multi-area scope, initial workflow state, and protection
against premature stocking.

Existing implementation must be reviewed before adding
new services or duplicating validation.

Fast Implementation Mode and Risk-Based Testing remain
the preferred implementation strategy.
