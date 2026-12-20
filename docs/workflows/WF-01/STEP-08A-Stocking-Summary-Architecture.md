
# WF-01 — STEP 08A: Stocking Summary Architecture

## 1. Purpose

STEP 08 introduces canonical stocking summary generation,
staff review, controlled registration correction, and
summary validity verification.

The implementation establishes a trustworthy registration
snapshot before the subsequent manager submission and
approval workflow implemented in STEP 09.

## 2. Scope

### Included

- Canonical stocking summary generation.
- Staff review of registered crab information.
- Controlled correction of initial registration data.
- Summary fingerprint generation.
- Explicit summary invalidation.
- Dynamic staleness and integrity verification.
- Role-based and assignment-scoped authorization.
- Submission readiness validation foundation.
- PostgreSQL persistence and schema reconciliation.
- CI integration and deployment migration compatibility.

### Excluded

- Stocking summary submission.
- Manager approval and rejection.
- Summary resubmission.
- Final stocking completion.
- Crab lot closure.
- Production database deployment.

These operations remain outside the STEP 08 boundary.

## 3. Approved Business Rules

### BR-08-01 — Canonical Summary Eligibility

A stocking summary may be generated only when:

- The crab lot is in Allocating status.
- All required area assignments have reached their canonical registration target.
- The accepted inspection result is Good.
- Stocking has actually started.
- The lot remains open.
- The canonical registration target has been reached.
- Required registration provenance is available.

Summary generation must not complete the stocking
assignment or crab lot.

### BR-08-02 — Authorization

Only the currently authorized assigned Farm Staff may
generate or regenerate the working summary and correct
registration data.

The responsible Farm Manager and owning Farm Administrator
may retrieve the summary within their authorized scope.

Unassigned staff, unrelated managers, unrelated farm
administrators, and unauthorized system actors must not
access or mutate the workflow.

### BR-08-03 — Backend-Owned Summary

The backend is the authoritative source of summary data.

Clients must not provide authoritative registration
counts, aggregate measurements, snapshot contents,
source fingerprints, or workflow identities.

Client requests may provide supported notes and
optimistic concurrency versions.

### BR-08-04 — Canonical Registration Snapshot

The summary must be derived from persisted initial
registration information.

The canonical source includes:

- Crab lot identity.
- Stocking assignment identity.
- Accepted inspection identity.
- Responsible manager identity.
- Assigned staff identity.
- Execution area identity.
- Actual live registration target.
- Crab registration identities.
- Original registration measurements.
- Original box allocation information.
- Supported registration metadata.

Current crab measurements and subsequent operational
changes must not silently replace initial registration
information.

### BR-08-05 — Workflow State Preservation

Summary generation, regeneration, retrieval, and
registration correction must not advance the stocking
workflow to submission or completion.

StockedAt and ClosedAt must retain their established
business meanings.

### BR-08-06 — Controlled Registration Correction

Authorized staff may correct supported initial
registration measurements and metadata.

Correction must preserve immutable registration
identities, including crab identity, crab code,
QR identity, lot identity, original registration
ownership, and registration timestamps.

Correction requests require a reason and appropriate
optimistic concurrency information.

### BR-08-07 — Physical Allocation Protection

Registration correction must not act as a crab transfer,
allocation replacement, registration deletion, or
physical relocation operation.

Physical relocation remains the responsibility of the
existing operational transfer workflow.

### BR-08-08 — Lifecycle-Aware Correction

Correction eligibility must consider the current crab
lifecycle and persisted operational history.

Corrections must not rewrite incompatible downstream
operational data.

Terminal lifecycle states and unsupported historical
conditions must be rejected.

### BR-08-09 — Atomicity and Concurrency

Summary generation and effective registration correction
must be transactional.

The implementation must preserve authorization,
concurrency, persistence, and audit integrity.

Persistence failures must not leave partially applied
registration corrections or summary invalidation.

### BR-08-10 — Explicit Summary Invalidation

An effective registration correction invalidates the
existing working summary.

The previous snapshot must remain identifiable as stale
until explicit regeneration occurs.

A no-op correction must not invalidate a valid summary
or unnecessarily advance concurrency versions.

### BR-08-11 — Dynamic Source Verification

Summary validity must be verified against the canonical
persisted registration source.

The source fingerprint must not depend on unrelated
current operational measurements or general lot-version
changes.

Restoring a previously corrected value does not remove
explicit invalidation without regeneration.

### BR-08-12 — Schema Reuse and Compatibility

Existing stocking summary infrastructure must be reused
where compatible.

Historical registration provenance must not be fabricated.

Schema reconciliation must preserve compatible existing
objects and reject unsupported schema or data states.

Only one unsubmitted working summary is permitted for
each stocking assignment.

### BR-08-13 — STEP 09 Readiness Boundary

STEP 08 must expose reusable summary validity and
submission readiness mechanisms.

STEP 09 must reuse these mechanisms rather than introduce
an independent summary calculation or validity model.

No submission or manager approval transition is
implemented by STEP 08.

## 4. Architecture Decisions

### AD-08-01 — Existing Service Architecture

Extend the existing stocking service using focused
partial service implementations, DTOs, authorization
guards, source resolvers, and validity validators.

Do not create an independent stocking subsystem.

### AD-08-02 — Canonical Summary Entity

Reuse CrabLotStockingSummary as the canonical persisted
summary entity.

Do not introduce a parallel V2 summary table.

### AD-08-03 — Generation and Submission Separation

Generation metadata is independent of submission metadata.

GeneratedByUserId and GeneratedAt describe generation.

SubmittedByUserId and SubmittedAt remain nullable until
a valid submission operation occurs.

### AD-08-04 — Working Summary Identity

Associate each summary with its canonical stocking
assignment.

Enforce one unsubmitted working summary per assignment
through a filtered unique index.

Retain the existing lot, area, and revision uniqueness
contract.

### AD-08-05 — Initial Registration Provenance

Persist canonical initial registration provenance,
including references to the original measurement and
allocation records.

Historical registration records without sufficient
provenance must remain distinguishable.

Do not manufacture historical provenance.

### AD-08-06 — Correction Audit Reuse

Reuse existing correction and operation logging
infrastructure.

Effective corrections must remain auditable.

### AD-08-07 — Deterministic Source Fingerprint

Use a canonical serialization format and SHA-256.

Fingerprint values are represented as lowercase
hexadecimal strings.

Canonical ordering and normalized numeric representation
must prevent irrelevant serialization differences from
changing the source fingerprint.

### AD-08-08 — Explicit and Dynamic Validity

Combine explicit invalidation with dynamic source and
snapshot integrity validation.

Regeneration clears invalidation only after successful
canonical source reconstruction.

### AD-08-09 — Transaction and Authorization Protection

Use existing authorization and persistence coordination
mechanisms.

Preserve transactional consistency and optimistic
concurrency protection.

Do not introduce nested transaction ownership or unsafe
automatic mutation retries.

### AD-08-10 — Reconciliation Migration

Implement a controlled forward-only reconciliation
migration.

Verify fresh and compatible database states.

Reject incompatible schema or unsupported historical
provenance without leaving partial migration changes.

## 5. Workflow State Boundaries

| Operation            | Crab Lot Status | Assignment Status |
| -------------------- | --------------- | ----------------- |
| Generate summary     | Allocating      | InProgress        |
| Regenerate summary   | Allocating      | InProgress        |
| Correct registration | Allocating      | InProgress        |
| Retrieve summary     | No transition   | No transition     |
| Validate readiness   | No transition   | No transition     |

The following transitions are reserved for STEP 09:

- Submission and review.
- Manager approval or rejection.
- Resubmission.
- Stocking completion.

Lot closure remains a separate business operation.

## 6. Verification Strategy

Use a maximum of five permanent WF08 critical tests.

Critical coverage includes:

1. Canonical generation and retrieval.
2. Authorization and ownership isolation.
3. Registration correction and invalidation.
4. Staleness and snapshot integrity.
5. Concurrency and atomic rollback.

Use isolated PostgreSQL environments for database
verification.

Do not apply migrations to shared environments without
separate authorization.

## 7. Architecture Status

Status: Implemented and locally verified.

Actual GitHub Actions execution and production deployment
remain independently controlled activities.

### Phase 2D — Tổng kết cấp lô
MA06, MA07. BR-08-01 đến BR-08-08 áp dụng cho tổng kết chung. CrabLotStockingSummarySourceResolver lấy dữ liệu từng phân công, kiểm tra đầy đủ và tổng hợp một lần. Snapshot giữ thông tin từng khu, phiên bản và lịch sử. Không gửi khi còn khu chưa hoàn thành. Dữ liệu cũ không được tự gán khu khi thiếu căn cứ. Bằng chứng trong phase2d-report.md và test Phase2D_AreasStartIndependently.
