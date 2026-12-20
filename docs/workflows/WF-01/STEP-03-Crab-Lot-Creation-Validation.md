# WF-01 — STEP 03: Crab Lot Creation & Validation

## 1. Checkpoint Information

| Property                            | Value                                    |
| ----------------------------------- | ---------------------------------------- |
| Project                             | CrabSenseBE                              |
| Workflow                            | WF-01 — Crab Lot Inbound and Stocking    |
| Implementation Step                 | STEP 03                                  |
| Branch                              | feat/crab-lot-creation-validation        |
| Baseline Branch                     | feat/domain-workflow-foundation          |
| Baseline Commit                     | a5123b6acbd85a75419e029a6117fdfcd1140d16 |
| Verification Date                   | December 1, 2026                         |
| Implementation Status               | Completed                                |
| Regression Verification             | Passed with deferred integration tests   |
| EF Model Verification               | Passed                                   |
| Physical LotCode Index Verification | Passed                                   |
| Repository Finalization             | Pending commit and push                  |
| Production Readiness                | Not Ready                                |

## 2. Overview

STEP 03 establishes controlled Crab Lot creation for the WF-01 inbound and stocking workflow.

The implementation builds upon the ownership, operational authorization, transaction protection, domain rules, and workflow state foundations established in STEP 01 and STEP 02.

Existing application services, entities, repositories, API contracts, and database mappings are reused wherever possible.

This step does not implement Crab Lot inspection, inspection assignment, stocking authorization, individual crab registration, or stocking summary approval.

## 3. Implementation Objectives

- Restrict Crab Lot creation to authorized Farm Managers.
- Enforce multi-area ownership and assignment boundaries.
- Reject invalid or empty farming area identifiers.
- Require active farming areas for new Crab Lots.
- Validate declared inbound information.
- Normalize timestamps and numeric values.
- Preserve the initial WF-01 workflow state.
- Strengthen LotCode uniqueness handling.
- Persist Crab Lots and their area associations atomically.
- Maintain compatibility with existing API request and response structures.
- Minimize unnecessary test expansion and database changes.

## 4. Business Rules and Implementation Policies

| ID       | Rule                                                                                                                |
| -------- | ------------------------------------------------------------------------------------------------------------------- |
| BR-03-01 | Only an active and authorized Farm Manager may create a Crab Lot in production.                                     |
| BR-03-02 | A new Crab Lot must be associated with at least one valid farming area.                                             |
| BR-03-03 | All requested farming areas must belong to the same Farm Administrator and the creating Manager's authorized scope. |
| BR-03-04 | Requested farming areas must be active.                                                                             |
| BR-03-05 | Duplicate farming area identifiers are deduplicated.                                                                |
| BR-03-06 | Empty farming area identifiers must be rejected.                                                                    |
| BR-03-07 | Declared Quantity must be greater than zero.                                                                        |
| BR-03-08 | DeadOnArrival must be between zero and Quantity.                                                                    |
| BR-03-09 | LotCode must remain unique.                                                                                         |
| BR-03-10 | Name and LotCode must respect existing database length limits.                                                      |
| BR-03-11 | A newly created Crab Lot must have Pending workflow status.                                                         |
| BR-03-12 | StockedAt and ClosedAt must initially be null.                                                                      |
| BR-03-13 | Crab Lot creation and required area associations must persist within the same transaction.                          |
| BR-03-14 | Creation must not perform inspection approval, individual crab registration, or box allocation.                     |

The ownership and workflow rules are inherited from previous implementation steps.

Strict numeric validation, condition validation, and timestamp normalization are STEP 03 implementation policies introduced to improve data consistency. They remain subject to frontend and business compatibility review.

## 5. Implementation Breakdown

| Substep | Description                                                            | Status          |
| ------- | ---------------------------------------------------------------------- | --------------- |
| 03A     | Existing Source Audit and Gap Analysis                                 | Completed       |
| 03B.1   | Actor Authorization, Area Validation and Basic Input Validation        | Completed       |
| 03B.2   | Inbound Data Validation, Transaction Integrity and LotCode Concurrency | Completed       |
| 03C     | API Compatibility and Critical Tests                                   | Completed       |
| 03D.1   | Final Source and Git Diff Verification                                 | Completed       |
| 03D.2   | EF Model Verification and Full Regression                              | Passed          |
| 03D.2A  | LotCode Index Source Verification                                      | Model Confirmed |
| 03D.2B  | Physical PostgreSQL Index Verification                                 | Passed          |
| 03D.3   | Implementation Documentation                                           | Completed       |
| 03D.4   | Git Commit and Push                                                    | Pending         |

## 6. Actor Authorization

### 6.1 Controller Authorization

The existing Crab Lots controller remains responsible for HTTP-level role authorization.

The creation endpoint retains the Farm Manager role restriction.

Endpoint:

POST /api/crab-lots

No additional creation endpoint was introduced.

### 6.2 Application-Level Authorization

FarmLotService now performs an additional actor-role check inside RequireCreateAreasAsync.

The implementation reuses FarmAreaScope and the existing database-backed account authorization model.

Production creation requires an authorized Farm Manager with valid ownership and farming area assignments.

Farm Administrator, Farm Staff, and System Administrator roles do not receive implicit Crab Lot creation permission.

### 6.3 Legacy Test Compatibility

The existing explicitly enabled unscoped unit test path is preserved.

This path supports existing application-level unit tests and must not be enabled in production.

Normal production execution continues to depend on the authenticated account and area authorization requirements established in STEP 01.

## 7. Farming Area Validation

The implementation retains support for both request fields:

- FarmingAreaId
- FarmingAreaIds

The existing normalization mechanism combines supplied identifiers and removes duplicates.

Creation-specific validation now rejects explicitly supplied empty GUID values rather than silently discarding them.

An authenticated creation request must provide at least one valid farming area.

All requested areas must satisfy the existing Farm Manager scope and Farm Administrator ownership requirements.

Each requested farming area must additionally satisfy:

- IsActive equals true.
- Status equals FarmStatus.Active.

The active-area restriction is applied specifically to creation to avoid changing unrelated historical-data access behavior.

The existing FarmAreaScope and FarmOwnershipGuard implementations remain unchanged.

## 8. Required Area Association Persistence

A new Crab Lot must not be successfully created without its required farming area associations.

Creation now validates the availability of the CrabLotAreas repository before adding the new lot when area associations are required.

The existing CrabLotArea entity and relationship mappings are reused.

The lot and its area associations are added within the same serializable transaction operation.

No additional area ownership table or Crab Lot ownership column was introduced.

## 9. Declared Inbound Data Validation

### 9.1 Required Information

The following validation is enforced:

- Name must not be null, empty, or whitespace.
- Name must not exceed 128 characters after trimming.
- Quantity must be greater than zero.
- DeadOnArrival must not be negative.
- DeadOnArrival must not exceed Quantity.
- LotCode must not exceed 32 characters after normalization.

Declared Quantity and DeadOnArrival remain independent from the number of individually registered crabs.

No actual inspection quantity or inspection-approved DOA fields were introduced in this step.

### 9.2 Optional Information

The existing optional inbound fields remain supported:

- SupplierName
- TotalWeightKg
- WeightMinGram
- WeightMaxGram
- UnitPriceVndPerKg
- ShippingCostVnd
- OtherCostVnd
- Condition
- Notes

No additional requirement makes these optional fields mandatory.

## 10. Numeric Validation and Normalization

A creation-specific NormalizeInboundDecimal helper was introduced.

The helper performs:

- Negative-value rejection.
- Decimal rounding to the configured scale.
- Maximum supported numeric range validation.
- Zero-to-null normalization for optional weight values.
- Rejection of positive weight values below the supported storage precision.

Zero remains a valid value for optional price and cost fields.

When both minimum and maximum weight values are positive, WeightMinGram must not exceed WeightMaxGram.

Normalized inbound values are used before derived financial and weight calculations.

The existing RecalcDerived calculation mechanism is retained.

A ValidateDerivedAmounts helper validates calculated average weight, crab cost, and total cost before persistence.

These validations reduce the likelihood of submitting values outside the supported numeric ranges.

The implementation does not modify EF Core precision mappings.

## 11. ImportDate Normalization

A NormalizeImportDate helper was introduced.

The implementation applies the following policy:

| Input            | Behavior                            |
| ---------------- | ----------------------------------- |
| Null             | Use DateTime.UtcNow                 |
| Default DateTime | Use DateTime.UtcNow                 |
| UTC              | Preserve the supplied UTC timestamp |
| Local            | Convert to UTC                      |
| Unspecified      | Interpret the supplied value as UTC |

The same normalization policy is used for Crab Lot creation and next-code generation.

ImportDate remains independent of StockedAt and ClosedAt.

No new restriction on historical or future import dates was introduced.

Clients supplying timestamps without timezone information must account for the UTC interpretation policy.

## 12. Condition Validation

A creation-specific ParseCreateCondition helper was introduced.

Supported canonical values are:

- Good
- Average
- Problem

Recognized aliases include existing supported English and Vietnamese representations implemented by the helper.

Null or whitespace values default to Good.

Unsupported nonempty values are rejected instead of being silently converted to Good.

The existing generic update condition parser remains unchanged.

The declared Condition field does not represent an approved inspection result.

A newly created Crab Lot with Condition equal to Good still requires the subsequent WF-01 inspection workflow.

## 13. Initial Workflow State

New Crab Lots are initialized with:

- Status = CrabLotStatuses.Pending
- StockedAt = null
- ClosedAt = null

The existing creation request field StockedAt remains structurally available for compatibility, but any supplied value is rejected.

Creation does not transition the lot to Allocating, PendingApproval, Completed, or Cancelled.

Creation does not:

- Create an accepted inspection report.
- Create a stocking authorization.
- Start stocking.
- Register individual crabs.
- Occupy boxes.
- Generate stocking summaries.
- Complete the inbound workflow.

The workflow transition rules established in STEP 02 remain unchanged.

## 14. LotCode Generation and Uniqueness

### 14.1 Existing Code Format

Automatic LotCode generation retains the existing format:

LOT-yyyyMMdd-001

The numeric suffix may extend beyond three digits when required.

Client-provided LotCode values remain supported for compatibility.

### 14.2 Code Preview

The existing endpoint remains available:

GET /api/crab-lots/next-code

The endpoint provides a preview of the next available code.

It does not reserve a code or guarantee that the returned code will remain available until submission.

### 14.3 Sequence Overflow Protection

PeekNextLotCodeAsync now rejects sequence exhaustion when the maximum parsed suffix reaches Int32.MaxValue.

No database sequence, sequence table, or additional code allocation service was introduced.

### 14.4 Duplicate Protection

The existing application-level duplicate pre-check is preserved.

The PostgreSQL unique index remains the authoritative database-level uniqueness protection.

The pre-check alone is not considered sufficient to prevent concurrent duplicate insertion.

## 15. Serializable Transaction Integrity

CreateLotAsync now delegates to CreateLotCoreAsync through the existing IUnitOfWork.ExecuteSerializableAsync transaction abstraction.

The serializable operation includes:

1. Required inbound validation.
2. Numeric and timestamp normalization.
3. Actor and farming area authorization.
4. LotCode allocation and duplicate validation.
5. Initial workflow state construction.
6. Derived amount calculation and validation.
7. Crab Lot persistence.
8. Required farming area association persistence.
9. Existing operation audit integration.
10. Explicit SaveChangesAsync execution.
11. Response construction.
12. Transaction completion.

The existing rollback, cleanup, sticky persistence failure, and transaction disposal infrastructure is reused.

No automatic transaction retry was introduced.

The existing ConfigAudit mechanism is retained. This step does not introduce a new mandatory audit persistence contract.

The transaction implementation provides an atomic persistence boundary for the participating operations.

Actual PostgreSQL rollback and concurrent creation behavior remain subject to dedicated runtime verification.

## 16. PostgreSQL Conflict Handling

UnitOfWork now includes IsCrabLotCodeConflict.

The helper recognizes PostgreSQL unique-violation exceptions using:

- SQLSTATE: 23505
- ConstraintName: IX_CrabLots_LotCode

Matching failures are translated into DbUpdateConcurrencyException after the existing rollback and change-tracker cleanup handling.

Existing serialization and deadlock conflict mapping remains available.

Unrelated database errors are not intentionally reclassified by the new LotCode-specific helper.

The existing ExceptionMiddleware maps DbUpdateConcurrencyException and DbUpdateException to HTTP 409.

The HTTP middleware retains its existing generic conflict response messages.

A dedicated runtime test of the new PostgreSQL exception classification was not performed during STEP 03.

## 17. Physical PostgreSQL Index Verification

### 17.1 EF Model

AppDbContext defines a unique index for CrabLot.LotCode.

The existing property maximum length remains 32.

### 17.2 ModelSnapshot

AppDbContextModelSnapshot confirms:

- Entity: CrabLot
- Schema: be
- Table: CrabLots
- Indexed property: LotCode
- Unique: true

No ModelSnapshot changes were introduced.

### 17.3 Physical Database Evidence

The developer executed a read-only PostgreSQL metadata query.

The returned index information confirmed:

| Property       | Result              |
| -------------- | ------------------- |
| Schema         | be                  |
| Table          | CrabLots            |
| Index Name     | IX_CrabLots_LotCode |
| Unique         | true                |
| Valid          | true                |
| Ready          | true                |
| Index Method   | btree               |
| Indexed Column | LotCode             |
| Partial Index  | No                  |

Verified index definition:

```sql
CREATE UNIQUE INDEX "IX_CrabLots_LotCode"
ON be."CrabLots" USING btree ("LotCode");
```

The physical index name matches the new UnitOfWork conflict detection helper.

The existing primary-key index PK_CrabLots was also present, valid, and ready.

### 17.4 Verification Finding Resolution

The original automated source search did not locate the literal index name in migration files.

Subsequent inspection confirmed the unique index in both the EF model and ModelSnapshot.

The read-only PostgreSQL metadata query independently resolved the physical index name question for the queried database.

No source change, new migration, database update, or additional regression execution was required to resolve this finding.

The original automated report remains recorded as 19 of 20 checks passed. Its outstanding physical index question was resolved through supplementary verification rather than by rerunning the automated report.

## 18. Creation Response Optimization

The creation operation no longer reloads the complete Crab Lot area association and crab registration datasets to construct the response.

Instead, the response uses:

- The newly created Crab Lot.
- The validated farming area identifiers.
- An initial registered crab count of zero.

Response construction occurs within the serializable operation.

The existing CrabLotDto and MapLot mechanisms are retained.

## 19. API Compatibility

No existing API routes or request and response DTO structures were removed or renamed.

The following contracts remain available:

- CreateCrabLotRequest
- CrabLotDto
- IFarmLotService
- FarmingAreaId
- FarmingAreaIds
- LotCode
- WorkflowStatus
- Existing next-code endpoint

Creation continues to return the existing HTTP 200 success response.

Expected rejection behavior includes:

| Scenario                         | Expected HTTP Status |
| -------------------------------- | -------------------- |
| Invalid required inbound data    | 400                  |
| Invalid numeric input            | 400                  |
| Unsupported Condition            | 400                  |
| Empty farming area identifier    | 400                  |
| Missing required farming areas   | 400                  |
| Client-supplied StockedAt        | 400                  |
| Unauthorized role                | 403                  |
| Unauthorized farming area scope  | 403                  |
| Cross-owner farming area request | 403                  |
| Inactive requested farming area  | 409                  |
| Duplicate LotCode                | 409                  |
| Recognized transaction conflict  | 409                  |

Request structure compatibility does not guarantee unchanged behavior for previously accepted invalid inputs.

Frontend runtime compatibility remains unverified.

## 20. Testing Strategy

STEP 03 follows Fast Implementation Mode, Risk-Based Testing, and Minimal Critical Testing.

Only two new executable test cases were introduced.

Existing application and HTTP permission tests were enhanced instead of creating unnecessary duplicate test classes.

The existing SetupSerializableExecution test helper is reused to execute mocked transaction callbacks.

Mock-based transaction execution does not establish actual PostgreSQL isolation or rollback guarantees.

### 20.1 New Executable Tests

1. CreateLot_InvalidInboundData_IsRejectedWithoutPersistence
2. CreateLot_DerivedCostExceedsPrecision_IsRejectedWithoutPersistence

### 20.2 Enhanced Existing Application Coverage

Existing tests were extended to verify:

- Declared quantity preservation.
- DOA preservation.
- Numeric normalization.
- Derived weight and cost calculation.
- UTC ImportDate normalization.
- Supported Condition aliases.
- Initial workflow state.
- Duplicate-code rejection without persistence.
- Creation response behavior.
- Avoidance of unnecessary complete crab dataset queries.

### 20.3 Enhanced Existing HTTP Coverage

Existing CrabLotPermissionTests coverage was extended to verify:

- Authorized single-area creation.
- Authorized multi-area creation.
- Required area associations.
- Pending initial workflow status.
- Null StockedAt and ClosedAt.
- Zero registered crabs.
- Empty area identifier rejection.
- Missing area rejection.
- Unauthorized area rejection.
- Cross-owner creation rejection.
- No mutation from rejected creation requests.

A dedicated inactive-area rejection test was not added during this checkpoint.

## 21. Final Verification Results

### 21.1 Release Build

Result: PASSED — developer reported.

### 21.2 Grouped Targeted Tests

Result: PASSED — developer reported.

The exact targeted test count was not supplied in the final verification transcript.

### 21.3 Final Full Regression

Configuration: Release.

| Metric                         |        Result |
| ------------------------------ | ------------: |
| Total Tests                    |          1193 |
| Executed Tests                 |          1188 |
| Passed Tests                   |          1188 |
| Failed Tests                   |             0 |
| Skipped Tests                  |             5 |
| Errors                         |             0 |
| Aborted                        |             0 |
| Timeout                        |             0 |
| New Executable Tests           |             2 |
| Executed Test Pass Rate        |          100% |
| Regression Wall-clock Duration | 11.73 seconds |
| Exit Code                      |             0 |
| Outcome                        |     Completed |

All executed tests passed.

The five skipped tests are not classified as passed or failed.

Final regression result:

PASSED WITH DEFERRED POSTGRESQL INTEGRATION VERIFICATION

## 22. Deferred PostgreSQL Integration Tests

The following tests were not executed during STEP 03:

1. Wf01StaffReassignmentPostgresTests.StaffReassignment_ValidRequest_PersistsAtomically

2. Wf01StaffReassignmentPostgresTests.StaffReassignment_PersistenceFailure_RollsBackAllChanges

3. Wf01StaffReassignmentPostgresTests.CoordinationLockLoss_RevokedStaffMustNotCommitStaleMutation

4. ScopedSensorHistoryPostgresTests.AuthenticatedIngestAndScopedHistoryUseMigratedPostgres

5. DatabaseBackupRecoveryPostgresTests.RealBackupRestorePreservesMigratedDataAndRejectsTruncatedArchive

The three WF-01 Staff Reassignment PostgreSQL tests require the isolated WF-01 PostgreSQL database.

The sensor history and backup recovery tests require their dedicated isolated PostgreSQL migration runner.

The three Staff Reassignment tests previously passed during STEP 01E, but were not newly executed in STEP 03.

No additional unrelated PostgreSQL regression run was required for this implementation checkpoint.

## 23. EF Model and Migration Verification

EF Core pending model change verification completed successfully.

Result:

```text
No changes have been made to the model since the last migration.
ExitCode: 0
```

The latest source-controlled migration remains:

20261130171925_AddEmployeeFarmAdministratorOwnership

STEP 03 introduced:

- No new migration.
- No migration removal.
- No ModelSnapshot modification.
- No database schema update.
- No migration history modification.
- No automatic legacy data backfill.

The migration inventory was inspected using the no-connect option.

The supplementary PostgreSQL query verified the physical LotCode index only.

Complete live migration-history reconciliation remains outside the verified scope of STEP 03.

## 24. Changed Files

### Production Files

- src/CrabSenseBE.Application/Services/FarmLotService.cs
- src/CrabSenseBE.Infrastructure/Repositories/UnitOfWork.cs

### Test Files

- tests/CrabSenseBE.UnitTests/Application/FarmLotServiceTests.cs
- tests/CrabSenseBE.UnitTests/Api/CrabLotPermissionTests.cs

### Documentation

- docs/workflows/WF-01/STEP-03-Crab-Lot-Creation-Validation.md

### Reviewed Implementation Diff

| Metric                                 | Result |
| -------------------------------------- | -----: |
| Modified implementation and test files |      4 |
| Insertions                             |    800 |
| Deletions                              |     50 |
| New executable tests                   |      2 |

The diff statistics above describe the reviewed implementation before documentation staging.

## 25. Preserved Components

The following components were not intentionally changed during STEP 03:

- CrabLot entity
- CrabLotArea entity
- CrabLotStatuses
- CrabLotWorkflowRules
- FarmOwnershipGuard
- FarmAreaScope
- AuthorizationCoordinationMiddleware
- AuthorizationTransactionInterceptor
- Existing controller routes
- Existing request and response DTO structures
- AppDbContext entity mappings
- AppDbContextModelSnapshot
- Existing migrations

The ownership and workflow foundations established in previous steps remain applicable.

## 26. Known Limitations and Release Blockers

STEP 03 is an implementation checkpoint, not a production release approval.

The following items remain outstanding:

- Dedicated PostgreSQL concurrent Crab Lot creation verification.
- Runtime verification of LotCode unique-violation classification.
- Real PostgreSQL rollback verification for Crab Lot creation.
- Farm Manager authorization revocation and coordination lock-loss protection.
- Complete live database migration-history reconciliation.
- Dedicated inactive farming area rejection coverage.
- Frontend runtime compatibility verification.
- Business compatibility review of strict condition and numeric validation.
- Full inspection and stocking authorization enforcement.
- Legacy registration eligibility restrictions deferred to subsequent WF-01 steps.

The serializable transaction boundary and verified unique index do not independently establish protection against every concurrent authorization change.

In particular, STEP 01E Staff authorization verification must not be interpreted as proof of equivalent Farm Manager commit-boundary protection.

The explicitly enabled legacy unscoped test path must remain disabled in production.

Previously established transitional registration behavior remains applicable until the dedicated stocking eligibility implementation.

No destructive database changes or synthetic inspection approvals may be introduced to address these outstanding workflow dependencies.

## 27. Verification Evidence

The following local verification artifacts were reviewed:

- STEP-03A-Source-Audit.txt
- STEP-03D-Final-Verification.txt
- STEP-03D-Final-Changes.diff
- STEP-03D-Index-Verification.txt
- PostgreSQL read-only physical index query results

The final regression report was generated at:

D:\Crab\STEP-03D-TestResults\STEP-03D-FinalRegression.trx

Raw source exports, local verification reports, and test result artifacts should remain outside the repository unless explicitly required.

The verification results are based on developer-reported command execution, supplied source diffs, and supplied database metadata results.

## 28. Acceptance Summary

| Acceptance Criterion                      | Status                      |
| ----------------------------------------- | --------------------------- |
| Controlled Crab Lot Creation              | Implemented                 |
| Farm Manager Role Enforcement             | Implemented                 |
| Multi-Area Authorization                  | Implemented                 |
| Active Area Validation                    | Implemented                 |
| Required Area Association Protection      | Implemented                 |
| Inbound Data Validation                   | Implemented                 |
| Numeric and Timestamp Normalization       | Implemented                 |
| Initial Workflow State Protection         | Implemented                 |
| Serializable Creation Operation           | Implemented                 |
| LotCode Conflict Handling                 | Implemented                 |
| Physical LotCode Index Verification       | Passed                      |
| API Structural Compatibility              | Preserved                   |
| Release Build                             | Passed                      |
| Grouped Targeted Tests                    | Passed                      |
| Final Full Regression                     | Passed                      |
| EF Model Verification                     | Passed                      |
| Migration Inventory                       | Passed                      |
| Git Diff Verification                     | Passed                      |
| Dedicated PostgreSQL Creation Integration | Deferred                    |
| Farm Manager Lock-loss Verification       | Outstanding Release Blocker |
| Frontend Runtime Verification             | Deferred                    |
| Production Readiness                      | Not Ready                   |

## 29. Repository Finalization

Target branch:

feat/crab-lot-creation-validation

Commit message:

```text
feat(workflow): enforce crab lot creation and validation
```

The implementation files and STEP 03 documentation must be committed together.

No unrelated files, generated reports, test output, or migration artifacts should be included.

Commit and push verification remain the final repository operations for this checkpoint.

## 30. Next Step

STEP 04 — Farm Manager Crab Lot Inspection

STEP 04 must build upon the controlled Pending Crab Lot creation established in STEP 03.

The next implementation must review and establish the Farm Manager inspection workflow, authorized inspection operations, inspection evidence, and the applicable workflow transition requirements.

The existing Condition field must not be treated as an accepted inspection report.

The implementation must preserve:

- Farm Administrator ownership boundaries.
- Full multi-area management authorization.
- Initial Pending workflow status.
- Independent StockedAt and ClosedAt semantics.
- Existing transaction protection.
- The canonical workflow transition rules.
- Existing historical data and migration integrity.

Previously created database-only WF-01 migration artifacts must be reviewed and reconciled before introducing or reusing inspection-related migrations.

Fast Implementation Mode and Risk-Based Testing remain the preferred implementation strategy.

## 31. Final Conclusion

STEP 03 has satisfied its controlled Crab Lot creation implementation objectives and executed regression verification requirements.

All 1188 executed tests passed, with zero failures and five deferred PostgreSQL integration tests.

The EF model remains consistent with the latest source-controlled migration.

The physical PostgreSQL LotCode unique index was verified and matches the implemented conflict detection name.

No new migration or database update was required.

STEP 03 may proceed to repository finalization as an implementation checkpoint, subject to the documented runtime verification limitations and production release blockers.

## Phase 2 implementation checkpoint

Create still produces a Pending lot without inspection or stocking. The server sets the creation timestamp in UTC. Transportation is stored in nullable dedicated fields; existing Notes are preserved. Create validates decimal precision and notes length. The 150–200 g reference remains a non-blocking warning.

Multi-area links and capacity checks do not yet provide multi-area execution. The current stocking assignment assumes a single execution area. Temporary image upload and idempotent creation remain outstanding. Do not release the complete Phase 2 workflow until these paths and PostgreSQL integration tests are verified.

Migration AddCrabLotTransportation adds two nullable columns. Its Down operation drops those columns and loses new transportation values. No database migration has been applied as part of this checkpoint.

## Phase 2B implementation checkpoint

Create now requires an idempotency key and 1–10 verified temporary image identifiers on the HTTP endpoint. The server generates the lot code and timestamp. The receipt is stored with the create transaction. Temporary images are scoped to the uploader and farm and become lot associations on successful creation. Expired images are cleaned up separately from the database transaction.

The default temporary image lifetime is 24 hours, configurable through CRABSENSE_LOT_IMAGE_TTL_HOURS (1–168). JPEG, PNG, GIF and WebP are decoded with resource limits. HEIC/HEIF currently have signature validation only and require a portable decoder decision.

Multi-area execution remains incomplete. Capacity allocation currently requires one selected area to accommodate the whole lot, because stocking assignments remain unique per lot. Do not treat multiple selected areas as independent stocking tasks. The Phase 2B report records outstanding verification and migration limitations.
### Phase 2B continuation

Windows Desktop saves the create request key and payload in a per-user DPAPI-protected journal before sending. When the result is uncertain, reopening the form offers replay with the same key. The journal does not contain an authentication token. Replay still requires a valid signed-in session and authorization. The local inbound storage implementation attempts to remove partial files after failed writes. Multi-area execution and area-level release remain outstanding.

### Phase 2D — Phân bổ nhiều khu
D01, MA01–MA03, MA04. BR-03-01 đến BR-03-14 tiếp tục áp dụng. CreateLotCoreAsync kiểm tra quyền, sức chứa và lưu một lô cùng các CrabLotArea.PlannedQuantity trong transaction serializable. AllocateMultiArea tạo phương án mặc định, ValidatePlan kiểm tra phương án nhập. PUT /api/crab-lots/{id}/area-plan kiểm tra phiên bản và lượng đã đăng ký trước khi cập nhật. Desktop dùng capacity panel và cho chỉnh phân bổ. Sức chứa được kiểm tra lại lúc lưu. Bằng chứng PG04, PG05, PG07 trong phase2d-report.md.

### Phase 2E — Xác minh hiện hành
Các nhận định về giới hạn một khu trong các checkpoint cũ đã được thay thế bởi
kế hoạch nhiều khu ở Phase 2D. Ảnh tạm được tiêu thụ cùng transaction tạo lô;
retry cùng khóa và payload trả receipt cũ. HEIC/HEIF mới kiểm tra signature,
chưa giải mã nội dung. Cảnh báo 150–200 g/con không chặn lưu, giới hạn kỹ thuật
5.000 g/con giữ nguyên.
