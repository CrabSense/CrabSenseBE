# WF-01 STEP 07A — Registration Architecture

## Status

- Business Rules: Approved
- Architecture Audit: Completed
- Implementation: Pending
- Shared Database Deployment: NO-GO

## Git Baseline

- Branch: feat/crab-registration-box-allocation-v1
- STEP 06 final commit:
  06354891254b702007ec013a44b969850856c36f
- STEP 07 baseline:
  472c8f11c072aeac69391cbd46199e79a76c3bfe
- Working tree at audit: Clean

## Approved Business Rules

### BR-07-01 — Canonical Active Stocking Authorization

Registration requires a canonical accepted Good inspection,
a canonical InProgress stocking assignment, and an open
crab lot in the Allocating state.

### BR-07-02 — Assigned Staff Exclusive Registration

Only the currently assigned and authorized Farm Staff
may register crabs under the canonical stocking assignment.

Current persisted account, ownership, membership, and
responsible Manager authorization must be validated.

### BR-07-03 — Execution Area Isolation

All initial crab allocations must belong to the execution
farming area recorded in the stocking assignment.

Declared lot areas must not expand Staff authorization.

### BR-07-04 — Actual Live Target Enforcement

The registration target is derived from the canonical
accepted inspection:

TargetQuantity = ActualQuantity - ActualDeadOnArrival

Registration must never exceed this target.

Registration progress must preserve previously registered
individuals independently from their current lifecycle status.

### BR-07-05 — Hybrid Registration

Single and batch registration are supported.

The maximum batch size is 80 individuals.

Batch registration must be atomic and all-or-nothing.

Existing required measurement validation must be preserved.

### BR-07-06 — Crab Identity and QR Uniqueness

Crab identifiers and QR identifiers must remain unique.

Existing identifier allocation and QR persistence mechanisms
must be reused where compatible.

Database uniqueness and concurrency protection must be verified.

### BR-07-07 — Physical Box Eligibility

Registration must validate operational area and row status,
empty box status, occupancy flags, active allocation history,
and conflicting current crab occupancy.

Eligibility must be revalidated during actual allocation.

### BR-07-08 — Hybrid Box Selection

Manual box selection and automatic box allocation are supported.

Both selection modes are restricted to the canonical stocking
execution area.

Duplicate target boxes and insufficient eligible capacity
must reject the entire registration request.

### BR-07-09 — Atomic Registration and Allocation

Crab creation, QR persistence, initial physical allocation,
initial histories, audit information, and applicable version
changes must execute inside one serializable transaction.

Partial persistence is prohibited.

### BR-07-10 — Concurrency and Database Integrity

Registration must reject stale concurrency versions.

Concurrent operations must not exceed the registration target,
create duplicate identifiers, or create conflicting occupancy.

Existing authorization coordination and commit protection
must remain effective.

### BR-07-11 — Registration Lifecycle Boundaries

Registration must not modify CrabLot.StockedAt or
CrabLot.ClosedAt.

Registration must preserve the Allocating lot status and
InProgress stocking assignment status.

Reaching the registration target does not automatically
submit a stocking summary or complete the workflow.

### BR-07-12 — Legacy Compatibility and Schema Reuse

Existing compatible entities, repositories, services,
constraints, and migration infrastructure must be reused.

Legacy registration paths must not bypass canonical
stocking authorization.

Historical applied migrations must not be modified.

## Architecture Decisions

Reuse the existing entities:

- CrabLot
- CrabLotStockingAssignment
- Crab
- Box
- FarmingArea
- FarmingRow
- CrabBoxAllocation
- QrCode
- CrabStatusHistory
- CrabWeightHistory
- OperationLog

Reuse the existing application components where compatible:

- CrabLotAcceptedInspectionResolver
- CrabLotStockingEligibilityGuard
- CrabLotStockingAuthorizationGuard
- CrabLotStockingReadAuthorizationGuard
- CrabLotStockingCapacityGuard
- CrabRegistrationRules
- CrabCodeAllocator

Preserve CrabLotRegistrationGuard as the legacy
registration security boundary.

Introduce dedicated active stocking authorization without
weakening existing pre-start stocking authorization.

Use IUnitOfWork.ExecuteSerializableAsync for effective
registration mutations.

## Legacy Entry Points

The following registration paths require compatibility review:

- FarmingService.CreateCrabAsync
- FarmingService.CreateCrabWithIdAsync
- FarmingService.CreateCrabsBulkAsync
- BoxDetailService.AddCrabAsync
- Offline synchronization registration paths

Canonical lots must remain protected from unauthorized
legacy registration.

## Migration and Database Assessment

The initial source audit detected 104 timestamp-named
migration source files.

The targeted source audit detected 126 migration classes,
including migration classes without timestamp-prefixed
filenames.

STEP 06 verified 123 EF migrations before the STEP 07
baseline incorporated additional main branch changes.

The exact EF-discovered migration count remains subject
to runtime verification.

The following must be verified before schema decisions:

- Crab Code uniqueness
- Crab QR uniqueness
- QR entity uniqueness
- Active box allocation integrity
- Active crab allocation integrity
- Crab and Box concurrency triggers
- EF model compatibility

No schema changes were performed during STEP 07A.

## Critical Test Budget

Maximum five new executable critical tests:

- CT-07-01: Canonical registration authorization
- CT-07-02: Successful registration and workflow integrity
- CT-07-03: Physical box eligibility and area isolation
- CT-07-04: PostgreSQL concurrent registration and allocation
- CT-07-05: PostgreSQL atomic rollback

Existing tests and assertions should be reused where possible.

Full regression is reserved for final verification.

## Implementation Roadmap

- STEP 07B: Canonical Active Stocking Authorization
- STEP 07C: Crab Registration Domain and Persistence
- STEP 07D: Physical Box Eligibility and Allocation
- STEP 07E: Atomic Registration Service
- STEP 07F: API Integration and Legacy Compatibility
- STEP 07G: Critical Tests, PostgreSQL Verification,
  Final Regression, Documentation and Commit

## Verification Limitations

STEP 07A performed source-level verification only.

No build, executable tests, database queries, migration
execution, or deployment were performed.

Exact EF migration reconciliation and runtime database
constraint verification remain pending in STEP 07C.

Shared Supabase deployment remains NO-GO.


## Phase 2C – liên kết đăng ký

Cua mới ghi InitialStockingAssignmentId để xác định nhiệm vụ và khu gốc.
Cột cho phép null để bảo toàn lịch sử chưa có liên kết đáng tin cậy.
Không tự gán khu cho dữ liệu cũ. Việc dùng dữ liệu cũ trong luồng nhiều khu
cần đối chiếu trước khi cho phép thao tác.

### Phase 2D — Đăng ký theo khu
MA02, MA03, MA05. Đăng ký mới gắn InitialStockingAssignmentId và kiểm tra hộp thuộc khu của phân công. Không tự gán bản ghi lịch sử thiếu căn cứ. Các giao dịch đăng ký tiếp tục kiểm tra phiên bản và sức chứa. Xem Wf01StockingPostgresTests.Phase2D_AreasStartIndependently và runner WF07.
