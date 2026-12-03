# WF-01 — STEP 1D: Broader Authorization

## 1. Checkpoint Information

| Property                            | Value                               |
| ----------------------------------- | ----------------------------------- |
| Project                             | CrabSenseBE                         |
| Workflow                            | WF-01                               |
| Step                                | STEP 1D — Broader Authorization     |
| Branch                              | `feat/broader-authorization`        |
| Baseline Commit                     | `0872fe1`                           |
| Implementation Status               | Implementation Checkpoint Completed |
| Build Verification                  | Passed — developer reported         |
| Regression Verification             | Passed — developer reported         |
| PostgreSQL Integration Verification | Deferred to STEP 1E                 |
| Database Migration                  | Pending                             |
| Production Readiness                | Not Ready                           |

## 2. Objectives

STEP 1D extends the ownership and assignment foundations established in STEP 1B and STEP 1C to broader account administration, farming area management, and operational authorization.

The primary objectives are:

- Enforce explicit Farm Administrator ownership.
- Prevent unauthorized cross-farm account management.
- Strengthen account mutation transaction boundaries.
- Standardize account identity validation.
- Protect farming area ownership and assignment relationships.
- Enforce Manager and Staff operational area scopes.
- Preserve existing API contracts where possible.
- Avoid unnecessary architectural changes and excessive test expansion.

## 3. Business Rules

The implementation preserves the previously confirmed WF-01 business rules:

- A Farm Manager belongs to exactly one Farm Administrator.
- A Farm Manager may manage multiple areas belonging to the same Farm Administrator.
- A Farm Staff account is assigned to exactly one farming area and one responsible Manager.
- Staff reassignment does not change employee ownership.
- Farming area ownership is immutable.
- Employee ownership is immutable.
- Newly created employees must receive valid assignments.
- All farming areas associated with a Crab Lot must belong to the same Farm Administrator.
- System Administrator and Farm Administrator account creation responsibilities remain separated.
- Crab Lot completion and closure remain independent business operations.

## 4. STEP 1D.A.1 — Account Ownership and Caller Authorization

Status: Implemented.

Account administration authorization was strengthened through:

- Database-backed administrator validation.
- Active account verification.
- Caller role verification.
- Explicit employee ownership checks.
- Exclusive farming area ownership checks.
- Validation of Manager area assignments.
- Validation of Staff assignment cardinality.
- Rejection of cross-farm account management.
- Preservation of existing authorized System Administrator capabilities.

Farm Administrators must not obtain employee management permissions solely through overlapping area assignments.

Legacy employees without explicit ownership are not automatically adopted.

## 5. STEP 1D.A.2 — Account Mutation and Identity Validation

Status: Implemented.

### 5.1 Password Reset

Password reset operations use the existing serializable transaction infrastructure.

The implementation includes:

- Account authorization validation.
- Password hashing.
- Refresh token revocation.
- Access token version invalidation.
- Checked security version calculations.
- Existing audit integration.
- Transactional persistence.

### 5.2 Manager Deactivation

Manager deactivation reuses active Crab Lot coverage validation.

The operation is intended to reject deactivation when an active Crab Lot would no longer have a valid Manager covering its required farming areas.

Existing Staff assignments are not automatically transferred.

### 5.3 Account Identity Validation

The shared `AccountIdentityGuard` was introduced to standardize identifier validation.

The implementation includes:

- Username trimming.
- Email trimming and lowercase normalization.
- Email format validation.
- Case-insensitive duplicate detection.
- Cross-field Username and Email collision detection.
- Preservation of identifiers belonging to inactive accounts.

Registration, administrative account updates, and profile updates reuse the shared identity validation mechanism.

Login rejects ambiguous exact-match identifiers instead of selecting an arbitrary matching account.

Existing legacy identifiers are not automatically rewritten.

Database collation, query translation, concurrent identifier mutations, and database-level uniqueness remain subject to STEP 1E verification.

### 5.4 Profile Update

Profile updates use the existing serializable transaction infrastructure.

The implementation validates the current active account and proposed email before applying profile mutations.

Profile updates do not modify employee ownership, role, or area assignments.

## 6. STEP 1D.B.1 — Area Ownership Enforcement

Status: Implemented.

### 6.1 Area Creation

Area creation requires an authenticated Farm Administrator.

The authenticated account identifier must match the requested ownership identifier.

New areas are associated with the validated Farm Administrator.

The existing serializable transaction infrastructure is reused.

### 6.2 Area Update

Area updates retain existing API contracts and configuration behavior.

Authorization is based on exclusive farming area ownership.

Ownership transfer is not introduced.

### 6.3 Area Deletion

Area deletion introduces explicit dependency protection for:

- Farm Manager assignments.
- Farm Staff assignments.
- Crab Lot area relationships.

Dependency protection applies to both normal and cascade deletion.

Existing production-history protection remains in place.

Crab Lot relationships are preserved regardless of lifecycle status.

### 6.4 Entity Framework Ownership Protection

Employee ownership relationship configuration was changed to `DeleteBehavior.ClientNoAction`.

The Farm Administrator relationship in `FarmingAreaAdministrators` was also configured with `DeleteBehavior.ClientNoAction`.

Area-side cascade deletion remains available for authorized area deletion.

These model changes are intended to prevent automatic removal or nullification of ownership relationships.

Actual EF change-tracking behavior and database foreign key enforcement require verification in STEP 1E.

The database schema has not been updated as part of STEP 1D.

## 7. STEP 1D.B.2 — Operational Area Scope Enforcement

Status: Implemented.

### 7.1 Farm Administrator Scope

Farm Administrators receive operational access only to farming areas with valid exclusive ownership.

Areas with missing or inconsistent ownership do not grant access.

### 7.2 Farm Manager Scope

Manager operational authorization requires:

- An active Manager account.
- Explicit Farm Administrator ownership.
- An active owning Farm Administrator.
- Valid farming area assignments.
- Consistent ownership across all assigned areas.
- No incompatible Staff assignment.

Invalid ownership or assignment relationships produce an empty operational scope.

Partial authorization is not granted for inconsistent Manager assignments.

### 7.3 Farm Staff Scope

Staff operational authorization requires:

- An active Staff account.
- Explicit Farm Administrator ownership.
- Exactly one valid Staff assignment.
- A valid responsible Manager.
- An active responsible Manager.
- Matching employee and Manager ownership.
- Valid Manager coverage of the assigned farming area.
- No incompatible Manager assignment.

Staff receive access only to their assigned farming area.

Staff do not inherit the complete operational scope of their Manager.

An inactive responsible Manager prevents operational authorization. Administrative reassignment remains available through the existing STEP 1C workflow.

### 7.4 Multi-Area Authorization

Operations requiring authorization over multiple farming areas must validate every required area.

Empty or invalid farming area identifiers must not be silently discarded.

### 7.5 Report Authorization

`ReportAreaGate` continues to reuse `FarmAreaScope`.

Existing consumers benefit from the strengthened shared authorization implementation without requiring individual report rewrites.

This does not establish that every operational endpoint has been independently audited.

### 7.6 Staff Reassignment Compatibility

The current persisted Staff assignment determines subsequent operational area access.

After a successful reassignment:

- The former area must no longer grant access.
- The destination area may grant access when all authorization requirements are satisfied.
- Employee ownership remains unchanged.
- Historical records remain unchanged.
- Existing STEP 1C session invalidation behavior is preserved.

Concurrent request behavior remains subject to authorization coordination and PostgreSQL verification.

## 8. Implementation Files

### New File

- `src/CrabSenseBE.Application/Common/AccountIdentityGuard.cs`

### Modified Files

- `src/CrabSenseBE.Application/Services/AuthService.cs`
- `src/CrabSenseBE.Application/Services/UserAdminService.cs`
- `src/CrabSenseBE.Application/Services/FarmingService.cs`
- `src/CrabSenseBE.Application/Services/FarmAreaScope.cs`
- `src/CrabSenseBE.Infrastructure/Persistence/AppDbContext.cs`

## 9. API Compatibility

No new API endpoints were required for STEP 1D.

Existing endpoint routes and request structures were retained.

Authorization and validation behavior were intentionally strengthened.

Previously accepted operations involving inconsistent ownership, ambiguous identifiers, or invalid assignments may now be rejected.

These behavioral changes must be considered during frontend integration and deployment preparation.

## 10. Verification

The developer reported successful build and regression test execution.

The exact regression test count was not supplied at this checkpoint.

The previous STEP 1C baseline was:

| Metric  | Count |
| ------- | ----: |
| Total   |  1184 |
| Passed  |  1182 |
| Failed  |     0 |
| Skipped |     2 |

The baseline must not be interpreted as the final STEP 1D test count.

Additional dedicated security tests were not required to close this implementation checkpoint.

Missing critical coverage must be reviewed before production release.

The project continues to follow Fast Implementation Mode and Risk-Based Testing.

## 11. Deferred Work — STEP 1D.B.3

Status: Deferred.

The following work remains unresolved and must not be represented as completed:

### 11.1 Authorization Coordination Lock Loss

The existing authorization coordination middleware uses a separate PostgreSQL connection.

Loss of the coordination connection may release its advisory lock while a business operation continues on another connection.

This remains a release blocker.

### 11.2 Unscoped Production Callers

The existing optional current-user dependency permits an unscoped execution path.

Production callers, direct service invocations, and background operations require additional review.

### 11.3 Farm Administrator Deactivation

The effect of Farm Administrator deactivation on employee authorization and active Crab Lot coverage requires additional business protection.

### 11.4 Transaction Compatibility

Direct callers and existing transaction boundaries must be reviewed for compatibility with the newly introduced serializable operations.

Nested and ambient transactions must not be introduced without explicit architectural support.

### 11.5 Bootstrap and Background Writers

Development bootstrap, demo seeding, anonymous writers, background operations, and other authorization-sensitive persistence paths require further review.

### 11.6 Critical Security Coverage

Additional focused verification may be required for:

- Cross-farm authorization.
- Staff reassignment.
- Manager deactivation.
- Concurrent identity mutations.
- Ownership relationship deletion.
- Coordination lock loss.
- Transaction failure and rollback behavior.

Only necessary critical tests should be introduced.

## 12. Migration Requirements

STEP 1D does not create or apply database migrations.

STEP 1E must reconcile:

- The current EF Core runtime model.
- The migration model snapshot.
- Existing PostgreSQL migration history.
- Employee ownership foreign keys and indexes.
- Farming area ownership delete behavior.
- Database-level ownership constraints.

Existing migration history must be preserved.

No automatic legacy ownership adoption, destructive database reset, or unauthorized production data modification is permitted.

## 13. PostgreSQL Integration Verification

The PostgreSQL verification deferred from STEP 1C remains pending.

Required verification includes:

- PG-01 — Successful persistence.
- PG-02 — Atomic rollback.
- PG-03 — Concurrent authorization and coordination behavior.

STEP 1E must also verify the relevant ownership constraints, identity validation, migration compatibility, and EF relationship behavior introduced during STEP 1D.

Integration verification must use an isolated PostgreSQL database rather than the shared Supabase database.

## 14. STEP 1E Handoff

The recommended execution order is:

1. Resolve or explicitly gate deferred authorization release blockers.
2. Review migration history and the current model snapshot.
3. Prepare the required ownership migration.
4. Inspect generated migration operations.
5. Verify migration behavior on isolated PostgreSQL.
6. Perform focused PostgreSQL integration verification.
7. Record remaining limitations and deployment prerequisites.
8. Complete the STEP 1E checkpoint.

STEP 02 must not begin without explicit approval.

## 15. Completion Statement

STEP 1D is closed as an implementation checkpoint based on developer-reported successful build and regression verification.

The account ownership, account mutation, farming area ownership, and operational area scope implementations are recorded as implemented.

Deferred authorization coordination work, critical coverage review, migration preparation, and real PostgreSQL verification remain outstanding.

STEP 1D is not a production release approval.
