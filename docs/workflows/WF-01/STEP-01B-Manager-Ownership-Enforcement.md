# WF-01 — STEP 1B: Manager Ownership Enforcement

**Project:** CrabSenseBE  
**Date:** 2026-11-30  
**Branch:** `feat/wf01-stock-lot-workflow`  
**Starting baseline:** `0c2ec62`  
**Status:** Implementation checkpoint complete; release/integration verification pending.  
**Next:** STEP 1C — Staff Assignment and Reassignment.

## 1. Purpose and scope

Implement explicit Farm Administrator ownership for new Manager and Staff accounts, restrict account creation, enforce Manager Area assignments and employee role transitions, and introduce a reusable serializable transaction boundary. Do not remediate existing database records. This is a checkpoint within STEP 01, not completion of STEP 01 or WF-01.

## 2. Confirmed business rules

| ID | Rule |
|---|---|
| BR-01 | A Farm Manager belongs to exactly one Farm Administrator and may manage multiple Areas of that administrator. |
| BR-02 | A Crab Lot may span multiple Areas; preserve `CrabLotAreas`. |
| BR-03 | Staff reassignment is allowed; unfinished tasks are handled separately and old Area access must be revoked. Staff has exactly one Area and a responsible Manager assigned to that Area. |
| BR-04 | Set `StockedAt` when the assigned Staff actually starts stocking. |
| BR-05 | WF-01 completion and `ClosedAt` are independent operations. |
| BR-06 | System Administrator creates Farm Administrator without an Area; Farm Administrator signs in and creates own Areas. Only Farm Administrator creates Manager and Staff accounts. |
| BR-07 | Area ownership transfer is prohibited. |
| BR-08 | Employee ownership transfer is prohibited. |
| BR-09 | Employee creation requires immediate assignment. |
| BR-10 | All Areas of a multi-Area Crab Lot must belong to one Farm Administrator. |

Preserve existing System Administrator administrative permissions except explicit restrictions. Existing Manager/Staff role transitions remain available to authorized administrators; ownership must not change.

## 3. Implemented substeps

| Step | Result |
|---|---|
| 1B.1 | Added nullable `AppUser.OwningFarmAdministratorId` and `OwningFarmAdministrator`. |
| 1B.2 | Configured optional self-referencing FK, non-unique index and `DeleteBehavior.Restrict`. |
| 1B.3 | Added read-only `FarmOwnershipGuard`: active administrator, owned Areas, owned employee, valid responsible Manager. |
| 1B.4 | Updated registration role matrix, caller validation, immediate assignment and server-derived owner. Farm Admin is created without Areas. |
| 1B.5 | Enforced Manager ownership, existing/requested Area ownership, Staff dependency protection and active Lot coverage. |
| 1B.6 | Enforced Manager/Staff role transitions, consistent assignments, immutable Owner, existing token invalidation and audit. |
| 1B.7 | Added `IUnitOfWork.ExecuteSerializableAsync<TResult>` and relational transaction implementation; wrapped Register, Manager Area update, Role Change, SetActive and UpdateUser. No automatic retry. |
| 1B.8 | Reviewed supplied diff and guard, recorded reported regression baseline and deferred release-level checks to STEP 1D/1E. |

## 4. Changed source files

- `src/CrabSenseBE.Domain/Entities/AppUser.cs`
- `src/CrabSenseBE.Domain/Interfaces/IUnitOfWork.cs`
- `src/CrabSenseBE.Application/Common/FarmOwnershipGuard.cs` (new)
- `src/CrabSenseBE.Application/Services/AuthService.cs`
- `src/CrabSenseBE.Application/Services/UserAdminService.cs`
- `src/CrabSenseBE.Infrastructure/Persistence/AppDbContext.cs`
- `src/CrabSenseBE.Infrastructure/Repositories/UnitOfWork.cs`
- `tests/CrabSenseBE.UnitTests/Application/AuthServiceRegisterTests.cs`
- `tests/CrabSenseBE.UnitTests/Application/UserAdminServiceTests.cs`

Tracked diff: 8 files, 2,106 insertions, 188 deletions. New guard excluded from those counts. `git diff --check` produced no output according to the user. No migration or snapshot changes appeared in the reported status.

## 5. Verification evidence

User-reported local build succeeded in 16.7 seconds; regression test summary: 839 total, 837 succeeded, 0 failed, 2 skipped, duration 14.2 seconds. Configuration of this final reported run is not specified. Previous build/test confirmations are user-reported. Do not claim all 839 tests passed or that Debug and Release were separately verified from this summary.

Reviewed `WF01-Step1B-Changes.diff` and `FarmOwnershipGuard.cs`. The patch applied to the supplied STEP 00 archives after CRLF-to-LF normalization in an isolated review directory. This is a static source review, not an independently executed .NET build or PostgreSQL integration test. No normal-path blocker was identified within the reviewed changes. The complete live local repository was not independently audited.

## 6. Database compatibility and safety

Existing accounts, Areas, assignments, and historical records must remain untouched. No reset, deletion, automatic backfill, reassignment, migration rollback, history deletion, or snapshot overwrite. Existing Employees may retain null explicit Owner; do not adopt them implicitly or use invalid legacy ownership to authorize new operations. New Employees require a valid Owner in application logic. No global NOT NULL or role-required ownership constraint yet. Keep existing tables and relationships; AssignedByUserId denotes actor, not owner.

Ownership model changes have not been migrated. Do not run the changed API against the existing PostgreSQL/Supabase schema before safe migration verification. Proposed migration: `AddEmployeeFarmAdministratorOwnership` (not created). Migration history previously reported: 122 entries, including database-only WF-01 migrations:

- `20261113094748_AddCrabLotInspection`
- `20261113102635_AddCrabLotInspectionReviewConcurrency`
- `20261116091636_AddCrabLotStockingSummaryReview`
- `20261125120850_AddCrabLotInspectionAssignment`
- `20261125142733_AddCrabLotInspectionReport`
- `20261129141053_AddCrabLotStockingAssignment`

Five corresponding workflow tables were previously reported empty; this is historical evidence, not a fresh database check. Reuse migration artifacts only after verification; do not infer schema state from Git alone.

## 7. Mandatory outstanding verification before STEP 01 completion

| ID | Finding / limitation | Target |
|---|---|---|
| P01 | `CanManageAsync` and list/account-management paths still rely on Area scope; audit explicit ownership, active caller, JWT and all account mutation paths. | 1D |
| P02 | Audit Area ownership mutation/deletion, optional FK tracked-dependent nulling, and prevention of ownership transfer. | 1D |
| P03 | Audit all Username/Email writers and concurrency-token interactions; no verified DB unique indexes on Username/Email in supplied schema. | 1D/1E |
| P04 | `RollbackAsync` failure may mask original operation exception. Preserve original failure and record rollback failure. | 1E (or earlier if required by new code) |
| P05 | `HasChanges()` is not proof no SaveChanges failure occurred. Wrapper cannot currently detect swallowed persistence failures. Ensure new wrapped operations propagate failures; harden and test before final acceptance. | 1E (or earlier if required by new code) |
| P06 | Real PostgreSQL serializable conflict, commit, rollback, cancellation and atomicity tests are not yet verified. Use isolated test database, not current Supabase. | 1E |
| P07 | Identify two skipped tests; verify Debug and Release separately, mapping and migration drift. | 1E |
| P08 | Ensure new Staff reassignment revokes old access, handles unfinished tasks separately, and participates in consistent transaction boundaries. | 1C/1D |
| P09 | Existing active-Lot coverage checks depend on valid explicit ownership; integrate relevant Lot mutation paths in later workflow steps. | Subsequent workflow steps |

These are deferred acceptance requirements, not verified fixes. The transaction abstraction is not a universal concurrency guarantee. Do not close STEP 01 until applicable blocking findings are resolved.

## 8. Next steps

1. STEP 1C — Staff Assignment and Reassignment (begin with source audit and design, reuse existing creation validation and transaction contract).
2. STEP 1D — API and Area Authorization.
3. STEP 1E — Build, critical verification, transaction hardening, migration review and safe database verification.
4. STEP 1F — Git documentation and handoff; final STEP 01 document `docs/workflows/WF-01/STEP-01-Farm-Admin-Area-Authorization.md`; final review and push only when authorized.

Do not begin STEP 02 before explicit STEP 01 completion. This checkpoint can be committed locally; commit/push have not been performed by the assistant.
