# STEP 00 — Repository Analysis and Implementation Plan

## 1. Overview

- Project: CrabSenseBE
- Workflow: WF-01 — Crab Lot Inbound and Stocking
- Repository: CrabSense/CrabSenseBE
- Baseline branch: main
- Baseline commit: 0c2ec62
- Local repository: D:\Crab\CrabSenseBE
- Status: Planning Completed

The objective of this step is to inspect the existing backend, identify reusable components, confirm business rules, evaluate database compatibility, and establish a controlled implementation roadmap.

## 2. Existing Architecture

The backend follows a layered architecture consisting of:

- CrabSenseBE.Domain
- CrabSenseBE.Application
- CrabSenseBE.Infrastructure
- CrabSenseBE.Api
- CrabSenseBE.UnitTests

Existing services, entities, repositories, authorization mechanisms, and API conventions must be reused whenever possible.

## 3. Confirmed Business Rules

### BR-01 — Manager Ownership

A Farm Manager belongs to only one Farm Administrator.

A Manager may manage multiple Farm Areas, provided all assigned Areas belong to the same Farm Administrator.

### BR-02 — Multi-Area Crab Lot

A Crab Lot may belong to multiple Farm Areas.

All operations must enforce the appropriate Lot-level and Area-level authorization.

### BR-03 — Staff Reassignment

Farm Administrators may change a Staff member's assigned Area and responsible Manager even when unfinished tasks exist.

Existing tasks must be handled separately. Reassignment must not grant unauthorized access to the previous Area.

### BR-04 — Stocking Timestamp

StockedAt must be recorded when stocking actually begins, not when the Crab Lot is created.

### BR-05 — Workflow Completion and Lot Closure

WF-01 completion and farming lifecycle closure are independent business operations.

Completed indicates successful completion of the inbound and stocking workflow.

ClosedAt indicates farming lifecycle closure.

## 4. Reusable Components

- AppUser
- UserRole and AppRoles
- FarmManagerAssignment
- FarmStaffAssignment
- FarmingAreaAdministrators
- CrabLotAreas
- FarmAreaScope
- AreaAdministratorQuery
- AuthService
- UserAdminService
- FarmLotService
- CrabLotRegistrationGuard
- CrabRegistrationRules
- BoxDetailService
- NotificationService
- Existing repositories and UnitOfWork
- Existing audit and concurrency mechanisms

## 5. Identified Gaps

- Stable single-Administrator ownership for Farm Managers.
- Dedicated Staff reassignment functionality.
- Enforcement of ownership across all assignment mutation paths.
- Handling existing tasks after reassignment.
- Centralized WF-01 status transition rules.
- Approved inspection requirements before stocking.
- Crab Lot inspection assignment, reporting, and review.
- Stocking authorization and registration eligibility.
- Multi-Area registration progress and completion validation.
- Stocking Summary generation, correction, submission, and approval.

Existing manual crab and Box inspection functionality must remain independent from inbound Crab Lot inspection.

## 6. Database Assessment

The configured migration history table is be.__EFMigrationsHistory.

The database contains 122 recorded migrations.

The following six WF-01 migrations exist in the database but are absent from the current source migration list:

- 20261113094748_AddCrabLotInspection
- 20261113102635_AddCrabLotInspectionReviewConcurrency
- 20261116091636_AddCrabLotStockingSummaryReview
- 20261125120850_AddCrabLotInspectionAssignment
- 20261125142733_AddCrabLotInspectionReport
- 20261129141053_AddCrabLotStockingAssignment

The following existing tables each contain zero records:

- CrabLotInspections
- CrabLotInspectionAssignments
- CrabLotInspectionReports
- CrabLotStockingAssignments
- CrabLotStockingSummaries

Existing migrations must be reconciled with the current source and the confirmed Multi-Area Crab Lot requirement before reuse.

The existing ModelSnapshot must not be replaced with an older snapshot.

No database rollback, table deletion, migration history deletion, or new migration was performed during STEP 00.

## 7. Workflow State Rules

The proposed primary workflow transitions are:

- Pending to Allocating after an approved Good inspection.
- Pending to Cancelled after an approved Bad inspection.
- Allocating to PendingApproval after valid Stocking Summary submission.
- PendingApproval to Allocating when corrections are requested.
- PendingApproval to Completed after Manager approval.

The Completed status must remain independent from ClosedAt.

## 8. Implementation Roadmap

1. Farm Admin, Area Ownership, and User Assignment Authorization.
2. Domain Rules and Workflow State Transitions.
3. Create Crab Lot and Validation.
4. Farm Manager Crab Lot Inspection.
5. Farm Staff Inspection and Manager Review.
6. Stocking Eligibility and Crab Registration.
7. Registration Progress and Completion Validation.
8. Stocking Summary Generation, Review, and Correction.
9. Stocking Summary Submission and Manager Approval.
10. Integration Review and Final Verification.

## 9. Verification

User-reported baseline verification:

- Git working tree: clean.
- Local main branch: synchronized with origin/main.
- EF Core migration listing: successful.
- EF Core build during migration inspection: successful.
- Pending model changes: none.

Source tree and relevant source archives were reviewed.

Database migration history and relevant table counts were reviewed.

No unit test execution was reported for this planning step.

## 10. Git Information

Baseline commit: 0c2ec62.

Proposed implementation branch: feat/wf01-stock-lot-workflow.

No implementation commit or push has been verified for STEP 00.

## 11. Risks and Outstanding Dependencies

- Original migration source files must be recovered or reconciled before reuse.
- Database constraints and indexes require further verification.
- Existing Manager assignments must be checked for cross-Administrator ownership.
- The current model may require a minimal ownership schema change.
- Existing multi-Area Lot data must remain compatible.
- Task reassignment behavior must be defined for each affected workflow module.
- Frontend Area Switching behavior has not yet been independently verified.

## 12. Next Step

STEP 01 — Farm Admin, Area Ownership, and User Assignment Authorization.

Begin with STEP 1A: Ownership Analysis and Design.

Do not modify source code before reviewing the existing assignment relationships and ownership constraints.

Use focused verification, preserve existing architecture, document changes, and commit and push each completed implementation step.
