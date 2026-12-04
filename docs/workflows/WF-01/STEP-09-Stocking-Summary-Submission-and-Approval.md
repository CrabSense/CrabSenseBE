# WF-01 STEP 09 — Stocking Summary Submission and Approval

## 1. Implementation status

Local implementation and verification are complete.

Remote CI execution and merge readiness remain pending.

Implementation baseline:

048f43cd0154a9ed76a640f89c8060dfa46acaa8

Implementation branch:

feat/stocking-summary-approval-workflow-v1

## 2. Implemented capabilities

- Canonical working summary submission.
- Responsible Manager approval and rejection.
- Immutable rejected summary history.
- Sequential revision generation after rejection.
- Registration correction lifecycle restrictions.
- Scoped current-summary and history reads.
- Independent lot closure protection.
- Optimistic concurrency and atomic workflow mutations.
- Operation audit metadata.
- PostgreSQL CI acceptance compatibility.

See [STEP 09A Architecture](STEP-09A-Stocking-Summary-Approval-Architecture.md)
for workflow rules and authorization boundaries.

## 3. API integration

Base route: `/api/crab-lots/{id}`

### New endpoints

| Method | Relative route | Required role or scope |
|---|---|---|
| POST | `/stocking/summary/{summaryId}/submit` | Assigned Farm Staff |
| POST | `/stocking/summary/{summaryId}/approve` | Responsible Farm Manager |
| POST | `/stocking/summary/{summaryId}/reject` | Responsible Farm Manager |
| GET | `/stocking/summary/history` | Authorized Farm Portal reader |

Role checks do not replace persisted actor, ownership, execution
assignment, and area-scope validation.

### Mutation request requirements

All three summary workflow mutations require:

- ExpectedLotVersion
- ExpectedAssignmentVersion
- ExpectedSummaryVersion

Approval supports optional ReviewNotes.

Rejection requires RejectionReason.

Review notes and rejection reasons have a maximum length of
2,000 characters. Rejection reasons must not be blank.

Server-side processing validates request identifiers and expected
versions before applying the workflow transition.

### Response behavior

Workflow mutation responses include summary identity, revision,
workflow states, submission and review metadata, lifecycle timestamps,
and concurrency versions.

Relevant error outcomes include:

- 400: Invalid request or required metadata.
- 401: Missing or inactive authenticated actor.
- 403: Unauthorized role, ownership, assignment, or scope.
- 404: Requested resource not found.
- 409: Invalid workflow state, stale versions, inconsistent canonical
  references, or conflicting operations.

Existing summary generation, correction, current-summary retrieval,
and lot closure endpoints remain available subject to their
applicable lifecycle restrictions.

## 4. Application and domain implementation

The implementation separates summary submission and review
operations from generation, correction, and read operations.

A shared revision resolver validates canonical summary identity,
revision sequencing, historical state, and working revision
availability.

A dedicated review authorization guard enforces responsible Manager
review authority.

Request validation is separated from mutation execution.

Domain transitions enforce summary and stocking-assignment lifecycle
rules and checked concurrency-version advancement.

Approval and rejection preserve historical generation and submission
metadata.

Current-summary reads distinguish working, pending, approved, and
rejected historical information without treating terminal approval
as a new editable draft.

## 5. Persistence compatibility

No new migration was generated for STEP 09.

The existing migration inventory contains 125 migrations.

Latest existing migration:

20261204073604_ReconcileCrabLotStockingSummarySchema

Existing summary persistence structures, constraints, and canonical
unique indexes are reused.

Canonical summary indexes:

- IX_CrabLotStockingSummaries_CrabLotId_FarmingAreaId_Revision
- UX_CrabLotStockingSummaries_WorkingAssignment

The working-assignment index applies to records whose SubmittedAt
is null.

Local isolated PostgreSQL verification used PostgreSQL 17.10.

Recorded verification results:

| Check | Result |
|---|---|
| Exact migration identities | 125/125 |
| Persisted invariant checks | 13/13 passed |
| Catalog inventory checks | 10/10 passed |
| Closed canonical lots without approved summary | 0 |
| Required summary unique indexes | 2/2 captured |
| Invalid indexes | 0 |
| Unvalidated constraints | 0 |

The persisted workflow audit was captured before the final CT08
regression execution. It is historical verification evidence,
not a newly executed database audit.

## 6. Permanent critical tests

Five new PostgreSQL critical tests were introduced.

| Test | Coverage |
|---|---|
| CT09_01 | Atomic canonical summary submission |
| CT09_02 | Responsible Manager review authorization |
| CT09_03 | Rejection history and subsequent resubmission |
| CT09_04 | Approved history and independent closure |
| CT09_05 | Concurrent review and persistence rollback |

All five existing CT08 tests remain present and passed their
backward-compatibility regression execution.

The permanent STEP 09 test budget is satisfied.

## 7. Regression results

| Verification | Result |
|---|---|
| Final solution build | Passed |
| Corrected test project build | Passed |
| Original non-PostgreSQL regression | 1336 passed, 10 failed |
| Targeted closure retest | 10/10 passed |
| Combined non-PostgreSQL coverage | 1346/1346 passed |
| Existing CT08 PostgreSQL coverage | 5/5 passed |
| New CT09 PostgreSQL coverage | 5/5 passed |
| Combined verified successful cases | 1356 |
| Unresolved failures | 0 |
| Skipped cases within verified scopes | 0 |

The ten original non-PostgreSQL failures were caused by missing
summary repository configuration in two existing legacy closure
fixtures.

The fixture correction added the missing dependency without
modifying production closure guards or weakening existing assertions.

The final results combine separate executions. The entire test
suite was not rerun after the fixture-only correction.

## 8. PostgreSQL CI compatibility

The existing PostgreSQL integration runner is retained.

Its strict summary test acceptance contract now requires:

- Exactly ten discovered result identities.
- Exactly ten executed and passed tests.
- Zero failed and zero non-executed tests.
- Each expected CT08 and CT09 identity exactly once with Passed outcome.

The existing class-level test filter remains unchanged.

The existing WF08 success marker is preserved. Additional WF09
and combined success markers have been introduced.

Database isolation guards, migration validation, and deployment
workflow definitions remain preserved.

PowerShell syntax verification passed locally.

Remote CI runtime execution is pending.

## 9. Local evidence and source integrity

Final local verification established:

- 24/24 pinned implementation and test source hashes.
- 9/9 pinned readiness artifacts.
- 5/5 Debug assembly hashes.
- Targeted retest TRX integrity.
- Exact reconciliation of the ten original failed test identities.
- Clean Git whitespace verification.

Final local readiness report SHA256:

5AA187369A967FD464344D2F95637459DBC76E54EECAE057EDBD3246D9BE6DC2

The local implementation inventory before documentation contains:

- 20 production source files.
- 3 test source files.
- 1 PostgreSQL CI runner file.
- 0 new migration files.

Raw local evidence, database credentials, and machine-specific
connection information are not included in repository documentation.

## 10. Remaining verification limitations

- Remote PostgreSQL 18 CI runtime has not yet been verified.
- Other PostgreSQL integration classes were not reexecuted locally
  during final STEP 09 regression.
- STEP 09-specific mid-transaction authorization revocation was
  not independently runtime-tested.
- Historical production data compatibility remains unverified.
- The historical full idempotent fresh-initialization defect remains
  unresolved. Local initialization used a bounded recovery procedure.
- Local and CI EF tooling versions differ.
- Combined regression evidence is not a single full-suite execution.

No shared database migration or production deployment was performed
as part of local STEP 09 verification.

## 11. Integration acceptance

Before merge:

1. Complete documentation and final source audit.
2. Stage only the reviewed implementation and documentation files.
3. Commit and push the feature branch.
4. Verify the actual remote CI results.
5. Resolve any CI failure before merging.

Local readiness must not be interpreted as production deployment
approval or completed remote CI verification.


---

## Post-Integration Verification and Readiness

### Integration Baseline

- Reviewed remote main: `8e7224cb130acaf4180136a2cbe3329e44d66fb9`.
- Controlled integration commit: `0e884f74ec90babd17fa8e0b9de5721206b81976`.
- The integration preserved the approved STEP 09 business rules.
- No additional STEP 09 migration was introduced.

### Inherited EF Model Compatibility Correction

The incoming migration `20261204140000_AddMoltingServiceSettings`
defines an application-assigned integer primary key.

The runtime EF model initially inferred an identity-generation strategy
that differed from the existing migration and model snapshot.

The compatibility correction explicitly configures
`MoltingServiceSetting.Id` with `ValueGeneratedNever()`.

The inherited migration and EF model snapshot remain unchanged.
The corrected model has no pending migration changes.

### Integrated PostgreSQL Verification

| Verification | Result |
|---|---|
| PostgreSQL runtime version | 17.10 |
| Previous migration inventory | 125 |
| Integrated migration inventory | 126 |
| Bounded migration upgrade | PASS |
| EF model snapshot parity | PASS |
| Deployment migration guard | PASS |
| Molting settings column definitions | 5/5 PASS |
| Application-assigned primary key | VERIFIED |
| Existing WF-01 schema entries | 240/240 preserved |
| Existing WF-01 data fingerprints | 7/7 preserved |
| Idempotent migration replay | PASS |

The database fingerprints cover seven reviewed WF-01 tables.
They were captured and compared during migration verification,
before subsequent runtime regression tests created additional fixtures.

No shared or production database was updated.

### Integrated Targeted Regression

| Test scope | Passed |
|---|---:|
| STEP 08 PostgreSQL critical tests | 5 |
| STEP 09 PostgreSQL critical tests | 5 |
| Crab lot closure snapshot tests | 7 |
| Crab lot permission tests | 3 |
| Molting detection client tests | 14 |
| Rail AI queue molting tests | 2 |
| AI operations molting alert tests | 2 |
| Total | 38 |

- Non-PostgreSQL execution: 28/28 passed.
- PostgreSQL execution: 10/10 passed.
- Failed tests: 0.
- Skipped tests: 0.
- Applied migration identities before and after PostgreSQL tests: 126/126.
- Additional permanent tests during integration: 0.
- Total new permanent STEP 09 critical tests: 5.

These results represent two separate executions on the corrected
integrated assemblies. Earlier verification of 1,356 tests belongs
to the pre-integration baseline and is not combined with these
results as a unique test count.

### Semantic Compatibility

Stocking summaries preserve canonical initial registration data.
Operational molting updates do not directly modify the initial
registration fingerprint.

Approval revalidates canonical registration data.
Completed stocking and independent lot closure remain separate
business operations.

### Open Risks and Verification Limitations

- The inherited Rail AI implementation contains an explicit crab-ID
  lookup path without the same current-box and eligible-status
  conditions used by its alternative lookup path. Stale media may
  therefore cause an inappropriate operational state update.
  This risk remains open and requires review by the AI module owner.
- Dedicated simultaneous AI mutation and summary approval coverage
  was not added during this integration.
- PostgreSQL CRUD of the inherited molting settings store was not
  directly exercised by the targeted regression.
- The inherited singleton settings behavior is managed by the
  application; this compatibility correction does not introduce
  a database-enforced singleton constraint.
- PostgreSQL 18 CI execution and the complete deployment migration
  bundle remain pending remote verification.
- Existing historical migration initialization limitations remain
  outside the scope of this compatibility correction.

### Local Readiness Decision

The corrected integrated build, bounded migration upgrade,
model parity, semantic source review, and targeted regression
satisfy the local STEP 09 verification scope.

This decision does not certify the unresolved inherited AI risk,
production data compatibility, remote CI, or production deployment.
Remote CI and explicit review of outstanding release risks remain
required before final merge acceptance.
