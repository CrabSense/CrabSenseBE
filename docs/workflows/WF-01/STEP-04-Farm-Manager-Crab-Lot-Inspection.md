
# WF-01 — STEP 04: Farm Manager Crab Lot Inspection

## 1. Implementation Status

- Workflow: WF-01 — Crab Lot Inbound and Stocking Workflow
- Step: STEP 04
- Feature: Direct Farm Manager Crab Lot Inspection
- Branch: feat/crab-lot-manager-inspection
- Implementation status: Completed
- Local verification status: Passed
- Shared database deployment status: Deferred / Blocked
- Development environment: .NET 8, EF Core 8
- Database provider: PostgreSQL
- Database schema: be
- Isolated verification database version: PostgreSQL 17.10

STEP 04 implements direct inbound inspection performed by an
authorized Farm Manager.

The inspection is accepted immediately without requiring a
separate Staff assignment, report submission, or Manager
approval operation.

Staff inspection assignment and report review are reserved
for STEP 05.

---

## 2. Repository Baseline

### Previous workflow checkpoints

- STEP 00: Repository and workflow analysis.
- STEP 01: Employee ownership, area authorization,
  reassignment, transaction protection, and migration verification.
- STEP 02: Domain rules, status transitions,
  and workflow foundation.
- STEP 03: Crab lot creation and inbound data validation.

### Relevant commits

| Commit  | Description                                               |
| ------- | --------------------------------------------------------- |
| 5007162 | STEP 03 crab lot creation and validation                  |
| 8f382ce | Direct inspection implementation before reconciliation    |
| 73f7505 | Remote main integration checkpoint                        |
| 2492aeb | Merge latest main before inspection schema reconciliation |

The STEP 04 implementation preserves the existing workflow
foundation and integrates the latest remote main changes
available at the recorded integration checkpoint.

---

## 3. Confirmed Business Rules

### BR-04-01 — Authorized Actor

Only an authenticated and active Farm Manager may perform
a direct crab lot inspection.

The persisted account role is authoritative.

Farm Staff, Farm Administrators, System Administrators,
inactive users, and unauthenticated users must not perform
this operation.

### BR-04-02 — Whole-lot Area Authorization

A Farm Manager must be authorized to manage every farming
area associated with the crab lot.

Partial access to a multi-area crab lot does not authorize
a whole-lot inspection.

All applicable ownership boundaries must remain valid.

### BR-04-03 — Lot Eligibility

A crab lot is eligible for direct inspection only when:

- Its workflow status is Pending.
- ClosedAt is null.
- StockedAt is null.
- Its declared quantity data is valid.
- Its persisted area relationships are valid.
- No inspection assignment already exists.
- No conflicting legacy crab registration exists.

### BR-04-04 — Direct Manager Acceptance

A successful direct Manager inspection creates:

- One completed SelfInspection assignment.
- One accepted inspection report.
- One corresponding crab lot workflow transition.

No separate approval operation is required.

### BR-04-05 — Declared and Actual Data Separation

Declared inbound data must remain independent from actual
inspection data.

ActualQuantity may be greater than, equal to, or less than
the original declared Quantity.

ActualDeadOnArrival does not overwrite declared DeadOnArrival.

The original declared Condition is not overwritten by the
actual inspection result.

The report stores an immutable snapshot of the declared
quantity and declared dead-on-arrival quantity.

### BR-04-06 — Actual Quantity Validation

ActualQuantity must be greater than zero.

ActualDeadOnArrival must satisfy:

    0 <= ActualDeadOnArrival <= ActualQuantity

ActualLiveQuantity is derived as:

    ActualQuantity - ActualDeadOnArrival

ActualLiveQuantity is not persisted as a separate column.

### BR-04-07 — Inspection Result

The authorized Farm Manager determines the inspection result.

Supported results:

- Good
- Bad

A Good inspection must contain at least one live crab.

A Bad inspection may contain live crabs or no live crabs.

The result must not be inferred automatically from the
declared lot condition.

### BR-04-08 — Workflow Transitions

| Current Status | Accepted Result | Next Status |
| -------------- | --------------- | ----------- |
| Pending        | Good            | Allocating  |
| Pending        | Bad             | Cancelled   |

All transitions must comply with the centralized
CrabLotWorkflowRules implementation.

### BR-04-09 — Accepted Inspection Protection

A second direct inspection of the same crab lot is prohibited.

The accepted report is not editable or replaceable through
the STEP 04 API.

The inspection assignment uniqueness guard is evaluated
independently of the current lot status.

Protected declared inspection inputs and lot area relationships
must not be changed after an inspection assignment exists.

### BR-04-10 — Optional Inspection Evidence

Condition notes, rejection reasons, and image evidence
are optional.

A Good inspection must not contain a rejection reason.

Evidence URLs must reference authorized images already
registered for the inspected crab lot.

External resources are not fetched by the inspection service.

### BR-04-11 — Manager Responsibility

Any active Farm Manager with valid ownership and complete
lot area authorization may perform direct inspection.

The inspecting Manager becomes the responsible Manager
recorded in the inspection assignment.

### BR-04-12 — Server-generated Identity and Timestamps

The server determines:

- Inspector identity.
- Responsible Manager identity.
- Reviewer identity.
- Assignment timestamp.
- Inspection timestamp.
- Submission timestamp.
- Acceptance timestamp.

Direct inspection uses one UTC operation timestamp.

### BR-04-13 — Atomic Persistence

The assignment, report, lot status transition, and tracked
audit changes must participate in the same serializable
transaction.

The operation must not return success before the transaction
has completed successfully.

Persistence exceptions must not be swallowed.

Automatic transaction retries are not performed.

### BR-04-14 — Independent Lifecycle Operations

Direct inspection must not:

- Set StockedAt.
- Set ClosedAt.
- Register individual crabs.
- Allocate crabs to boxes.
- Create a Staff inspection assignment.
- Create a stocking assignment.
- Complete the stocking workflow.

These operations belong to subsequent workflow steps.

---

## 4. Domain and Persistence Implementation

### 4.1 Inspection Assignment

Entity:

    CrabLotInspectionAssignment

Responsibilities:

- Associate inspection responsibility with a crab lot.
- Record the responsible Manager.
- Record the inspector.
- Identify the inspection execution mode.
- Track assignment lifecycle status.
- Support application-managed concurrency protection.

A direct Manager inspection creates an assignment with:

    InspectionMode = SelfInspection
    Status = Completed
    FarmingAreaId = null
    AssignedByUserId = authenticated Manager
    InspectorUserId = authenticated Manager

A null FarmingAreaId represents a whole-lot self-inspection.

Area-specific Staff inspection is reserved for STEP 05.

### 4.2 Inspection Report

Entity:

    CrabLotInspectionReport

Responsibilities:

- Preserve declared inbound quantity snapshots.
- Record actual inspection quantities.
- Record the actual inspection result.
- Store optional notes and authorized evidence references.
- Record inspection and acceptance metadata.
- Support future report revision workflows.
- Support application-managed concurrency protection.

A direct Manager inspection creates a report with:

    RevisionNumber = 1
    Status = Accepted
    ReviewedByUserId = authenticated Manager
    ReviewedAt = inspection operation timestamp

### 4.3 Inspection Enums

Implemented enum types:

- CrabLotInspectionMode
- CrabLotInspectionAssignmentStatus
- CrabLotInspectionReportStatus
- CrabLotInspectionResult

Current supported values:

| Enum             | Values                                |
| ---------------- | ------------------------------------- |
| InspectionMode   | SelfInspection, StaffInspection       |
| AssignmentStatus | Assigned, Completed                   |
| ReportStatus     | Submitted, Accepted, ChangesRequested |
| InspectionResult | Good, Bad                             |

Additional Staff workflow behavior will be introduced
in STEP 05.

### 4.4 Repository Integration

IUnitOfWork exposes:

- CrabLotInspectionAssignments
- CrabLotInspectionReports

The infrastructure UnitOfWork implements both repositories
using the existing GenericRepository pattern.

### 4.5 EF Core Model

AppDbContext maps:

- be.CrabLotInspectionAssignments
- be.CrabLotInspectionReports

The model includes:

- Explicit table and column mappings.
- String-backed enum mappings.
- Foreign key relationships.
- Restrictive delete behavior.
- Check constraints.
- Assignment uniqueness.
- Report revision uniqueness.
- Filtered current-report uniqueness.
- Application-managed concurrency tokens.

---

## 5. Application Implementation

### 5.1 Application Service

Service:

    CrabLotInspectionService

Contract:

    ICrabLotInspectionService

Primary operation:

    CreateDirectInspectionAsync

The service performs the following operations:

1. Validate and normalize request data.
2. Begin a serializable transaction.
3. Resolve the authenticated persisted Manager.
4. Validate Manager ownership and complete lot area scope.
5. Validate lot workflow eligibility.
6. Reject existing inspection assignments.
7. Reject conflicting legacy registration activity.
8. Validate optional evidence ownership.
9. Generate one UTC operation timestamp.
10. Create the completed inspection assignment.
11. Create the accepted inspection report.
12. Apply the appropriate lot status transition.
13. Advance the lot concurrency version.
14. Record the acceptance audit entry.
15. Persist all tracked changes.
16. Complete the transaction.
17. Return the accepted inspection response.

### 5.2 Request Validation

Component:

    CrabLotInspectionRequestValidator

Validation includes:

- Required lot identifier.
- Required actual quantity.
- Actual quantity range.
- Actual dead-on-arrival range.
- Supported inspection result.
- Good inspection live-crab requirement.
- Optional text normalization.
- Notes and rejection reason length limits.
- Evidence count limit.
- Evidence URL length limit.
- Absolute HTTPS URL validation.
- Evidence URL deduplication.

Current evidence limits:

- Maximum evidence URLs: 10.
- Maximum URL length: 2048 characters.
- Maximum condition notes length: 2000 characters.
- Maximum rejection reason length: 2000 characters.

### 5.3 Authorization Guard

Component:

    CrabLotInspectionAuthorizationGuard

The guard reuses the existing FarmAreaScope and
Farm Administrator ownership infrastructure.

Unscoped execution is not permitted for direct inspection.

The guard resolves lot area relationships from persistence
rather than relying on client-supplied authorization data.

### 5.4 Inspection Audit

Audit action:

    AcceptDirectCrabLotInspection

The audit records:

- Responsible Manager.
- Crab lot identifier.
- Assignment identifier.
- Report identifier.
- Inspection result.
- Declared quantities.
- Actual quantities.
- Actual live quantity.
- Workflow transition.

---

## 6. API Contract

### 6.1 Direct Inspection Endpoint

HTTP method:

    POST

Route:

    /api/crab-lots/{id}/inspections/direct

Authorized role:

    FarmManager

Content type:

    application/json

### 6.2 Example Good Inspection Request

```json
{
  "actualQuantity": 110,
  "actualDeadOnArrival": 8,
  "result": "Good",
  "conditionNotes": "The inspected crabs are healthy.",
  "rejectionReason": null,
  "evidenceUrls": []
}
```

Expected result:

- Assignment status: Completed.
- Report status: Accepted.
- Inspection mode: SelfInspection.
- Crab lot status: Allocating.
- Actual live quantity: 102.

### 6.3 Example Bad Inspection Request

```json
{
  "actualQuantity": 80,
  "actualDeadOnArrival": 80,
  "result": "Bad",
  "conditionNotes": "No viable crabs were observed.",
  "rejectionReason": null,
  "evidenceUrls": []
}
```

Expected result:

- Assignment status: Completed.
- Report status: Accepted.
- Inspection mode: SelfInspection.
- Crab lot status: Cancelled.
- Actual live quantity: 0.

### 6.4 Response Contract

The endpoint returns:

    ApiResponse<CrabLotInspectionDto>

The response includes:

- Id
- CrabLotId
- InspectionAssignmentId
- InspectionMode
- AssignmentStatus
- ReportStatus
- InspectorUserId
- ResponsibleManagerId
- RevisionNumber
- DeclaredQuantity
- DeclaredDeadOnArrival
- ActualQuantity
- ActualDeadOnArrival
- ActualLiveQuantity
- Result
- ConditionNotes
- RejectionReason
- EvidenceUrls
- InspectedAt
- SubmittedAt
- ReviewedByUserId
- ReviewedAt
- CrabLotStatus

### 6.5 HTTP Status Codes

| Status | Description                                             |
| ------ | ------------------------------------------------------- |
| 200    | Inspection accepted successfully                        |
| 400    | Invalid request data                                    |
| 401    | Authentication or account validation failure            |
| 403    | Invalid role, ownership, area scope, or evidence access |
| 404    | Crab lot not found                                      |
| 409    | Workflow, duplicate, or concurrency conflict            |
| 415    | Unsupported content type                                |

Dedicated inspection retrieval and Staff inspection
endpoints are not included in STEP 04.

---

## 7. Existing Workflow Protection

### 7.1 Crab Lot Mutation Protection

FarmLotService prevents modification of protected inbound
data and area relationships after an inspection assignment
exists.

Deletion of a crab lot with an inspection assignment
is prohibited.

Non-protected metadata may remain editable according
to existing authorization and validation rules.

### 7.2 Legacy Registration Protection

CrabLotRegistrationGuard rejects legacy registration
operations when an inspection assignment exists.

This prevents registration from bypassing the future
stocking authorization workflow.

The existing registration paths remain available for
eligible legacy lots without inspection assignments.

Registration mutations advance the applicable crab lot
concurrency version.

### 7.3 Image Evidence Protection

The inspection service requires evidence URLs to match:

- A URL registered on the crab lot.
- A corresponding MediaAsset associated with the lot.
- The reserved crab-lot-image marker.
- A valid storage key.
- The canonical registered share link.

Protected crab lot images cannot be deleted, rebound,
or modified through the applicable generic media operations.

The protection also applies to reserved lot image registrations
before they are referenced by an accepted inspection report.

This is intentionally stricter than accepted-report-only
retention.

### 7.4 Image Upload Concurrency

FarmLotService advances the lot concurrency version
during image registration.

Optimistic concurrency conflicts are exposed as
controlled application conflicts.

External image storage compensation remains deferred.

### 7.5 Manager Authorization Coordination

Manager operational requests participate in commit-time
authorization protection.

Manager area assignment changes invalidate existing
access and refresh token generations.

Commit-time validation checks persisted account
authorization and Manager ownership dependencies.

### 7.6 Authentication Compatibility

Authenticated Logout and ChangePassword actions are
classified as narrowly scoped self-session revocation
operations.

These actions use exclusive authorization coordination
instead of operational commit validation against the
previous token generation.

All other applicable operational requests retain
commit-time authorization protection.

TokenVersion and RefreshTokenVersion remain configured
as optimistic concurrency tokens.

---

## 8. Database Migration Strategy

### 8.1 Historical Database Situation

The shared database contains historical workflow migration
records and inspection-related tables that are not fully
represented in the current source migration chain.

The historical tables include:

- CrabLotInspections
- CrabLotInspectionAssignments
- CrabLotInspectionReports
- CrabLotStockingAssignments
- CrabLotStockingSummaries

The read-only audit found zero rows in these five tables
at the recorded audit checkpoint.

Historical migration records must not be deleted or rewritten.

### 8.2 Canonical Inspection Persistence

STEP 04 adopts:

- CrabLotInspectionAssignments
- CrabLotInspectionReports

The legacy CrabLotInspections table is not adopted as the
canonical inspection persistence model.

It remains untouched.

### 8.3 Reconciliation Migration

Migration ID:

    20261201161718_ReconcileCrabLotInspectionSchema

The migration supports:

1. Clean database creation.
2. Reconciliation of compatible historical inspection tables.
3. Fail-closed rejection of partial or incompatible schemas.

The migration must not blindly recreate existing tables
or silently accept incompatible definitions.

### 8.4 Historical Schema Adjustments

The approved reconciliation changes are:

1. Make Assignment.FarmingAreaId nullable.
2. Add the assignment mode/area constraint.
3. Add the completed self-inspection status constraint.
4. Require positive actual report quantity.
5. Reconcile the optional Bad rejection reason constraint.

Existing compatible table identities, relationships,
indexes, and data are intended to remain preserved.

### 8.5 Migration Transaction

The reconciliation SQL executes inside a transaction.

The migration validates existing schema definitions,
applies approved structural changes, and validates the
resulting target schema.

The migration history record is inserted only after
successful reconciliation.

The migration is forward-only.

Down is intentionally unsupported because automatic
reversal cannot safely reconstruct every historical
database state.

### 8.6 Design-time Context

AppDbContextDesignTimeFactory provides an explicit
design-time configuration using a non-production
connection configuration.

EF tooling may still attempt application-host discovery.

Design-time commands must therefore be executed with
appropriate runtime configuration safeguards.

The factory must not be treated as proof that all API
host initialization paths are isolated.

---

## 9. Isolated PostgreSQL Verification

### 9.1 Verification Environment

- PostgreSQL version: 17.10.
- Host: 127.0.0.1.
- Port: 55433.
- Dedicated isolated PostgreSQL cluster.
- Baseline migrations: 114.
- Target migrations: 115.

No shared database update was performed during
isolated reconciliation verification.

### 9.2 PG-04A — Clean Database Path

Result: PASS

The original baseline database contained 114 migrations
and did not contain the canonical inspection tables.

The reconciliation migration successfully created both
inspection tables.

Final schema inventory:

| Object                        | Assignment | Report |
| ----------------------------- | ---------: | -----: |
| Columns                       |         12 |     21 |
| Primary keys                  |          1 |      1 |
| Foreign keys                  |          4 |      3 |
| Check constraints             |          3 |      8 |
| Indexes including primary key |          5 |      5 |

Additional results:

- Migration history count: 115.
- Reconciliation history count: 1.
- Invalid indexes: 0.
- Unvalidated constraints: 0.
- Assignment FarmingAreaId: nullable.
- Original baseline database preserved.

### 9.3 PG-04B — Historical Schema Path

Result: PASS

A compatible historical inspection schema was simulated
inside an isolated database.

Reconciliation completed successfully.

The original inspection table identities and simulated
incoming foreign key were preserved.

The fixture sentinel row was preserved.

The resulting inspection schema matched the verified
clean-path schema inventory and checked definitions.

Final results:

- Migration history count: 115.
- Reconciliation history count: 1.
- Invalid indexes: 0.
- Unvalidated constraints: 0.

The scenario used a simulated historical schema rather
than a complete copy of the shared database.

### 9.4 PG-04C — Fail-closed Rejection

Result: PASS

An intentionally partial inspection schema was prepared
with only the assignment table.

The reconciliation migration rejected the schema with:

    Partial inspection schema detected.
    Reconciliation aborted.

Expected PostgreSQL script exit code:

    3

Post-failure verification confirmed:

- Migration history count remained 114.
- Reconciliation history count remained 0.
- Original assignment table was preserved.
- No report table was created.
- Original table identity was preserved.
- Fixture sentinel data was preserved.

This scenario verifies rejection before reconciliation
DDL begins.

It does not independently verify injected failures
after reconciliation DDL has started.

### 9.5 Final Database Inventory

| Database                  | Migration Count | Result             |
| ------------------------- | --------------: | ------------------ |
| crabsense_wf04_baseline   |             114 | Preserved          |
| crabsense_wf04_clean      |             115 | PASS               |
| crabsense_wf04_historical |             115 | PASS               |
| crabsense_wf04_failure    |             114 | Expected rejection |

Overall PostgreSQL verification:

    3/3 scenarios passed.

---

## 10. EF Model Consistency

The final EF model verification reported:

    No changes have been made to the model
    since the last migration.

Results:

- Pending model changes: 0.
- EF model verification exit code: 0.
- Offline repository migration count: 115.
- Reconciliation migration count: 1.

Latest repository migration:

    20261201161718_ReconcileCrabLotInspectionSchema

No additional migration was required.

---

## 11. Critical Tests and Regression

### 11.1 New Critical Tests

Test class:

    CrabLotInspectionServiceTests

Exactly five new executable tests were introduced.

| ID       | Scenario                                     | Result |
| -------- | -------------------------------------------- | ------ |
| CT-04-01 | Good inspection accepted                     | PASS   |
| CT-04-02 | Bad inspection accepted                      | PASS   |
| CT-04-03 | Invalid quantities rejected                  | PASS   |
| CT-04-04 | Incomplete area scope rejected               | PASS   |
| CT-04-05 | Duplicate and simulated concurrency conflict | PASS   |

The tests verify service behavior, authorization,
domain state, and persistence interactions.

The transaction mock executes the operation callback
but does not reproduce PostgreSQL transaction isolation,
rollback, or real concurrent database execution.

### 11.2 Regression Compatibility

The initial full regression reported 25 failures.

All failures were concentrated in:

- BoxDetailServiceAddCrabTests
- ClosedCrabLotRegistrationTests

The failures originated from existing mocked repositories
that had not been configured for the new inspection
assignment dependency.

Existing test fixtures were updated to represent eligible
legacy lots without inspection assignments.

Production registration rules were not relaxed.

No existing tests were removed or disabled to resolve
these failures.

### 11.3 Final Regression Results

| Metric  | STEP 03 | STEP 04 Initial | STEP 04 Final |
| ------- | ------: | --------------: | ------------: |
| Total   |    1193 |            1207 |          1207 |
| Passed  |    1188 |            1177 |          1202 |
| Failed  |       0 |              25 |             0 |
| Skipped |       5 |               5 |             5 |

Final test duration:

    15.8 seconds

Final command duration:

    16.2 seconds

Regression exit code:

    0

Final build:

    SUCCESS

Final regression:

    PASS

All 1202 executed tests passed.

The five skipped tests remain recorded as skipped,
not as passed.

---

## 12. Shared Database Deployment Blockers

The shared database remains blocked for deployment.

The employee ownership migration has been verified
in isolated PostgreSQL but has not been applied
to the shared database.

### OWN-BLOCK-01 — Multiple Manager Owners

One active Manager has farming area relationships
associated with multiple Farm Administrator owners.

Ownership must be resolved through an approved
business decision.

### OWN-BLOCK-02 — Invalid Staff Manager Ownership

Two active Staff accounts have invalid or unresolved
responsible Manager ownership relationships.

Their ownership and assignment relationships require
approved remediation.

### OWN-BLOCK-03 — Manager Ownership Mapping

One active Manager has an identifiable candidate owner.

The candidate mapping requires explicit approval
before any ownership backfill.

### OWN-BLOCK-04 — Inactive Employee Ownership

One inactive Manager and one inactive Staff account
require ownership and assignment resolution before
future reactivation.

### Deployment Restrictions

Do not:

- Automatically infer or backfill employee ownership.
- Delete historical migration records.
- Reset the shared database.
- Drop existing historical workflow tables.
- Apply the ownership migration without readiness approval.
- Apply reconciliation to the shared database without
  an approved deployment plan.
- Start an automatically migrating API against the
  shared database before remediation is approved.

Local development:

    GO

Shared deployment:

    NO-GO

---

## 13. Known Limitations and Deferred Work

### LIM-04-01 — Real Concurrent Inspection Execution

Duplicate inspection behavior and concurrency exception
mapping have been verified with mocked service tests.

A dedicated concurrent PostgreSQL inspection execution
scenario has not been performed.

### LIM-04-02 — Authentication Integration Verification

Authentication compatibility fixes passed the executed
regression suite.

Dedicated real-PostgreSQL verification of self-session
revocation and coordination lock-loss behavior has
not been completed.

### LIM-04-03 — External Storage Compensation

A successful external image upload followed by a database
persistence failure may leave an unregistered storage object.

Safe external storage compensation remains deferred.

Provider aliases and external storage access paths have
not been exhaustively verified.

### LIM-04-04 — Historical Schema Simulation

Historical reconciliation was verified using an isolated
schema fixture.

It was not verified against a complete production data copy.

### LIM-04-05 — Mid-DDL Failure Injection

PG-04C verified fail-closed rejection of a partial schema
before reconciliation DDL execution.

Injected failure after successful reconciliation DDL
has not been independently tested.

### LIM-04-06 — Inspection Retrieval API

STEP 04 provides the direct inspection mutation endpoint.

Dedicated inspection retrieval endpoints are deferred.

Clients cannot yet rely on a dedicated inspection endpoint
to reload inspection details after a new session.

### LIM-04-07 — Migration Lock Timeout

The reconciliation advisory lock is acquired before
the migration sets its local lock timeout.

The acquisition is therefore not bounded by that
migration-local lock timeout.

Deployment lock behavior requires review before
shared database execution.

### LIM-04-08 — Operational Authorization Boundaries

Manager commit-time validation protects account and
ownership dependencies.

The protection relies on supported authorization
mutation paths, security-generation invalidation,
and application concurrency controls.

Arbitrary external SQL mutations are outside the
verified application authorization contract.

---

## 14. STEP 05 Handover

Next workflow step:

    STEP 05 — Staff Inspection Assignment,
    Report Submission and Manager Review

Proposed branch:

    feat/crab-lot-staff-inspection

STEP 05 must reuse the canonical inspection assignment
and report entities introduced by STEP 04.

Expected scope for further business-rule confirmation:

- Manager assigns inspection responsibility to eligible Staff.
- Staff assignment respects ownership and area relationships.
- Assigned Staff performs the inspection.
- Staff submits actual inspection data and evidence.
- Report enters the appropriate review state.
- Responsible Manager reviews the submitted report.
- Accepted Good report transitions the lot to Allocating.
- Accepted Bad report transitions the lot to Cancelled.
- Correction and revision behavior follows approved rules.
- Inspection evidence and report history remain protected.
- Unauthorized, duplicate, and stale mutations are rejected.

The following decisions require explicit confirmation
before STEP 05 implementation:

- Inspection responsibility for multi-area crab lots.
- Whether one Staff member can inspect the entire lot.
- Whether area-specific reports must be aggregated.
- Assignment uniqueness and reassignment behavior.
- Staff report revision and correction rules.
- Responsible Manager review authorization.
- Handling unfinished inspection tasks after Staff
  reassignment or account deactivation.
- Compatibility with direct Manager inspection.

STEP 05 must not introduce stocking authorization
or individual crab registration workflow behavior
outside its approved scope.

---

## 15. Final Completion Statement

STEP 04 local implementation and verification are complete.

The direct Farm Manager inspection workflow has been
implemented across the domain, application, API,
authorization, persistence, and migration layers.

The reconciliation migration passed all three planned
isolated PostgreSQL scenarios.

The five new critical tests passed.

The final full regression completed with:

    Total:   1207
    Passed:  1202
    Failed:  0
    Skipped: 5

Shared deployment remains deferred pending approved
ownership remediation and deployment readiness review.

The repository may proceed to STEP 05 local development
after the STEP 04 changes are committed.
