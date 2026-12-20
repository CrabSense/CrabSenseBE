# WF-01 STEP 09A — Stocking Summary Approval Architecture

## 1. Purpose

STEP 09 completes the canonical inbound stocking workflow through
summary submission, responsible Manager review, revision history,
and independent lot closure eligibility.

This document describes the implemented architecture and approved
workflow boundaries.

## 2. Actors and authorization

| Actor | Allowed operations |
|---|---|
| Assigned Farm Staff | Generate or regenerate a working draft, perform eligible registration corrections, and submit the summary |
| Responsible Farm Manager | Read scoped summaries and approve or reject the pending submission |
| Authorized Farm Administrator | Read summaries within the permitted ownership and area scope |
| Other actors | Denied when the required role, ownership, assignment, or scope is missing |

Submission requires active authorized Staff assigned to the canonical
stocking workflow. All required area assignments must be complete.

Approval and rejection require the active responsible Manager.
General area membership does not grant review authority.

Farm Administrators cannot substitute for the responsible Manager
when reviewing a submission.

Inactive actors cannot perform protected operations.
Staff inactivity after submission does not independently prevent
an otherwise authorized responsible Manager from reviewing it.

Authority is not automatically transferred to another Manager.

## 3. Canonical workflow states

| Operation | Lot status | Assignment status | Summary status |
|---|---|---|---|
| Working draft | Allocating | InProgress | Draft |
| Submit | PendingApproval | SummarySubmitted | Submitted |
| Approve | Completed | Completed | Approved |
| Reject | Allocating | InProgress | Rejected |
| Generate next revision | Allocating | InProgress | Draft |
| Close approved canonical lot | Completed | Completed | Approved |

Lot closure populates ClosedAt independently of stocking completion.

StockedAt remains the actual stocking start timestamp and is not
replaced by the summary submission or approval timestamp.

## 4. Submission rules

Submission requires:

- A canonical open stocking workflow.
- The assigned active Staff.
- A valid working summary revision.
- An accepted canonical inspection.
- Actual registration completion against the canonical target.
- Valid summary structure, source data, and fingerprint.
- Matching expected lot, assignment, and summary concurrency versions.
- No competing pending or approved summary.

Submission records server-generated actor and timestamp metadata.

The lot, area assignments, summary, concurrency versions, and operation
audit are persisted atomically through the existing mutation boundary.

Repeated or stale submission attempts are rejected as conflicts.

## 5. Approval rules

Approval is permitted only for the canonical pending submission
and its responsible active Manager.

The submitted summary is revalidated against canonical source data
and snapshot integrity before approval.

Approval transitions the lot and assignment to Completed and the
summary to Approved.

Approval does not close the farming lifecycle.

Historical generation and submission metadata remain preserved.
The approval decision records its own actor, timestamp, and notes.

## 6. Rejection rules

Rejection requires the responsible active Manager, matching workflow
state, exact summary identity, and expected concurrency versions.

A nonblank rejection reason is required.

Rejection does not require a valid or fresh snapshot payload when
the canonical authorization and workflow metadata remain valid.

The rejected revision becomes immutable history.

The lot returns to Allocating and the assignment to InProgress,
allowing eligible correction and generation of a later revision.

## 7. Revision lifecycle

Summary revisions are scoped to the canonical lot and execution area.

Revisions are sequential and historical rejected revisions retain
their original identities and submission metadata.

The working-draft identity is reused during eligible regeneration.
A later revision after rejection receives a new summary identity.

Correction is optional after rejection. A valid next revision may
be generated without forcing an unnecessary registration correction.

Submitted and approved summaries cannot be regenerated or corrected
through the working-draft workflow.

Terminal review decisions are not reset to Draft.

## 8. Concurrency and transaction boundaries

Mutating operations require expected concurrency versions.

Version advancement is checked before committing mutations.

The existing serializable UnitOfWork mutation boundary is reused.

The implementation does not introduce nested transactions,
automatic retries, or duplicate idempotent review behavior.

Authorization coordination, persisted account validation, and
operation auditing reuse existing project infrastructure.

Rollback and concurrency-conflict behavior are covered by targeted
PostgreSQL tests.

STEP 09-specific mid-transaction authorization revocation has not
been independently runtime-tested.

## 9. Independent closure

A canonical lot requires completed stocking and an approved summary
before closure is permitted.

The historical approval decision is authoritative for closure.
Subsequent operational changes do not require the original stocking
snapshot to remain fresh.

Existing closure requirements, including actual stocking start,
harvest reservation checks, disposition requirements, and closure
snapshot preservation, remain applicable.

Legacy lots without canonical inspection, stocking assignments,
or inconsistent summary records retain existing closure behavior.

A legacy lot with summary records lacking canonical provenance
must not bypass the closure invariant.

## 10. Architectural constraints

- Reuse existing summary entities and persistence structures.
- Preserve existing API compatibility where applicable.
- Keep historical revisions immutable.
- Fail closed for inconsistent canonical workflow state.
- Preserve migration and deployment safeguards.
- Limit new permanent critical tests to five.
- Do not introduce a new STEP 09 migration.

### Phase 2D — Duyệt và sức chứa
MA07, MA08. Duyệt kiểm tra lại snapshot và tất cả phân công trong transaction. Hộp dự kiến chỉ thành hộp đang sử dụng khi duyệt. Lô hoàn tất không còn được tính vào phần giữ chỗ; hộp đã sử dụng vẫn được tính là không khả dụng. Nếu số lượng được chấp nhận thay đổi, điều chỉnh kế hoạch hợp lệ trước khi giao hoặc gửi tổng kết. Xem CrabLotStockingService.Review và phase2d-report.md về giới hạn kiểm thử đồng thời.

### Phase 2E — Đóng lô nhiều khu
Sau khi tổng kết cấp lô được duyệt, đóng lô vẫn là thao tác độc lập. Với nhiều
assignment, dịch vụ kiểm tra từng khu đã hoàn thành, mục tiêu khớp kế hoạch và
tổng lượng kiểm tra, thời điểm bắt đầu sớm nhất khớp StockedAt, và tổng kết
đã duyệt có nguồn canonical. Hộp đã sử dụng được bảo toàn. Sức chứa được tính
động; điều chỉnh kế hoạch hợp lệ có thể trả phần giữ dư, trong khi hoàn tất
một khu không tự giảm mục tiêu hay giải phóng hộp đang sử dụng. WF-01 chưa
quy định kết thúc sớm một khu với số lượng thiếu.
