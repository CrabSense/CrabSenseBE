# WF-01 — STEP 05: Staff Inspection Workflow

## 1. Implementation Status

- Implementation: Completed
- Critical workflow tests: Passed
- Full regression: Passed
- EF model verification: Passed
- Local development continuation: GO
- Shared database deployment: NO-GO
- Final Git commit: Pending

## 2. Repository Baseline

- Repository: CrabSenseBE
- Branch: `feat/staff-inspection-workflow-v1`
- Baseline commit: `774c3237cc731d1a0a8dfe905ba7704323d6ea26`
- Framework: .NET 8
- Persistence: Entity Framework Core 8 and PostgreSQL
- Workflow: WF-01 — Inbound Crab Lot Inspection and Stocking

STEP 05 extends the canonical inspection assignment and inspection report entities introduced in STEP 04.

The existing Direct Manager Inspection implementation remains supported.

## 3. Implementation Objectives

STEP 05 introduces delegated whole-lot inspection performed by eligible Farm Staff under the supervision of the responsible Farm Manager.

The implementation supports:

- Staff inspection assignment.
- Staff inspection reassignment.
- Initial report submission.
- Manager correction requests.
- Corrected report revisions.
- Manager report acceptance.
- Canonical crab lot status transitions.
- Actor-scoped inspection details and task listing.
- Optimistic concurrency validation.
- Serializable mutation transactions.
- Audit logging and immutable report content history.

Stocking authorization, crab registration, and box allocation remain outside the scope of STEP 05.

## 4. Confirmed Business Rules

### BR-05-01 — Whole-Lot Inspection

An inspection assignment represents the entire crab lot, including multi-area lots.

The assigned Staff member must belong to one of the lot's associated farming areas.

The assignment's FarmingAreaId represents the Staff membership context, not an independent inspection quantity scope.

Task-specific authorization must not expand general farming area permissions.

### BR-05-02 — Assignment Eligibility

Only an authorized Farm Manager may create a Staff inspection assignment.

The Manager must have authorization over every farming area associated with the lot.

The selected Staff must be active, belong to the same Farm Administrator, and report to the responsible Manager.

The Staff farming area must be associated with the lot.

The lot must be Pending, open, unstocked, and free of conflicting inspection or legacy registration activity.

Only one inspection assignment is permitted per crab lot.

### BR-05-03 — Inspection Reassignment

Reassignment is permitted:

- Before the first report submission.
- After the latest report receives ChangesRequested.

Reassignment is prohibited while a report awaits review or after inspection completion.

Reassignment preserves the assignment identity, responsible Manager, and historical report authorship.

The former Staff member loses task-specific access.

### BR-05-04 — Staff Membership Changes

Employee reassignment and inspection reassignment are separate operations.

Staff deactivation or membership changes must not automatically transfer inspection responsibility or delete inspection history.

Staff must satisfy current membership authorization before continuing inspection operations.

A previously valid submitted report remains reviewable by its responsible Manager, subject to current Manager authorization.

### BR-05-05 — Responsible Manager Review

Only the original responsible Manager may review submitted inspection reports.

The Manager must remain active and authorized over the complete lot scope.

Inspection responsibility must not be automatically transferred to another Manager.

### BR-05-06 — Immutable Report Revisions

Submitted report content cannot be edited directly.

A correction request changes review metadata and report status without modifying the submitted inspection content.

A corrected submission creates a new report identity and the next sequential revision number.

Historical revisions preserve their original authors, quantities, results, evidence, and submission timestamps.

Accepted reports are terminal and cannot be reviewed or resubmitted.

### BR-05-07 — Canonical Workflow Transitions

Inspection assignment statuses:

- Assigned
- Completed

Inspection report statuses:

- Submitted
- ChangesRequested
- Accepted

The lot remains Pending during assignment, reassignment, submission, and correction requests.

Accepting a Good report transitions the lot from Pending to Allocating.

Accepting a Bad report transitions the lot from Pending to Cancelled.

Inspection mutations must participate in lot concurrency protection.

Inspection operations must preserve declared inbound quantities, StockedAt, and ClosedAt.

### BR-05-08 — API and Authorization Boundaries

Staff inspection operations are exposed through dedicated inspection endpoints under `/api/crab-lots`.

Controller role restrictions are supplemented by application-level identity, ownership, membership, lot scope, and task-specific authorization.

Existing Direct Manager Inspection and unrelated operational APIs remain supported.

## 5. Workflow Lifecycle

### Initial Assignment

- CrabLot: Pending
- InspectionAssignment: Assigned
- InspectionReport: None

### Staff Submission

- CrabLot: Pending
- InspectionAssignment: Assigned
- InspectionReport: Submitted

### Manager Requests Changes

- CrabLot: Pending
- InspectionAssignment: Assigned
- InspectionReport: ChangesRequested

A corrected submission creates a new Submitted report revision.

### Manager Accepts Good Result

- CrabLot: Allocating
- InspectionAssignment: Completed
- InspectionReport: Accepted

### Manager Accepts Bad Result

- CrabLot: Cancelled
- InspectionAssignment: Completed
- InspectionReport: Accepted

Inspection completion does not start stocking or close the crab lot.

## 6. Domain Implementation

The existing CrabLotInspectionAssignment and CrabLotInspectionReport entities are extended to support delegated inspection.

Assignment domain behavior supports creation, reassignment, submission registration, correction registration, and completion.

Report domain behavior supports initial submission, sequential revisions, correction requests, and acceptance.

No additional persisted entity properties, database tables, or persisted workflow enums are introduced by STEP 05.

## 7. Application Architecture

The existing CrabLotInspectionService implements both:

- ICrabLotInspectionService
- ICrabLotStaffInspectionService

The service is organized into partial class files:

- CrabLotInspectionService.cs
- CrabLotInspectionService.StaffAssignments.cs
- CrabLotInspectionService.StaffReports.cs
- CrabLotInspectionService.StaffReads.cs

Both service interfaces resolve through the same concrete scoped service registration.

Existing UnitOfWork and authorization coordination infrastructure are reused.

## 8. API Contracts

Base route: `/api/crab-lots`

| Method | Route                                         | Authorized Role        |
| ------ | --------------------------------------------- | ---------------------- |
| POST   | `/{id}/inspections/direct`                    | FarmManager            |
| POST   | `/{id}/inspections/assign`                    | FarmManager            |
| PATCH  | `/{id}/inspections/reassign`                  | FarmManager            |
| POST   | `/{id}/inspections/reports`                   | FarmStaff              |
| POST   | `/{id}/inspections/reports/{reportId}/review` | FarmManager            |
| GET    | `/{id}/inspections`                           | FarmManager, FarmStaff |
| GET    | `/inspection-tasks`                           | FarmManager, FarmStaff |

The Direct Inspection endpoint is preserved from STEP 04.

STEP 05 introduces six new endpoints.

Manager review actions are Accept and RequestChanges.

Successful operations follow the existing HTTP 200 and ApiResponse conventions.

## 9. Concurrency and Persistence

Inspection mutations use the existing serializable transaction boundary.

Concurrency protection includes:

- Crab lot concurrency version.
- Inspection assignment concurrency version.
- Inspection report concurrency version.
- Expected assignment version validation.
- Expected report version validation.
- Latest persisted report identity validation.
- Unique inspection assignment per crab lot.
- Unique report revision per assignment.
- Existing current-report uniqueness constraints.

Assignment and report versions advance according to their domain mutations.

Every effective inspection mutation advances the lot concurrency version.

An identical authorized reassignment is treated as a no-op.

Read operations must not advance concurrency versions or persist changes.

Report creation, report review, assignment mutation, lot mutation, and audit persistence participate in the same transaction boundary where applicable.

## 10. Scoped Read and Evidence Policies

The responsible Manager may access the complete authorized inspection report history.

Currently authorized Staff receive the latest report revision required to perform their assigned inspection.

Former or unauthorized Staff must not receive inspection task details.

Task summaries exclude detailed report history and evidence URLs.

Staff inspection responses do not expose registered evidence URLs.

Manager detail responses revalidate registered evidence references before exposing them.

Staff report submission may reference authorized registered lot evidence without obtaining general media-management permissions.

Dedicated Staff evidence upload and download operations are not implemented in STEP 05.

## 11. Source Change Inventory

### Modified Production Files

1. src/CrabSenseBE.Domain/Entities/CrabLotInspectionAssignment.cs
2. src/CrabSenseBE.Domain/Entities/CrabLotInspectionReport.cs
3. src/CrabSenseBE.Application/DTOs/Farm/CrabLotInspectionDtos.cs
4. src/CrabSenseBE.Application/Common/CrabLotInspectionAuthorizationGuard.cs
5. src/CrabSenseBE.Application/Common/CrabLotInspectionRequestValidator.cs
6. src/CrabSenseBE.Application/Services/CrabLotInspectionService.cs
7. src/CrabSenseBE.Application/DependencyInjection.cs
8. src/CrabSenseBE.Api/Controllers/FarmLotController.cs

### New Production Files

1. src/CrabSenseBE.Application/Interfaces/ICrabLotStaffInspectionService.cs
2. src/CrabSenseBE.Application/Services/CrabLotInspectionService.StaffAssignments.cs
3. src/CrabSenseBE.Application/Services/CrabLotInspectionService.StaffReports.cs
4. src/CrabSenseBE.Application/Services/CrabLotInspectionService.StaffReads.cs

### Modified Test File

- tests/CrabSenseBE.UnitTests/Application/CrabLotInspectionServiceTests.cs

Total source and test files: 13.

No Infrastructure source files or historical migrations were modified.

## 12. Critical Test Verification

STEP 05 follows the approved maximum budget of five new executable tests.

| Test ID  | Coverage                                                                   | Result |
| -------- | -------------------------------------------------------------------------- | ------ |
| WF05-T01 | Assignment, reassignment, scoped reads, and former Staff access revocation | PASS   |
| WF05-T02 | Unauthorized actors, membership revocation, and stale assignment versions  | PASS   |
| WF05-T03 | Correction requests, corrected revisions, and immutable report history     | PASS   |
| WF05-T04 | Good acceptance and transition to Allocating                               | PASS   |
| WF05-T05 | Bad acceptance and persistence failure propagation                         | PASS   |

The five existing Direct Inspection tests also passed.

The new tests reuse the existing inspection test fixture.

## 13. Final Regression Results

Verification date: December 2, 2026.

| Metric                            | Result |
| --------------------------------- | -----: |
| Build warnings                    |      0 |
| Build errors                      |      0 |
| Build exit code                   |      0 |
| Total discovered tests            |   1325 |
| Passed                            |   1320 |
| Failed                            |      0 |
| Skipped                           |      5 |
| Test exit code                    |      0 |
| New Staff Inspection tests passed |    5/5 |

The previous regression baseline contained 1320 tests.

STEP 05 adds exactly five executable tests.

The five skipped tests belong to existing opt-in PostgreSQL integration suites:

- Database backup and recovery.
- Employee reassignment persistence failure rollback.
- Employee reassignment atomic persistence.
- Authorization coordination lock-loss protection.
- Scoped sensor history on PostgreSQL.

No new Staff Inspection test was skipped.

## 14. EF Model and Migration Verification

| Verification                       | Result |
| ---------------------------------- | ------ |
| EF Core CLI                        | 8.0.0  |
| Offline migration inventory        | PASS   |
| Total discovered migrations        | 122    |
| Duplicate migration identifiers    | 0      |
| Missing required migrations        | 0      |
| Historical migration modifications | None   |
| Model snapshot modifications       | None   |
| Pending model changes              | None   |
| Model verification exit code       | 0      |
| New migrations required            | 0      |

Required migrations confirmed in the compiled migration inventory:

- 20261130171925_AddEmployeeFarmAdministratorOwnership
- 20261201161718_ReconcileCrabLotInspectionSchema

EF verification used a local design-time placeholder connection and offline migration discovery.

No shared database update was performed as part of this verification.

The offline migration inventory does not establish which migrations have been applied to any deployed database.

## 15. Compatibility Preservation

STEP 05 preserves existing:

- Direct Manager Inspection.
- Farm ownership authorization.
- General farming area authorization.
- Employee assignment and reassignment infrastructure.
- UnitOfWork transaction protections.
- Authorization coordination middleware.
- Authorization transaction interceptor.
- Legacy crab registration protections.
- Rail, camera, box inspection, harvest, and related operational modules.

The final regression reported no failures.

## 16. Implementation Decisions and Known Limitations

The following implementation decisions were adopted:

- Reuse the canonical STEP 04 inspection entities and schema.
- Organize the inspection service through partial classes.
- Treat identical authorized reassignment as a no-op.
- Advance assignment concurrency during report submission and review.
- Expose complete report history to authorized responsible Managers.
- Limit Staff responses to the current relevant report revision.
- Exclude evidence URLs from Staff inspection responses.
- Reject inconsistent persisted inspection state rather than automatically repair it.
- Reuse existing serializable transactions for consistent scoped reads.

Remaining limitations:

- The five new tests are primarily application-service tests using mocked persistence.
- Real PostgreSQL Staff Inspection atomic rollback has not been independently verified.
- Concurrent Staff Inspection submissions and reviews across independent PostgreSQL connections have not been independently verified.
- Inspection-specific EF navigation fix-up during reassignment remains unverified.
- Static API routes and DI registrations were inspected, but dedicated runtime HTTP and DI resolution tests for all new endpoints were not performed.
- Existing Swagger grouping and schema identifier tests passed; complete runtime OpenAPI document generation was not independently verified.
- Non-empty Staff report evidence authorization requires additional dedicated verification.
- External evidence download authorization has not been fully verified.
- Staff-specific evidence upload and download endpoints remain outside the current implementation.
- Task listing does not currently provide pagination and may execute multiple queries per assignment.
- Invalid historical evidence may block Manager detail retrieval or review.
- Shared database migration history, schema state, and employee ownership remediation require separate deployment verification.

These limitations must not be interpreted as completed PostgreSQL or production deployment verification.

## 17. Deployment Decision

### Local Development

GO for continuing WF-01 implementation.

### Shared Database Deployment

NO-GO until the existing ownership remediation and database migration compatibility requirements have been verified.

STEP 05 does not authorize database resets, modification of historical migration records, or automatic application of pending migrations.

## 18. Next Step

STEP 06 — Stocking Authorization & Validation.

The next implementation must consume the canonical accepted inspection report and preserve all STEP 05 authorization, revision history, and transaction guarantees.

Stocking eligibility must be evaluated independently from inspection completion.

StockedAt must only be recorded when the assigned Staff member actually starts stocking.

The accepted inspection's actual live quantity must be considered when defining the stocking registration target.

Existing StockingAssignment schema, migration history, service contracts, and current main branch changes must be audited before implementation.

## 19. Final Checkpoint

STEP 05 implementation, critical tests, full regression, and offline EF model compatibility verification are complete.

Final repository completion requires staging the approved files, reviewing the staged diff, and creating the STEP 05 Git commit.
