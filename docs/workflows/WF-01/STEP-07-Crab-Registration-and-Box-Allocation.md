# WF-01 STEP 07 — Crab Registration and Box Allocation

## 1. Implementation Status

- Workflow: WF-01 — Crab Lot Stocking Workflow
- Step: STEP 07 — Crab Registration and Box Allocation
- Implementation branch: `feat/crab-registration-box-allocation-v1`
- Implementation baseline: `472c8f11c072aeac69391cbd46199e79a76c3bfe`
- Implementation date: December 3, 2026
- Status: Implementation completed under the approved reduced verification scope
- Implementation mode: Strict Fast Implementation Mode
- Shared database deployment: Not performed

## 2. Objective

STEP 07 implements canonical individual crab registration and physical box allocation after successful inspection acceptance, independent stocking authorization, and stocking execution.

The implementation ensures that only the currently authorized assigned Farm Staff member can register crabs within the designated execution area.

Registration is constrained by the accepted actual live quantity rather than the originally declared inbound quantity.

Crab identity generation, QR traceability, physical allocation, registration progress, operational histories, audit logging, and concurrency updates are persisted within a single serializable transaction.

## 3. Approved Business Rules

| Rule     | Description                                                                                                                            |
| -------- | -------------------------------------------------------------------------------------------------------------------------------------- |
| BR-07-01 | Registration requires a canonical accepted Good inspection, an active InProgress stocking assignment, and an open Allocating crab lot. |
| BR-07-02 | Only the currently authorized assigned Farm Staff member may execute registration.                                                     |
| BR-07-03 | Registration is restricted to the stocking assignment execution area.                                                                  |
| BR-07-04 | The registration target is the accepted actual live quantity.                                                                          |
| BR-07-05 | Single and batch registration are supported. Batch registration is limited to 80 crabs and is atomic.                                  |
| BR-07-06 | Crab identifiers and QR codes must remain unique.                                                                                      |
| BR-07-07 | Physical box eligibility must be validated before allocation.                                                                          |
| BR-07-08 | Manual and automatic box allocation are supported without cross-area fallback.                                                         |
| BR-07-09 | Crab creation, QR creation, box allocation, histories, audit logging, and registration progress are atomic.                            |
| BR-07-10 | Concurrent registration must protect target limits, identifiers, physical box occupancy, and expected workflow versions.               |
| BR-07-11 | Registration must preserve stocking timestamps and must not automatically complete or close the crab lot.                              |
| BR-07-12 | Legacy registration compatibility and canonical workflow protection must be maintained.                                                |

The detailed architectural decisions are recorded in `STEP-07A-Registration-Architecture.md`.

## 4. Implementation Breakdown

| Phase | Scope                                                      | Status    |
| ----- | ---------------------------------------------------------- | --------- |
| 07A   | Business rules and architecture                            | Completed |
| 07B   | Active stocking registration authorization                 | Completed |
| 07C   | Domain behavior and persistence integrity                  | Completed |
| 07D   | Physical box eligibility and allocation                    | Completed |
| 07E   | Atomic registration service                                | Completed |
| 07F   | API integration and legacy compatibility                   | Completed |
| 07G   | Critical tests, regression recovery and final verification | Completed |

## 5. Registration Authorization

Registration requires all of the following conditions:

- The authenticated user is an active Farm Staff member.
- The user is the currently assigned stocking Staff member.
- Current ownership and Staff membership remain valid.
- The responsible Manager retains the required authorization.
- The canonical accepted inspection report remains valid.
- The inspection result is Good.
- The stocking assignment is InProgress.
- The crab lot is Allocating.
- The crab lot is not closed.
- Stocking has already started.
- The expected lot and assignment concurrency versions match persisted state.
- The requested registration quantity does not exceed the remaining target.

Historical inspection information remains independent of the former inspector's current employment status.

## 6. Registration Target and Progress

The canonical registration target is calculated as:

`TargetQuantity = ActualQuantity - ActualDeadOnArrival`

Registration progress is calculated from persisted individual crab records:

`RegisteredQuantity = Count of registered crabs belonging to the lot`

`RemainingQuantity = TargetQuantity - RegisteredQuantity`

The registration count includes previously registered individuals regardless of their subsequent lifecycle status.

Reaching the registration target does not automatically submit a stocking summary, complete the stocking assignment, complete the crab lot, or close the crab lot.

Those operations remain outside the STEP 07 boundary.

## 7. Registration Modes

### Manual Allocation

Each registration item must identify its destination box.

Duplicate box identifiers within one request are rejected.

Every requested box must satisfy the physical eligibility and execution-area requirements.

A single invalid destination rejects the entire request.

### Automatic Allocation

The application selects eligible boxes within the stocking assignment execution area.

An optional farming row restriction can be provided.

Automatic allocation does not fall back to another farming area.

Allocation uses deterministic ordering based on farming row identity, box code, and box identity.

Insufficient eligible capacity rejects the entire request.

### Batch Rules

- Minimum batch size: 1.
- Maximum batch size: 80.
- Allocation mode applies to the entire request.
- Mixed manual and automatic allocation is not supported within one request.
- Initial weight, carapace width, and carapace length must be positive.
- Batch registration is all-or-nothing.

## 8. Crab Identity and QR Traceability

The canonical registration process generates system-managed crab identifiers.

Identifier format:

`CRAB-0001`

QR format:

`QR-CRAB-0001`

The identifier allocator considers existing crab and QR identifiers when selecting available system codes.

Each registered crab receives a corresponding active traceability QR record.

QR payload generation reuses the existing traceability conventions.

The initial QR record references the registered crab and its allocated physical box.

Database uniqueness constraints provide additional protection against conflicting identifier creation.

## 9. Physical Box Eligibility

A destination box must:

- Belong to the authorized stocking execution area.
- Belong to an operational farming row.
- Be eligible for initial physical allocation.
- Have an available, unoccupied state.
- Have no conflicting open allocation.
- Have no conflicting live crab occupancy.

Stocking authorization and StartStocking capacity checks do not reserve physical boxes.

Physical eligibility is revalidated during each registration operation.

## 10. Atomic Persistence

Each successful registration operation persists:

- Individual Crab entities.
- Traceability QR records.
- Open CrabBoxAllocation records.
- Updated physical box occupancy.
- Box status history.
- Initial crab status history.
- Initial crab weight and measurement history.
- Stocking operation audit information.
- Updated crab lot concurrency state.
- Updated stocking assignment concurrency state.

All registration mutations execute within the existing serializable UnitOfWork transaction boundary.

A failure during persistence must roll back the complete registration operation.

## 11. Lifecycle and Timestamp Preservation

Registration preserves the canonical stocking start timestamp.

The following values are not automatically changed by registration:

- `CrabLot.StockedAt`
- `CrabLot.ClosedAt`
- `CrabLot.Status`
- `CrabLotStockingAssignment.Status`
- `CrabLotStockingAssignment.StartedAt`

The lot remains Allocating and the stocking assignment remains InProgress after reaching the target.

Successful registration advances the lot and stocking assignment concurrency versions once per operation, rather than once per individual crab.

## 12. API Contract

Canonical registration endpoint:

`POST /api/crab-lots/{id}/stocking/register`

Required role:

`FarmStaff`

Request DTO:

`RegisterCrabLotCrabsRequest`

Registration item DTO:

`CrabLotRegistrationItem`

Response DTO:

`CrabLotRegistrationResultDto`

Individual registered crab response:

`RegisteredCrabDto`

Example automatic registration request:

```json
{
  "expectedLotVersion": 3,
  "expectedAssignmentVersion": 1,
  "allocationMode": "Automatic",
  "items": [
    {
      "weightGram": 120,
      "carapaceWidthMm": 85,
      "carapaceLengthMm": 65,
      "gender": "Male"
    }
  ]
}
```

The concurrency values above are illustrative. Clients must use the current persisted versions returned by the authorized workflow APIs.

The registration response includes the canonical target quantity, registered quantity, remaining quantity, newly registered individuals, physical box identifiers, QR codes, and updated workflow versions.

## 13. Legacy Registration Compatibility

Canonical lots must not bypass the dedicated stocking registration endpoint.

The legacy registration guard checks for existing canonical inspection or stocking assignments.

Legacy registration capacity remains zero for canonical lots.

Existing legacy registration behavior remains available for eligible noncanonical lots.

Existing registration entry points continue to use the shared legacy registration protection.

Existing test fixtures were updated to provide the required stocking assignment repository dependency.

## 14. Database Integrity Migration

Migration:

`20261202192710_ReconcileCrabRegistrationIntegrity`

The migration introduces or reconciles the following integrity objects:

- `UX_Crabs_QrCode`
- `UX_QrCodes_Code`
- `UX_CrabBoxAllocations_OpenBox`
- `UX_CrabBoxAllocations_OpenCrab`
- `IX_CrabLots_LotCode`
- `FK_QrCodes_Crabs_CrabId`

Existing compatible schema objects are preserved.

Existing historical nonunique allocation indexes remain available.

The migration validates historical data before applying new integrity constraints.

Incompatible schema definitions, duplicate identities, conflicting open allocations, and orphaned QR references are rejected rather than silently repaired.

The migration also reconciles database functions protecting canonical registration targets and lot updates.

A canonical registration deletion protection trigger prevents permanent deletion of individual crab records associated with the canonical workflow.

Existing physical occupancy and concurrency triggers are retained.

The migration is forward-only. Automatic downgrade is intentionally unsupported because reconciliation can reuse preexisting database objects.

Historical migrations were not intentionally rewritten.

## 15. Existing Allocation Compatibility

FarmHistoryService allocation operations were placed within a serializable transaction boundary.

Existing open allocations are closed and persisted before creating a replacement open allocation within the same transaction.

This ordering supports the filtered unique allocation indexes.

Historical allocation records remain preserved.

Existing mocked allocation tests were updated to execute the serializable operation callback.

Dedicated relational transfer compatibility and all alternative allocation writers require further runtime verification before production deployment.

## 16. PostgreSQL Migration Verification

Verification was performed against isolated PostgreSQL 17.10 infrastructure.

| Scenario                                             | Result |
| ---------------------------------------------------- | ------ |
| Fresh migration chain                                | Passed |
| Existing compatible schema reconciliation            | Passed |
| Preservation of compatible object identities         | Passed |
| Incompatible index rejection                         | Passed |
| Duplicate QR rejection                               | Passed |
| Orphan QR foreign key rejection                      | Passed |
| Partial DDL rollback                                 | Passed |
| Historical data preservation at migration checkpoint | Passed |
| Historical migration history preservation            | Passed |

Database migration history:

| Database                     | Migration count |
| ---------------------------- | --------------: |
| `crabsense_wf06_integration` |             123 |
| `crabsense_wf07_fresh`       |             124 |
| `crabsense_wf07_compatible`  |             124 |
| `crabsense_wf07_negative`    |             123 |

The compatible database was subsequently used for STEP 07 runtime integration tests and therefore contains additional synthetic test data.

The protected STEP 06 baseline and shared Supabase database were not intentionally updated.

## 17. Database Business Integrity Verification

Seven direct PostgreSQL business integrity assertions were executed successfully:

- Registration using the accepted actual live quantity.
- Registration before StartStocking rejection.
- Registration beyond the accepted actual live target rejection.
- Wrong execution area rejection.
- Permanent canonical registration deletion rejection.
- Canonical crab lot reassignment rejection.
- Ordinary lifecycle update and concurrency version compatibility.

The verification transaction was rolled back.

No test registration records from that direct SQL verification were retained.

These assertions do not represent complete application-level or deployment-level verification.

## 18. Critical Test Coverage

The approved executable test budget was limited to five new tests.

| Test ID | Coverage                                                                                                        | Result |
| ------- | --------------------------------------------------------------------------------------------------------------- | ------ |
| CT07-01 | Assigned Staff authorization, stale state rejection and legacy registration protection                          | Passed |
| CT07-02 | Manual registration, automatic batch registration, identifiers, QR records, histories and registration progress | Passed |
| CT07-03 | Box eligibility, duplicate destinations, wrong area and atomic batch validation                                 | Passed |
| CT07-04 | Real PostgreSQL concurrent registration and target/box contention                                               | Passed |
| CT07-05 | Real PostgreSQL persistence failure and atomic rollback                                                         | Passed |

Application test file:

`tests/CrabSenseBE.UnitTests/Application/CrabLotStockingWorkflowTests.cs`

PostgreSQL test file:

`tests/CrabSenseBE.UnitTests/Infrastructure/Wf01RegistrationPostgresTests.cs`

The PostgreSQL tests reuse the existing isolated workflow fixture approach, independent DbContexts, concurrent save synchronization, and post-save failure injection.

The focused PostgreSQL execution completed with two passed tests, zero failed tests, and zero skipped tests.

All five critical tests passed across the recorded verification runs.

## 19. Regression Recovery

The initial full regression produced:

- Total: 1323.
- Passed: 1290.
- Failed: 26.
- Skipped: 7.

The failures were associated with legacy registration repository mock configuration and the newly introduced serializable allocation execution boundary.

Existing fixture configurations were corrected in:

- `BoxDetailServiceAddCrabTests.cs`
- `ClosedCrabLotRegistrationTests.cs`
- `FarmHistoryServiceTests.cs`

The targeted regression subsequently completed with:

- Total: 56.
- Passed: 56.
- Failed: 0.
- Skipped: 0.

No additional executable tests were introduced during regression recovery.

## 20. Final Regression

The final full solution test execution completed successfully.

| Metric         |       Result |
| -------------- | -----------: |
| Total tests    |         1323 |
| Passed         |         1314 |
| Failed         |            0 |
| Skipped        |            9 |
| Test duration  | 13.9 seconds |
| Solution build |       Passed |

The nine skipped tests consisted of:

- Three isolated Staff reassignment PostgreSQL tests.
- Two isolated STEP 06 stocking PostgreSQL tests.
- Two isolated STEP 07 registration PostgreSQL tests.
- One scoped sensor history PostgreSQL test.
- One database backup recovery PostgreSQL test.

The two STEP 07 PostgreSQL tests were executed successfully in earlier isolated runs.

The final default regression did not reexecute those PostgreSQL tests because their connection environment variables were not configured.

Consequently, the five-test critical coverage result is based on combined verification evidence, rather than five critical tests executed together in the final default regression.

## 21. EF Model and Repository Verification

Final EF model verification:

`No changes have been made to the model since the last migration.`

Applied migration count on the migrated STEP 07 databases: 124.

Latest migration:

`20261202192710_ReconcileCrabRegistrationIntegrity`

Git diff verification passed.

An LF-to-CRLF conversion warning remains for `CrabLotStockingAuthorizationGuard.cs`.

This warning is not a compilation failure or a Git diff integrity failure.

## 22. PostgreSQL Test Environment

- Host: `127.0.0.1`
- Port: `55432`
- Database: `crabsense_wf07_compatible`
- Username: `crabsense_test`
- Execution profile: `Local`
- Cluster directory: `D:\Crab\CrabSense-WF06-PG\data`

Environment variables:

- `CRABSENSE_WF07_TEST_DB`
- `CRABSENSE_WF07_TEST_PROFILE`
- `CRABSENSE_WF07_TEST_CLUSTER`

Credentials must be supplied securely at execution time.

Passwords must not be committed to source control or documentation.

The isolated database must be verified before running integration tests.

## 23. Verification Limitations and Outstanding Risks

The following limitations remain open:

- Dedicated canonical registration progress read compatibility verification.
- Registration target expansion beyond the originally declared live quantity.
- Full global QR issuance, reissuance, deletion, and historical data compatibility.
- Dedicated cross-lot registration contention coverage.
- Dedicated real PostgreSQL verification of alternative physical allocation writers.
- End-to-end HTTP and frontend integration coverage beyond the existing verification scope.
- Full runtime verification of authorization coordination for the new registration route.
- STEP 07 PostgreSQL CI runner integration.
- Actual Linux CI and migration bundle execution.
- Production database role and permission verification.
- Production migration preflight against real historical records.
- Complete historical workflow compatibility and closure statistics alignment.
- Performance verification for identifier allocation and large datasets.

The PostgreSQL fixture was adapted from STEP 06 to reduce implementation time. Some fixture duplication remains.

The approved five-test budget does not provide exhaustive scenario coverage.

These limitations must not be represented as completed verification.

## 24. Deployment Decision

STEP 07 implementation and the approved local verification scope are complete.

Development may proceed to STEP 08.

Shared Supabase deployment remains NO-GO until the outstanding deployment and compatibility risks are reviewed.

Do not automatically merge this branch into main if merging can trigger shared database deployment.

No shared Supabase migration update was performed during STEP 07 implementation.

## 25. Next Workflow Step

STEP 08 — Stocking Summary and Manager Review.

The next step must establish and confirm the business rules governing stocking summary submission, review, corrections, approval, and completion.

STEP 08 must reuse the existing canonical inspection, stocking assignment, registration progress, physical allocation, authorization, transaction, and concurrency infrastructure.

The final registered quantity must be derived from persisted canonical registration records.

Stocking completion and crab lot closure must remain independent business operations.

Existing STEP 07 behavior must not be weakened by subsequent implementation.


## STEP 07H.4 — Canonical Registration Progress Compatibility

### Objective

Ensure that registration progress is calculated consistently across general crab lot responses, canonical stocking details, stocking task summaries, and lot closure snapshots.

### Business Rules

- Canonical registration targets are derived from the validated stocking assignment and its accepted Good inspection report.
- Legacy registration targets retain the declared quantity minus declared dead-on-arrival quantity calculation.
- Registered quantity includes all registered crabs, regardless of lifecycle status or current physical box assignment.
- Remaining quantity represents registration progress rather than physical box availability.
- Partial-scope callers must not receive unauthorized whole-lot registration quantities.
- Inspected lots without a stocking assignment must not fall back to a legacy registration target.
- Registration completion must not automatically change workflow status or close the crab lot.
- Existing declared quantity fields and historical closure snapshots remain unchanged.

### Implementation

Added the shared `CrabLotRegistrationProgress` calculation component.

Extended the following DTO contracts:

| DTO                      | Added Properties                                                  |
| ------------------------ | ----------------------------------------------------------------- |
| CrabLotDto               | RegistrationTargetQuantity, RegisteredQuantity, RemainingQuantity |
| CrabLotStockingDetailDto | RegisteredQuantity, RemainingQuantity                             |
| CrabLotStockingTaskDto   | RegisteredQuantity, RemainingQuantity                             |

General crab lot read operations now execute within the existing serializable transaction boundary.

Canonical stocking read operations reuse their existing authorization and transaction infrastructure.

Lot closure calculations now resolve the validated canonical stocking target instead of incorrectly relying on declared inbound quantities.

Existing response fields, authorization boundaries, assignment concurrency versions, and workflow status semantics are preserved.

### Test Infrastructure Compatibility

Updated existing test fixtures to support:

- Serializable execution for general crab lot list and detail responses.
- Canonical inspection and stocking assignment repository access.
- Predicate-based registered crab counting.
- Existing API permission scenarios.

No new executable tests were introduced.

### Verification Results

| Verification              | Result |
| ------------------------- | ------ |
| Release compilation       | PASS   |
| Git diff check            | PASS   |
| Scoped tests discovered   | 62     |
| Passed                    | 60     |
| Failed                    | 0      |
| Expected PostgreSQL skips | 2      |
| Test exit code            | 0      |
| New migrations            | 0      |
| New executable tests      | 0      |

Test evidence:

`WF01-STEP07H4-ScopedRegression-Final.trx`

### Remaining Verification

The two WF-06 PostgreSQL integration tests require the isolated PostgreSQL environment.

PostgreSQL runtime verification, including offline sync transaction compatibility and registration progress consistency, remains part of STEP 07H.6.

The additional per-lot and per-task read queries have not undergone performance benchmarking.

No shared database deployment or main branch merge is authorized by this checkpoint.

### Completion Status

Implementation and scoped regression verification completed.

Next phase: STEP 07H.5 — Latest Main Integration.
