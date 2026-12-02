# STEP 01E — Ownership Migration and Authorization Verification

## 1. Overview

| Property                         | Value                                 |
| -------------------------------- | ------------------------------------- |
| Project                          | CrabSenseBE                           |
| Workflow                         | WF-01 — Crab Lot Stocking Workflow    |
| Implementation Step              | STEP 01E                              |
| Branch                           | feat/ownership-migration-verification |
| Base Commit                      | 0e3b368                               |
| Verification Date                | December 1, 2026                      |
| Build Configuration              | Release                               |
| Implementation Status            | Completed                             |
| Regression Verification          | Passed                                |
| PostgreSQL Security Verification | Passed                                |
| Repository Finalization          | Pending final review and commit       |

STEP 01E consolidates employee ownership enforcement, authorization coordination, PostgreSQL transaction protection, migration-related changes, and regression recovery following STEP 01D.

The primary objective is to preserve strict farm ownership and area authorization while preventing stale operational mutations after staff reassignment or authorization revocation.

## 2. Prerequisites

The following workflow implementation steps were completed before STEP 01E:

- STEP 00 — Repository Analysis
- STEP 01B — Manager Ownership Enforcement
- STEP 01C — Staff Assignment and Reassignment
- STEP 01D — Broader Authorization

STEP 01E continues the previously established authorization model without introducing a new employee ownership policy.

## 3. Business Rules

### BR-01 — Employee Ownership

Every Farm Manager and Farm Staff account must belong to a valid Farm Administrator.

Employee ownership must not be inferred solely from historical assignments or incomplete navigation properties.

### BR-02 — Manager Area Authorization

A Farm Manager may manage multiple farming areas.

All assigned areas must satisfy the manager's ownership boundary.

### BR-03 — Staff Area Authorization

A Farm Staff account may operate only within its valid assigned farming area.

The responsible manager and the assigned area must satisfy the established ownership requirements.

### BR-04 — Staff Reassignment

Staff reassignment must preserve ownership restrictions and invalidate obsolete authorization state.

A previous assignment must not continue granting operational access after reassignment.

### BR-05 — Cross-owner Isolation

Farm Administrators must not access business data belonging exclusively to another Farm Administrator.

Ownership and operational assignments represent separate authorization boundaries.

### BR-06 — Multi-area Crab Lots

A crab lot may be associated with multiple farming areas.

Read operations may expose an authorized partial representation of a multi-area lot. Management operations must satisfy the applicable full-scope authorization requirements.

### BR-07 — Transaction Authorization

An operational mutation must not successfully commit using revoked staff authorization in the tested EF Core transaction scenario.

Authorization protection must remain effective even when the separate PostgreSQL coordination connection is lost.

## 4. Production Implementation

The implementation includes changes to the following components:

| Component                           | Responsibility                                                   |
| ----------------------------------- | ---------------------------------------------------------------- |
| LiveAccountGuard                    | Live account authorization validation                            |
| AuthorizationCoordinationMiddleware | Authorization coordination during request processing             |
| AuthorizationTransactionInterceptor | Authorization revalidation at the EF transaction commit boundary |
| AppDbContext                        | Authorization transaction state and interceptor integration      |
| FarmAreaScope                       | Employee ownership and area scope enforcement                    |
| UserAdminService                    | Account administration and ownership authorization               |
| FarmingService                      | Area mutation consistency                                        |
| HarvestMutationAttribute            | Harvest mutation authorization integration                       |
| SyncStubControllers                 | Synchronization authorization integration                        |
| Program                             | Application startup and authorization configuration              |
| DevDbBootstrap                      | Development database bootstrap configuration                     |

The transaction authorization mechanism supplements the PostgreSQL advisory lock coordination model.

The advisory lock mechanism alone is insufficient when its connection is unexpectedly terminated while a separate operational transaction remains active.

## 5. PG-03B — Coordination Lock-loss Protection

### 5.1 Original Failure

The original PostgreSQL integration test reported a security failure:

`CoordinationLockLoss_RevokedStaffMustNotCommitStaleMutation`

An operational transaction was able to commit a stale mutation after staff authorization had been revoked.

### 5.2 Root Cause

Authorization coordination and operational persistence could occur through separate PostgreSQL connections.

Unexpected termination of the coordination connection released its transaction-level advisory lock.

The independent operational transaction could remain active after the authorization state changed.

### 5.3 Resolution

The authorization transaction interceptor introduces a commit-boundary authorization check within the protected EF Core transaction.

The implementation revalidates the applicable staff authorization snapshot before the transaction is permitted to commit.

A revoked or invalid authorization snapshot must prevent the protected transaction from successfully committing.

### 5.4 Security Boundary

The verified protection applies to the tested EF Core transaction scenarios and the implemented authorization revocation mechanism.

It does not establish universal protection for:

- Raw SQL operations outside the protected transaction path.
- Autocommit operations that bypass the interceptor.
- External side effects outside database transaction control.
- Authorization changes that bypass the applicable revocation and versioning mechanisms.

Additional persistence mechanisms must preserve equivalent authorization guarantees before being introduced into protected workflows.

## 6. Migration Artifacts

The ownership migration included in the working tree is:

`20261130171925_AddEmployeeFarmAdministratorOwnership`

Associated artifacts:

- 20261130171925_AddEmployeeFarmAdministratorOwnership.cs
- 20261130171925_AddEmployeeFarmAdministratorOwnership.Designer.cs
- AppDbContextModelSnapshot.cs

The migration and model snapshot must be committed together.

No additional migration was introduced specifically for the PG-03B authorization transaction interceptor or subsequent regression fixture recovery.

The existence of migration source files does not independently establish the applied migration state of every deployment database.

## 7. Regression Recovery

The initial full regression run identified 117 failing tests.

The recovery process addressed authorization fixtures, transaction mock execution, employee ownership relationships, area assignment relationships, and outdated assertions.

### 7.1 Recovery Groups

- Frozen Storage Authorization Fixtures
- Critical Area Mutation Recovery
- Shared Authorization Test Fixtures
- Authentication and User Administration Fixtures
- Single-area Application Fixtures
- Complex Application Fixtures
- API and Deployment Fixtures

### 7.2 Shared Test Infrastructure

The following shared test components support consistent authorization verification:

- AuthorizationFixtureExtensions
- SerializableTransactionMockExtensions
- TestAuthorizationConfiguration

Authorization fixtures must represent valid account ownership and area assignments.

Repository mocks must evaluate applicable predicates instead of returning unrelated authorization records.

Serializable transaction mocks must execute the supplied business callback rather than silently returning default response values.

Test-only configuration must not bypass authenticated production authorization requirements.

### 7.3 Regression Assertion Recovery

Regression assertions were updated where the established ownership model changed the expected fixture behavior.

Cross-owner isolation was preserved by introducing a separately owned farming area and crab lot into the existing Crab Lot permission test.

Structured JSON parsing was used to distinguish exact lot codes from substring matches, preventing false-positive assertions involving LOT-C and LOT-CLOSED.

No additional test cases were introduced during the final regression fixture recovery process.

## 8. Final Release Build Verification

Verification command:

```powershell
dotnet build --configuration Release
```

Result: Passed.

## 9. Final Regression Verification

Verification command:

```powershell
dotnet test tests/CrabSenseBE.UnitTests `
    --configuration Release `
    --no-build `
    --logger "console;verbosity=minimal"
```

### 9.1 Regression Results

| Metric             | Initial Result | Final Result |
| ------------------ | -------------: | -----------: |
| Total Tests        |           1187 |         1187 |
| Passed Tests       |           1068 |         1185 |
| Failed Tests       |            117 |            0 |
| Non-executed Tests |              2 |            2 |
| Errors             |              — |            0 |
| Aborted Tests      |              — |            0 |

Final executed test pass rate: 100%.

Regression failures recovered: 117 out of 117.

Final test outcome: Completed.

The final TRX report identified 1185 executed tests and two individual results with the NotExecuted outcome.

## 10. PostgreSQL Security Verification

The following PostgreSQL integration tests passed during the final regression run:

| Test                                                        |      Duration | Result |
| ----------------------------------------------------------- | ------------: | ------ |
| CoordinationLockLoss_RevokedStaffMustNotCommitStaleMutation | 1.101 seconds | Passed |
| StaffReassignment_PersistenceFailure_RollsBackAllChanges    | 8.585 seconds | Passed |
| StaffReassignment_ValidRequest_PersistsAtomically           | 2.178 seconds | Passed |

These results verify the tested scenarios for:

- Authorization revocation after coordination lock loss.
- Prevention of stale operational transaction commits.
- Atomic staff reassignment persistence.
- Rollback after persistence failure.

### 10.1 PostgreSQL Diagnostic Runner

The diagnostic runner is located at:

`tests/PostgresIntegration/run-wf01-authorization-lock-tests.ps1`

The runner verifies shared and exclusive advisory lock behavior and demonstrates lock release following connection termination.

The runner does not independently verify application-level transaction authorization protection.

Application-level protection is verified by the dedicated PostgreSQL integration tests listed above.

## 11. Deferred Verification

The following tests were not executed during the final regression run:

1. DatabaseBackupRecoveryPostgresTests.RealBackupRestorePreservesMigratedDataAndRejectsTruncatedArchive
2. ScopedSensorHistoryPostgresTests.AuthenticatedIngestAndScopedHistoryUseMigratedPostgres

Recorded reason:

`Run via the isolated PostgreSQL migration runner.`

These tests remain deferred to their dedicated isolated PostgreSQL verification environment.

They are not classified as failed tests, but they must not be reported as passed.

Backup restoration and migrated PostgreSQL sensor history verification remain outside the completed PG-03B security acceptance scope.

## 12. Repository Verification

| Check                             | Result                 |
| --------------------------------- | ---------------------- |
| Correct Feature Branch            | Passed                 |
| Release Build                     | Passed                 |
| Full Regression                   | Passed                 |
| WF-01 PostgreSQL Security Tests   | Passed                 |
| Working Tree Diff Check           | Passed                 |
| Staged Diff Check                 | Passed                 |
| Temporary Audit File Exclusion    | Required before commit |
| Migration Artifact Review         | Required before commit |
| Development Bootstrap Diff Review | Required before commit |
| Final Git Commit                  | Pending                |

Temporary source audit files and local test result files must not be included in the implementation commit.

## 13. Acceptance Criteria

The following acceptance criteria have been satisfied:

- All 117 previously identified regression failures have been recovered.
- All 1185 executed tests passed.
- No failed, aborted, or erroneous test results remain.
- All three WF-01 PostgreSQL security integration tests passed.
- The tested stale transaction scenario is protected following staff authorization revocation.
- Staff reassignment atomicity and persistence rollback scenarios passed.
- Existing cross-area and cross-owner authorization assertions remain enforced.
- No additional test cases were required during final regression recovery.

The two specialized PostgreSQL tests remain explicitly deferred.

## 14. Final Conclusion

STEP 01E has satisfied its implementation and regression verification objectives for the tested ownership, authorization coordination, staff reassignment, and PG-03B transaction protection scenarios.

The final release regression suite completed with zero failures.

Repository finalization requires review of the migration artifacts and development bootstrap changes, followed by explicit staging and commit.

Subsequent workflow implementation must preserve the verified employee ownership model, area authorization boundaries, authorization revocation behavior, and transaction protection requirements.
