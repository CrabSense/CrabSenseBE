# WF-01 — STEP 01C: Staff Assignment and Reassignment

**Checkpoint status:** Implementation complete; Release unit regression passed; PostgreSQL integration verification deferred to STEP 1E by user decision. **Not production-ready or approved for deployment.**

## 1. Context and scope

- Repository: CrabSense/CrabSenseBE; branch `feat/wf01-stock-lot-workflow`.
- Original WF-01 baseline: `0c2ec62`; pre-STEP-1C-commit HEAD: `9ccbf36`.
- Stack: .NET 8, ASP.NET Core, EF Core 8, PostgreSQL, repository/UnitOfWork, JWT, xUnit/Moq.
- STEP 1C builds on the explicit employee ownership and Manager assignment rules implemented in STEP 1B. It adds Staff assignment validation, reassignment, session revocation, audit persistence, transaction hardening, and an administrative HTTP endpoint.
- Existing Area, Manager and Staff assignment tables are reused. No new role or reassignment table was introduced. No migration was created or applied in this checkpoint.

## 2. Confirmed business rules

| Rule | Requirement |
|---|---|
| BR-01 | A Manager belongs to exactly one Farm Administrator and may manage multiple Areas owned by that administrator. |
| BR-02 | A Crab Lot may span multiple Areas; retain CrabLotAreas. |
| BR-03 | Staff may be reassigned; each Staff account has exactly one Area and a responsible Manager assigned to that Area. Unfinished tasks are handled separately; former Area access is revoked. |
| BR-04 | StockedAt is set when Staff actually starts stocking. |
| BR-05 | Completed and ClosedAt represent independent business operations. |
| BR-06 | System Administrator creates Farm Administrators; Farm Administrators create Areas and Manager/Staff accounts. Preserve other existing platform permissions unless explicitly restricted. |
| BR-07 | Area ownership cannot be transferred between Farm Administrators. |
| BR-08 | Employee ownership cannot be transferred between Farm Administrators. |
| BR-09 | New Manager/Staff accounts must receive valid assignments immediately. |
| BR-10 | All Areas of a Crab Lot must belong to the same Farm Administrator. |

STEP 1C-specific rules:

- Only the active owning Farm Administrator may reassign Staff. System Administrator is not authorized for this specific endpoint.
- Inactive Staff can be reassigned without being activated. The current Manager may be inactive, but the destination Manager must be active, have the correct role, belong to the same owner and manage the destination Area.
- Current and destination relationships must be valid; legacy or inconsistent records are rejected rather than silently adopted or repaired.
- A valid unchanged Area/Manager pair returns success without updating timestamps, revoking sessions or adding a reassignment audit. An inactive destination Manager is invalid even for a same-pair request.
- An actual change, including Manager-only reassignment, invalidates existing access and refresh sessions. Staff identity, ownership, role, active status, UserCode, assignment identity and creation time are preserved.
- AssignedByUserId records the actor, not employee ownership. Tasks and historical evidence are not automatically transferred, deleted or rewritten.

## 3. Implementation

### 3.1 Staff creation and responsible Manager validation

Reuse `AuthService.RegisterAsync` and `FarmOwnershipGuard` from STEP 1B. New Staff requires a single nonempty scalar FarmingAreaId, a nonempty ManagerUserId, explicit server-derived ownership, and an active same-owner Manager assigned to the requested Area. Nonempty FarmingAreaIds collections are rejected for Staff. Validate all assigned Manager Areas against the owner. Registration routes reuse the same service rather than duplicating validation.

`FarmOwnershipGuard.RequireOwnedManagerForAreaAsync` requires an active destination Manager. `RequireCurrentOwnedManagerForAreaAsync` reuses the common validation with the active requirement relaxed for the current Manager only.

### 3.2 Reassignment service

`IUserAdminService.UpdateStaffAssignmentAsync(Guid id, UpdateStaffAssignmentRequest request, UserRole callerRole, Guid callerId, CancellationToken ct = default)` delegates to `UserAdminService.UpdateStaffAssignmentCoreAsync` within `ExecuteSerializableAsync`.

Execution order:

1. Validate caller role, request and destination identifiers.
2. Require active Farm Administrator and explicitly owned FarmStaff target.
3. Require exactly one structurally valid current Staff assignment; reject inconsistent Manager/subordinate relationships.
4. Validate current Area ownership and current Manager membership; reject inconsistent existing relationships with conflict.
5. Validate destination Area ownership and active destination Manager membership, including ownership of all Manager Areas.
6. Return a valid no-op before any mutation or audit.
7. Require the mandatory audit repository and capture previous assignment values and logical UTC operation time.
8. Invoke `AppUser.InvalidateSessionsForStaffReassignment` and `FarmStaffAssignment.Reassign` through existing service helpers.
9. Add mandatory OperationLog and explicitly call SaveChangesAsync once; map the updated UserDto within the transaction.
10. Return success only after the UnitOfWork commits successfully.

The former incomplete-implementation exception was removed. Tracked entities are modified directly rather than using whole-entity Update for reassignment.

### 3.3 Domain and EF behavior

- `FarmStaffAssignment.Reassign` validates IDs, prevents self-management, requires UTC time, preserves assignment identity and CreatedAt, and changes Area, Manager, AssignedByUserId and UpdatedAt.
- `AppUser.InvalidateSessionsForStaffReassignment` requires FarmStaff and UTC time, computes checked next TokenVersion and RefreshTokenVersion before mutation, clears RefreshToken, RefreshTokenHash and RefreshTokenExpiry, and updates UpdatedAt. It preserves IsActive.
- Both TokenVersion and RefreshTokenVersion are EF optimistic concurrency tokens. This protects tracked account updates whose original security versions have changed; it is not a general version for every account field or a proof against all nonparticipating writers.
- Existing unique StaffUserId, Manager–Area alternate key, Staff composite FK to Manager–Area and Area-administrator uniqueness are retained in the model. Actual migrated schema compatibility is pending.
- Explicit employee ownership uses nullable OwningFarmAdministratorId and optional self-reference with Restrict deletion and a nonunique index. No legacy backfill or automatic adoption.

### 3.4 Mandatory audit

One OperationLog is added for actual changes, with Action `UpdateStaffAssignment`, EntityType `FarmStaffAssignment`, EntityId equal to the existing assignment ID, and UserId equal to the authenticated administrator. Details JSON records staffUserId, assignmentId, owningFarmAdministratorId, changedByUserId, changedAtUtc, previousAssignment and newAssignment (Area, Manager, assigning actor), and sessionsRevoked. No tokens or passwords are included.

A missing audit repository or failed audit addition prevents successful persistence. The optional ConfigAudit helper is not used for this mandatory audit because it may silently return. The logical audit time need not equal automatically generated EF UpdatedAt timestamps to the tick.

### 3.5 Transaction hardening

The existing generic ExecuteSerializableAsync contract was strengthened, not replaced:

- Relational provider and Serializable isolation; reject nested/ambient transactions and pending tracked changes at entry; clear stale tracked snapshots.
- Explicit SaveChanges responsibility; sticky first persistence failure tracked with ExceptionDispatchInfo across supported SaveChanges overloads and UnitOfWork entry point. Tracker clearing/detaching/accepting changes cannot erase the recorded failure.
- Check persistence failure, pending changes and cancellation before commit; no automatic retry.
- Rollback independently of request cancellation; preserve primary exception and record rollback, tracker-clear or disposal diagnostics in Exception.Data.
- Poison the context after unsafe cleanup or failed/uncertain commit to prevent subsequent guarded persistence; distinguish a known commit followed by disposal failure in the exception message.
- Map PostgreSQL SQLSTATE 40001 and 40P01 found in the exception chain to DbUpdateConcurrencyException. Other database errors retain existing handling.

The controlled fixture uses Npgsql provider metadata, a fake transaction manager and suppressed saves; it rejects real connection openings. It verifies control flow, not actual SQL atomicity. Direct SQL/bulk writes, manual transaction manipulation and nonparticipating writers are outside the sticky SaveChanges contract. PostgreSQL sequence nextval increments are not rolled back; gaps are acceptable only if the business does not require contiguous codes. Reassignment does not allocate a new UserCode.

### 3.6 Authorization coordination and session behavior

`AuthorizationCoordinationMiddleware` is registered after JWT Authentication and before Authorization. For authenticated PostgreSQL requests it uses a separate connection/transaction with advisory lock namespace 437190, key 4 (distinct from existing Harvest key 3). Administrator non-GET/HEAD/OPTIONS requests take an exclusive lock; other authenticated requests take a shared lock. Lock wait timeout is five seconds. It clears unchanged tracked snapshots and revalidates current account existence, active status, role and token version from the database after obtaining the lock. The downstream operation runs while the coordination transaction is open; disposal releases the lock. Existing Harvest and Sync business transaction ownership is unchanged. Nonrelational test hosts bypass coordination; other relational providers are rejected.

The last requested corrections were to derive the coordination connection string from `db.Database.GetConnectionString()` and add typed HTTP 200 response metadata. The latest Release build/regression was reported successful after these instructions, but the final source export predates these two edits; verify the current diff before staging.

**Important limitations:** advisory locks are cooperative. A separate coordination connection can fail and release its lock while the business connection continues; this is an unresolved correctness risk, not merely a performance concern. Global locking can delay unrelated Farms and increases connection usage. HTTP method classification assumes authorization mutations do not occur in GET/HEAD/OPTIONS. Anonymous endpoints, direct service calls, background workers, external database writers, queued jobs, and other paths outside this middleware are not established as coordinated. Lock acquisition, release, cancellation, connection failure, and transaction outcome handling require further review and real PostgreSQL verification before deployment. Session revocation alone does not stop an already authenticated in-flight request.

### 3.7 Area and task behavior

Sequential tests demonstrate former-Area access denial and current-Area access for Staff after reassignment. Harvest tasks remain independent from Staff membership; a Manager may use the existing task reassignment workflow when appropriate. A Manager-only change in the same Area does not itself remove Staff access to their existing same-Area tasks under current task policy. Scheduled reminders are owner-bound; old-Area reminders become inaccessible, current-Area and personal null-Area reminders retain access under existing rules. ScheduledTaskService checks authenticated active ownership and validates candidate updates before tracked mutations. No automatic reminder migration or local client notification cleanup was implemented. These are sequential/controlled guarantees, not proof of concurrent safety.

## 4. HTTP contract

| Item | Contract |
|---|---|
| Method and route | PUT /api/users/{id}/staff-assignment |
| Actor | Authenticated owning FarmAdministrator |
| Path parameter | id: Staff user UUID |
| Request | UpdateStaffAssignmentRequest(Guid FarmingAreaId, Guid ManagerUserId) |
| Response | ApiResponse<UserDto> |
| Success | Staff assignment updated successfully. |
| Valid no-op | Staff already has this assignment. |

Example request (replace placeholders with valid UUIDs):

```json
{
  "farmingAreaId": "11111111-1111-4111-8111-111111111111",
  "managerUserId": "22222222-2222-4222-8222-222222222222"
}
```

Expected status codes: 200 success/no-op; 400 invalid request or destination membership; 401 unauthenticated/revoked access; 403 forbidden role or Area; 404 unavailable target or explicit ownership mismatch; 409 inconsistent existing assignment, lock timeout or concurrency conflict as applicable. Existing ExceptionMiddleware maps DbUpdateConcurrencyException to 409 and generic unhandled exceptions to 500. Actual HTTP integration and uncertain commit outcome handling remain unverified. Do not blindly retry a mutation with an unknown commit outcome.

## 5. Changed files and regression evidence

Production changes cover UsersController, Program, AuthorizationCoordinationMiddleware, FarmOwnershipGuard, AuthDtos, IUserAdminService, ScheduledTaskService, UserAdminService, AppUser, UserAssignmentEntities, IUnitOfWork, AppDbContext and UnitOfWork. See the accompanying explicit Git stage list for exact paths. AuthService and existing ownership infrastructure from STEP 1B are reused.

Tests extend AuthServiceRegisterTests, UserAdminServiceTests, AuthServiceTests, JwtAuthenticationSecurityTests, FarmAreaScopeTests, HarvestAssignmentServiceTests and ScheduledTaskScopeTests; add domain mutation/session tests, EF tracking tests, controlled transaction tests and UsersStaffReassignmentControllerTests.

| Checkpoint | Total | Passed | Failed | Skipped |
|---|---:|---:|---:|---:|
| STEP 1B baseline | 839 | 837 | 0 | 2 |
| STEP 1C.4A.4G Debug and Release (each) | 1173 | 1171 | 0 | 2 |
| STEP 1C final Release | 1184 | 1182 | 0 | 2 |

Final Release build: success, 2.3 seconds; test duration: 13.4 seconds; git diff --check: no output. Reported by the developer in the local PowerShell transcript. Final Debug suite was not independently rerun at 1184 tests. Earlier controlled transaction checkpoint verified 169 dedicated transaction cases and 162 Staff Reassignment cases. Seven controller cases cover metadata and direct delegation, not a real HTTP pipeline. The skipped tests are ScopedSensorHistoryPostgresTests.AuthenticatedIngestAndScopedHistoryUseMigratedPostgres and DatabaseBackupRecoveryPostgresTests.RealBackupRestorePreservesMigratedDataAndRejectsTruncatedArchive. No new skip was reported.

Evidence: WF01-STEP-1C4A4G-Final-Transaction-Audit.txt, WF01-STEP-1C4A5-Concurrency-Audit.txt, WF01-Concurrency-Boundaries.txt, WF01-STEP-1C-Final-Audit.txt, WF01-Postgres-Integration-Runner.txt and final local Release transcript. Source exports were inspected; the assistant did not run the local repository or PostgreSQL. Keep raw source exports outside the commit unless separately authorized.

## 6. Deferred verification and release gates

| Finding | Remaining action |
|---|---|
| P01 | STEP 1D: explicit ownership and active caller validation for List/GetById/CanManage and all account mutations. Current List/CanManage still use Area-based scope; do not mistake reassignment guard for complete account authorization. |
| P02 | STEP 1D: Area ownership creation/update/deletion, optional FK tracked nulling, no implicit ownership transfer. |
| P03 | STEP 1D/1E: audit all Username/Email writers and actual unique constraints; no verified global uniqueness. |
| P04/P05/TX-01 | Controlled rollback and swallowed persistence failure tests passed; real provider verification remains. |
| P06 | STEP 1E: isolated PostgreSQL atomicity and concurrency verification. |
| P07 | Final Release verified; Debug at final checkpoint and migration/model drift verification remain. |
| P08/C-P06/C-P07 | In-flight Area/task authorization, all participating writers and coordination lock loss; review critical design issues before deployment, not merely test them. |
| P09 | Later Lot write paths must preserve same-owner and active Manager coverage rules. |
| P10 | Bootstrap migration history safety; never invoke unsafe Development bootstrap against current database. |
| TX-02 | Audit logical UTC timestamp distinguished from EF-generated UpdatedAt; exact tick equality not required. |
| TX-03/TX-06 | Direct SQL/transitive persistence audit and nontransactional sequence allocation; reassignment does not allocate sequence values. |
| TX-04 | HTTP/client handling of failed/uncertain commit and known commit with cleanup failure; avoid misleading retry guidance. |
| TX-05 | ChangeTracker.Clear exception branch not directly fault-injected; document coverage limit instead of creating needless mock infrastructure. |
| C-P05 | Both session version properties mapped as concurrency tokens; real concurrent stale writer tests remain. |
| C-P08 | ScheduledTask update ordering/owner checks implemented; remaining toggle scheduling failure edge and client-local reminder behavior require targeted review if relevant. |

By explicit user decision, PostgreSQL runtime smoke test and PG-01 success persistence, PG-02 atomic rollback and PG-03 concurrent authorization verification are moved to STEP 1E. No new integration tests were implemented for these scenarios. PostgreSQL binaries were located at D:\pgAdmin4\bin but their runtime was not tested. Docker CLI was present but its engine was unavailable. Reuse isolated runners where appropriate; do not run against Supabase.

## 7. Database safety and next step

No ownership migration reference was found in the developer's Git grep of the migration directory. No migration changes or database updates were reported. Runtime model versus migration snapshot/schema compatibility remains unresolved. The proposed additive ownership migration is not yet created. Do not start the new API against the current Supabase schema until compatibility is verified. Never reset, backfill/adopt legacy ownership, rewrite migration history or roll back the current database. Reconcile DB-only migrations separately at STEP 1E. EnsureCreated on an isolated runtime-model database, if used, does not verify actual migrations or migration-created SQL objects.

Next: STEP 1D — broader API and Area authorization; then STEP 1E — migration and isolated PostgreSQL verification; then STEP 1F — final STEP 01 documentation and Git handoff. Prioritize critical implementation and reuse existing tests. Do not start STEP 02 without explicit confirmation.

**Commit intent:** `feat(auth): implement staff assignment and reassignment workflow`. This is an implementation checkpoint only. Production release remains blocked by schema compatibility, unresolved coordination risks and critical PostgreSQL verification.
