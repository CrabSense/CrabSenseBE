
# WF-01 STEP 06A — Stocking Architecture and Business Rules

## 1. Status

- Status: Completed — Architecture and Audit
- Business Rules: Approved
- Implementation: Not Started
- Verification Date: 2026-12-02
- Shared Database Deployment: NO-GO

## 2. Repository Baseline

- Branch: feat/stocking-authorization-workflow-v1
- Baseline Commit: 76a5442f93b31cfa102235717c4bc1c3d7b31bd2
- STEP 05 Implementation Commit: 4919b43
- STEP 05 Merge Pull Request: #137
- Remote Main Divergence: 0 behind, 0 ahead
- Working Tree at Audit: Clean

STEP 06 inherits the merged STEP 05 delegated
Staff inspection workflow.

## 3. Objective

Establish stocking authorization following a valid
canonical accepted Good inspection.

The scope includes:

- Accepted inspection resolution.
- Stocking eligibility validation.
- Independent stocking assignment.
- Responsible Manager authorization.
- Assigned Staff eligibility.
- Registration target determination.
- Available box capacity validation.
- Stocking assignment reassignment.
- Authorized Start Stocking.
- Persistence and concurrency protection.

Crab registration, QR generation, physical box
allocation, stocking summary submission, and summary
approval remain outside STEP 06.

## 4. Approved Business Rules

### BR-06-01 — Canonical Accepted Good Inspection

Stocking requires exactly one canonical Completed
inspection assignment and its valid latest Accepted
report with Result Good.

The lot must be Allocating, open, unstocked, and
contain no previously registered crabs before
stocking assignment creation or Start Stocking.

Conflicting inspection histories must fail closed.

Both SelfInspection and StaffInspection are supported.

### BR-06-02 — Independent Stocking Assignment

Stocking responsibility is independent from inspection
responsibility.

The selected Stocking Staff may differ from the
historical inspector.

### BR-06-03 — Same Responsible Inspection Manager

The Responsible Stocking Manager must be the original
Responsible Inspection Manager.

The Manager must remain active, correctly owned,
and authorized over every area associated with the lot.

### BR-06-04 — One Assignment per Lot and Execution Area

A lot may have one canonical stocking assignment per planned area.
Each assignment has one active, authorized Staff member under the
responsible Manager. Different areas may have different Staff members.
The execution area must belong to the lot. Assignment authorization
does not expand general operational area permissions.

### BR-06-05 — Registration Target

TargetQuantity is the planned quantity for the assignment's area.
The sum of area targets must equal the accepted inspection's actual
live quantity before stocking. Reconcile the plan when the accepted
quantity differs from the original declaration. Preserve the declared
quantity and accepted report identity.

### BR-06-06 — Capacity Check Only

The execution area must have sufficient capacity for its target.
Lot creation reserves capacity per area. Assignment, start and
registration validate the applicable area and current capacity.
Reservation does not occupy physical boxes. Approval activates
the planned boxes and completed lots no longer reserve surplus.

### BR-06-07 — Authorized Start Stocking

Only the currently authorized assigned Staff may
start stocking.

Start Stocking transitions the selected assignment from Assigned
to InProgress using a server-generated UTC timestamp. Different
areas may start at different times. CrabLot.StockedAt retains the
first start time. The lot remains Allocating. Duplicate or stale
requests are rejected.

### BR-06-08 — Reassignment Before Start Only

Stocking reassignment is permitted only while
the selected assignment is Assigned and its stocking has
not started.

Reassignment preserves assignment identity,
accepted report identity, target quantity,
and Responsible Manager identity.

Employee reassignment must not automatically
transfer stocking responsibility.

### BR-06-09 — Persistence and Concurrency

Stocking mutations must participate in the existing
serializable UnitOfWork transaction boundary.

Current authorization must be validated within
the mutation transaction.

Effective mutations must advance the lot concurrency
version and applicable assignment concurrency version.

Persistence failures must propagate and trigger
transaction rollback.

### BR-06-10 — Schema Reconciliation and Reuse

Reuse the existing canonical PostgreSQL table:

    be."CrabLotStockingAssignments"

Do not introduce parallel stocking workflow tables.

Preserve historical migration records.

Any new reconciliation migration requires separate
review and approval.

## 5. Existing Database Schema

The following tables were confirmed:

- CrabLotInspections
- CrabLotInspectionAssignments
- CrabLotInspectionReports
- CrabLotStockingAssignments
- CrabLotStockingSummaries

Stocking table row counts at the audit checkpoint:

- CrabLotStockingAssignments: 0
- CrabLotStockingSummaries: 0

Existing historical stocking tables must be preserved.

## 6. Canonical Stocking Assignment Properties

- Id
- CrabLotId
- InspectionReportId
- FarmingAreaId
- AssignedByUserId
- AssignedStaffUserId
- TargetQuantity
- Status
- AssignedAt
- StartedAt
- Notes
- ConcurrencyVersion
- CreatedAt
- UpdatedAt

InspectionReportId references the canonical
CrabLotInspectionReports table.

AssignedByUserId identifies the Responsible Manager.

AssignedStaffUserId identifies the Stocking Staff.

Existing database property names are retained
to minimize schema changes.

## 7. Stocking Assignment Lifecycle

Supported persisted statuses:

- Assigned
- InProgress
- SummarySubmitted
- Completed

STEP 06 implements only:

    Assigned -> InProgress

Reassignment is restricted to Assigned.

SummarySubmitted and Completed are reserved for
subsequent workflow steps.

## 8. Existing Database Protections

Verified stocking assignment protections include:

- Primary key.
- Unique CrabLotId index.
- Five validated check constraints.
- Five foreign keys using ON DELETE RESTRICT.
- Manager and Staff status lookup indexes.
- FarmingAreaId index.
- InspectionReportId index.

Application validation remains necessary for
cross-entity business invariants.

## 9. Capacity Validation

Reuse the existing semantics of:

- CrabRegistrationRules.IsEmptyBox
- CrabRegistrationRules.HasOccupancyAsync
- CrabRegistrationRules.EnsureAvailableAsync

An available box must be empty and must not have:

- An active box allocation.
- An Alive crab.
- A Molting crab.
- A Quarantined crab.

Capacity must be restricted to the execution area.

Operational area and row eligibility must be
verified during STEP 06D.

FarmingRow.Capacity is a maximum physical box
capacity, not the number of available boxes.

No capacity reservation mechanism is introduced.

## 10. Migration Reconciliation

Historical stocking migrations exist in the
deployed database migration history.

The current source model does not contain the
stocking assignment implementation.

The selected strategy is forward reconciliation
with existing schema reuse.

The reconciliation must support both fresh database
creation and existing compatible stocking tables.

Do not delete historical migration records,
reset the database, or recreate compatible tables.

Final migration assembly and model snapshot
verification is deferred to STEP 06C.

## 11. Registration Compatibility

Preserve existing registration protection for
lots participating in canonical inspection.

STEP 06 must not enable legacy registration
bypasses.

Dedicated registration authorization and
physical allocation remain part of STEP 07.

## 12. Concurrency Finding

CrabLot.ConcurrencyVersion uses uint.

Inspection assignment and inspection report
concurrency versions use long.

Version overflow validation must use the
correct type-specific maximum.

Any correction must preserve existing
concurrency mapping and protection mechanisms.

## 13. Implementation Roadmap

- STEP 06B: Accepted Inspection Resolution
  and Stocking Eligibility.
- STEP 06C: Stocking Assignment Domain
  and Persistence.
- STEP 06D: Staff Authorization
  and Capacity Validation.
- STEP 06E: Assignment, Reassignment,
  and Start Stocking.
- STEP 06F: API Integration and Compatibility.
- STEP 06G: Critical Tests, Final Regression,
  EF Verification, Documentation, and Commit.

## 14. Verification Strategy

Fast Implementation Mode remains active.

Maximum new executable tests: 5.

Prefer grouped implementation and avoid
unnecessary intermediate test runs.

Full regression is required at the final checkpoint.

Mock-based verification must not be represented
as real PostgreSQL transaction verification.

## 15. Remaining Limitations

The following items require subsequent verification:

- Exact EF migration assembly inventory.
- Migration history reconciliation.
- Complete column length and mapping compatibility.
- Fresh PostgreSQL migration compatibility.
- Existing-schema migration compatibility.
- Real PostgreSQL transaction and concurrency behavior.
- Operational area and row capacity eligibility.

Previous shared database deployment restrictions
remain in effect.

## 16. STEP 06A Completion

Repository and source audits were completed.

All ten Business Rules were approved.

Existing stocking schema was inspected.

The canonical stocking architecture was established.

No production code was modified during STEP 06A.

No migration was created.

No database mutation was performed.

No new executable tests were introduced.


## Phase 2C – phạm vi hiện tại

Mô hình dữ liệu cho phép một lô có một nhiệm vụ trên mỗi khu thông qua
khóa duy nhất (CrabLotId, FarmingAreaId). Các lô cũ được giữ nguyên.
Số lượng nhiệm vụ phải khớp PlannedQuantity của khu khi có kế hoạch nhiều khu.
Không tạo thêm nhiệm vụ cho khu có phân bổ bằng 0.

Luồng tạo lô vẫn giới hạn một khu thực hiện. Chưa bật nhiều khu cho đến khi
luồng bắt đầu, tổng kết chung, duyệt và giải phóng được triển khai và kiểm thử.

### Phase 2D — Nhiệm vụ theo khu
MA01–MA05, BR-06-01 và các quy tắc phân quyền hiện hành. Mỗi phân công có khóa lô và khu, nhân viên và chỉ tiêu riêng. StartStocking cho phép các khu bắt đầu độc lập. CrabLotStockingAuthorizationGuard kiểm tra phạm vi khu. Desktop hiển thị nhiệm vụ và tiến độ theo khu. Xem Wf01StockingPostgresTests.Phase2D_AreasStartIndependently và phase2d-report.md.
