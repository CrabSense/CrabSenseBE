using System.Text.Json;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Auth;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Moq;
using Npgsql;
using Xunit;
using System.Security.Claims;
using CrabSenseBE.Api.Middleware;
using Microsoft.AspNetCore.Http;

namespace CrabSenseBE.UnitTests.Infrastructure;

public sealed class Wf01PostgresFactAttribute : FactAttribute
{
    public Wf01PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(
            Environment.GetEnvironmentVariable(
                "CRABSENSE_WF01_TEST_DB")))
        {
            Skip = "Requires the isolated WF-01 PostgreSQL database.";
        }
    }
}

public sealed class Wf01StaffReassignmentPostgresTests
{
    private const string ConnectionVariable =
        "CRABSENSE_WF01_TEST_DB";

    private const string ExpectedDatabase =
        "crabsense_wf01_integration";

    private const string OwnershipMigration =
        "20261130171925_AddEmployeeFarmAdministratorOwnership";

    private const string AuditAction =
        "UpdateStaffAssignment";

    private const int OriginalTokenVersion = 5;

    private const int OriginalRefreshTokenVersion = 7;

    private const string OriginalRefreshToken =
        "wf01-synthetic-refresh-token";

    private static readonly DateTime OriginalTimestamp =
        new(
            2026, 1, 1, 8, 0, 0,
            DateTimeKind.Utc);

    private static readonly DateTime RefreshExpiry =
        new(
            2030, 1, 1, 8, 0, 0,
            DateTimeKind.Utc);

    private sealed record Scenario(
        Guid AdministratorId,
        Guid CurrentManagerId,
        Guid TargetManagerId,
        Guid StaffId,
        Guid CurrentAreaId,
        Guid TargetAreaId,
        Guid AssignmentId,
        string RefreshTokenHash);



    private static string GetConnectionString()
    {
        var connectionString =
            Environment.GetEnvironmentVariable(
                ConnectionVariable);

        Assert.False(
            string.IsNullOrWhiteSpace(connectionString));

        var builder =
            new NpgsqlConnectionStringBuilder(
                connectionString!);

        // Never allow this test to use an application,
        // development or production database.
        Assert.Equal("127.0.0.1", builder.Host);

        Assert.Equal(55432, builder.Port);

        Assert.Equal(
            ExpectedDatabase,
            builder.Database);

        Assert.Equal(
            "crabsense_test",
            builder.Username);

        builder.Pooling = false;

        builder.Timeout = 5;

        builder.CommandTimeout = 30;

        return builder.ConnectionString;
    }

    private static AppDbContext CreateContext(
        IInterceptor? interceptor = null)
    {
        var builder =
            new DbContextOptionsBuilder<AppDbContext>();

        builder.UseNpgsql(
            GetConnectionString(),
            options =>
            {
                options.MigrationsAssembly(
                    typeof(AppDbContext)
                        .Assembly.FullName);

                options.MigrationsHistoryTable(
                    "__EFMigrationsHistory",
                    "be");

                options.CommandTimeout(30);
            });

        if (interceptor is not null)
        {
            builder.AddInterceptors(interceptor);
        }

        return new AppDbContext(builder.Options);
    }

    private static DefaultHttpContext CreateAuthenticatedContext(
        Guid userId,
        UserRole role,
        int tokenVersion,
        string method)
    {
        var identity = new ClaimsIdentity(
            new[]
            {
                new Claim(
                    ClaimTypes.NameIdentifier,
                    userId.ToString()),

                new Claim(
                    ClaimTypes.Role,
                    role.ToString()),

                new Claim(
                    "token_version",
                    tokenVersion.ToString())
            },
            authenticationType: "WF01Integration");

        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(identity)
        };

        context.Request.Method = method;

        return context;
    }

    private static async Task TerminateCoordinationConnectionAsync()
    {
        await using var connection =
            new NpgsqlConnection(
                GetConnectionString());

        await connection.OpenAsync();

        // Locate only the coordination backend belonging
        // to the isolated WF-01 integration database.
        await using var findCommand =
            new NpgsqlCommand(
                """
                SELECT l.pid
                FROM pg_locks l
                JOIN pg_stat_activity a
                    ON a.pid = l.pid
                WHERE l.locktype = 'advisory'
                AND l.database = (
                    SELECT oid
                    FROM pg_database
                    WHERE datname = current_database()
                )
                AND l.classid = 437190
                AND l.objid = 4
                AND l.objsubid = 2
                AND l.mode = 'ShareLock'
                AND l.granted
                AND a.datname = current_database()
                AND a.usename = current_user
                AND a.application_name =
                    'CrabSense.AuthorizationCoordination'
                AND l.pid <> pg_backend_pid();
                """,
                connection);

        var backendIds = new List<int>();

        await using (
            var reader =
                await findCommand.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                backendIds.Add(reader.GetInt32(0));
            }
        }

        // Ambiguous backend identification must fail
        // rather than terminate an unrelated connection.
        var backendId =
            Assert.Single(backendIds);

        await using var terminateCommand =
            new NpgsqlCommand(
                """
                SELECT pg_terminate_backend(@pid)
                WHERE EXISTS (
                    SELECT 1
                    FROM pg_stat_activity
                    WHERE pid = @pid
                    AND datname = current_database()
                    AND usename = current_user
                    AND application_name =
                        'CrabSense.AuthorizationCoordination'
                );
                """,
                connection);

        terminateCommand.Parameters.AddWithValue(
            "pid",
            backendId);

        var terminated =
            await terminateCommand.ExecuteScalarAsync();

        Assert.True(terminated is true);

        // Wait for PostgreSQL to release the identified
        // transaction-level advisory lock.
        for (var attempt = 0;
            attempt < 50;
            attempt++)
        {
            await using var checkCommand =
                new NpgsqlCommand(
                    """
                    SELECT NOT EXISTS (
                        SELECT 1
                        FROM pg_locks
                        WHERE pid = @pid
                        AND locktype = 'advisory'
                        AND database = (
                            SELECT oid
                            FROM pg_database
                            WHERE datname = current_database()
                        )
                        AND classid = 437190
                        AND objid = 4
                        AND objsubid = 2
                        AND granted
                    );
                    """,
                    connection);

            checkCommand.Parameters.AddWithValue(
                "pid",
                backendId);

            var released =
                await checkCommand.ExecuteScalarAsync();

            if (released is true)
            {
                return;
            }

            await Task.Delay(100);
        }

        throw new InvalidOperationException(
            "The coordination advisory lock was not released.");
    }

    private static async Task VerifyDatabaseAsync()
    {
        await using var connection =
            new NpgsqlConnection(
                GetConnectionString());

        await connection.OpenAsync();

        await using var command =
            new NpgsqlCommand(
                """
                SELECT current_database() || '|' ||
                       current_user || '|' ||
                       host(inet_server_addr()) || '|' ||
                       inet_server_port()::text;
                """,
                connection);

        var identity =
            await command.ExecuteScalarAsync();

        Assert.Equal(
            "crabsense_wf01_integration|" +
            "crabsense_test|127.0.0.1|55432",
            identity as string);

        await using var db = CreateContext();

        Assert.Empty(
            await db.Database
                .GetPendingMigrationsAsync());

        Assert.Contains(
            OwnershipMigration,
            await db.Database
                .GetAppliedMigrationsAsync());
    }

    private static AppUser CreateUser(
        UserRole role,
        Guid? ownerId = null)
    {
        var suffix =
            Guid.NewGuid().ToString("N")[..12];

        return new AppUser
        {
            Id = Guid.NewGuid(),

            Username = $"wf01_{suffix}",

            Email = $"{suffix}@example.test",

            FullName = "WF01 Integration User",

            PasswordHash =
                "synthetic-integration-password-hash",

            Role = role,

            IsActive = true,

            OwningFarmAdministratorId = ownerId,

            CreatedAt = OriginalTimestamp,

            UpdatedAt = OriginalTimestamp
        };
    }

    private static FarmingArea CreateArea(
        AppUser administrator)
    {
        var area = new FarmingArea
        {
            Id = Guid.NewGuid(),

            Code =
                $"WF01-{Guid.NewGuid():N}"[..17],

            Name = "WF01 Integration Area",

            Address = "Isolated PostgreSQL",

            IsActive = true,

            CreatedAt = OriginalTimestamp
        };

        area.Administrators.Add(administrator);

        return area;
    }

    private static async Task<Scenario>
        SeedScenarioAsync()
    {
        await VerifyDatabaseAsync();

        await using var db = CreateContext();

        var administrator =
            CreateUser(UserRole.FarmAdministrator);

        var currentManager =
            CreateUser(
                UserRole.FarmManager,
                administrator.Id);

        var targetManager =
            CreateUser(
                UserRole.FarmManager,
                administrator.Id);

        var staff =
            CreateUser(
                UserRole.FarmStaff,
                administrator.Id);

        var refreshTokenHash =
            Guid.NewGuid().ToString("N");

        staff.TokenVersion =
            OriginalTokenVersion;

        staff.RefreshTokenVersion =
            OriginalRefreshTokenVersion;

        staff.RefreshToken =
            OriginalRefreshToken;

        staff.RefreshTokenHash =
            refreshTokenHash;

        staff.RefreshTokenExpiry =
            RefreshExpiry;

        var currentArea =
            CreateArea(administrator);

        var targetArea =
            CreateArea(administrator);

        var currentMembership =
            new FarmManagerAssignment
            {
                Id = Guid.NewGuid(),

                ManagerUserId =
                    currentManager.Id,

                FarmingAreaId =
                    currentArea.Id,

                AssignedByUserId =
                    administrator.Id,

                CreatedAt =
                    OriginalTimestamp
            };

        var targetMembership =
            new FarmManagerAssignment
            {
                Id = Guid.NewGuid(),

                ManagerUserId =
                    targetManager.Id,

                FarmingAreaId =
                    targetArea.Id,

                AssignedByUserId =
                    administrator.Id,

                CreatedAt =
                    OriginalTimestamp
            };

        var staffAssignment =
            new FarmStaffAssignment
            {
                Id = Guid.NewGuid(),

                StaffUserId = staff.Id,

                ManagerUserId =
                    currentManager.Id,

                FarmingAreaId =
                    currentArea.Id,

                AssignedByUserId =
                    administrator.Id,

                CreatedAt =
                    OriginalTimestamp,

                UpdatedAt =
                    OriginalTimestamp
            };

        db.AppUsers.AddRange(
            administrator,
            currentManager,
            targetManager,
            staff);

        db.FarmingAreas.AddRange(
            currentArea,
            targetArea);

        db.FarmManagerAssignments.AddRange(
            currentMembership,
            targetMembership);

        db.FarmStaffAssignments.Add(
            staffAssignment);

        await db.SaveChangesAsync();

        return new Scenario(
            administrator.Id,
            currentManager.Id,
            targetManager.Id,
            staff.Id,
            currentArea.Id,
            targetArea.Id,
            staffAssignment.Id,
            refreshTokenHash);
    }

    private static async Task<string> CaptureStateAsync(
        Scenario scenario)
    {
        await using var db = CreateContext();

        var staff =
            await db.AppUsers
                .AsNoTracking()
                .SingleAsync(
                    user =>
                        user.Id == scenario.StaffId);

        var assignment =
            await db.FarmStaffAssignments
                .AsNoTracking()
                .SingleAsync(
                    item =>
                        item.StaffUserId
                            == scenario.StaffId);

        var logs =
            await db.OperationLogs
                .AsNoTracking()
                .Where(
                    log =>
                        log.EntityId
                            == scenario.AssignmentId
                        && log.EntityType
                            == nameof(FarmStaffAssignment))
                .OrderBy(log => log.Id)
                .Select(log => new
                {
                    log.Id,
                    log.UserId,
                    log.Action,
                    log.EntityType,
                    log.EntityId,
                    log.Details
                })
                .ToListAsync();

        return JsonSerializer.Serialize(new
        {
            Staff = new
            {
                staff.Id,
                staff.Username,
                staff.Email,
                staff.FullName,
                staff.PasswordHash,
                staff.UserCode,
                staff.Role,
                staff.IsActive,
                staff.OwningFarmAdministratorId,
                staff.TokenVersion,
                staff.RefreshTokenVersion,
                staff.RefreshToken,
                staff.RefreshTokenHash,
                staff.RefreshTokenExpiry,
                staff.CreatedAt,
                staff.UpdatedAt
            },

            Assignment = new
            {
                assignment.Id,
                assignment.StaffUserId,
                assignment.ManagerUserId,
                assignment.FarmingAreaId,
                assignment.AssignedByUserId,
                assignment.CreatedAt,
                assignment.UpdatedAt
            },

            Logs = logs
        });
    }

    /// <summary>
    /// PG-01:
    /// The real service must commit the assignment,
    /// security versions and mandatory audit together.
    /// </summary>
    [Wf01PostgresFact]
    public async Task
        StaffReassignment_ValidRequest_PersistsAtomically()
    {
        var scenario =
            await SeedScenarioAsync();

        // Execute the production service through
        // the real PostgreSQL UnitOfWork.
        await using (var db = CreateContext())
        {
            var uow = new UnitOfWork(db);

            var service =
                new UserAdminService(uow);

            var request =
                new UpdateStaffAssignmentRequest(
                    scenario.TargetAreaId,
                    scenario.TargetManagerId);

            var result =
                await service.UpdateStaffAssignmentAsync(
                    scenario.StaffId,
                    request,
                    UserRole.FarmAdministrator,
                    scenario.AdministratorId);

            Assert.True(result.Success);

            Assert.NotNull(result.Data);

            Assert.Equal(
                scenario.StaffId,
                result.Data!.Id);

            Assert.Equal(
                scenario.TargetAreaId,
                result.Data.FarmingAreaId);

            Assert.Equal(
                scenario.TargetManagerId,
                result.Data.ManagerUserId);

            Assert.Null(
                db.Database.CurrentTransaction);
        }

        // Reload persisted state using a fresh context.
        await using var verify = CreateContext();

        var staff =
            await verify.AppUsers
                .AsNoTracking()
                .SingleAsync(
                    user =>
                        user.Id == scenario.StaffId);

        var assignment =
            await verify.FarmStaffAssignments
                .AsNoTracking()
                .SingleAsync(
                    item =>
                        item.StaffUserId
                            == scenario.StaffId);

        // Assignment identity and historical values.
        Assert.Equal(
            scenario.AssignmentId,
            assignment.Id);

        Assert.Equal(
            scenario.StaffId,
            assignment.StaffUserId);

        Assert.Equal(
            OriginalTimestamp,
            assignment.CreatedAt);

        // Destination assignment.
        Assert.Equal(
            scenario.TargetAreaId,
            assignment.FarmingAreaId);

        Assert.Equal(
            scenario.TargetManagerId,
            assignment.ManagerUserId);

        Assert.Equal(
            scenario.AdministratorId,
            assignment.AssignedByUserId);

        Assert.NotNull(assignment.UpdatedAt);

        Assert.True(
            assignment.UpdatedAt
                > OriginalTimestamp);

        // Employee identity and ownership.
        Assert.Equal(
            scenario.AdministratorId,
            staff.OwningFarmAdministratorId);

        Assert.Equal(
            UserRole.FarmStaff,
            staff.Role);

        Assert.True(staff.IsActive);

        // Session invalidation.
        Assert.Equal(
            OriginalTokenVersion + 1,
            staff.TokenVersion);

        Assert.Equal(
            OriginalRefreshTokenVersion + 1,
            staff.RefreshTokenVersion);

        Assert.Null(staff.RefreshToken);

        Assert.Null(staff.RefreshTokenHash);

        Assert.Null(staff.RefreshTokenExpiry);

        // Mandatory persisted audit.
        var logs =
            await verify.OperationLogs
                .AsNoTracking()
                .Where(
                    log =>
                        log.EntityId
                            == scenario.AssignmentId
                        && log.EntityType
                            == nameof(FarmStaffAssignment)
                        && log.Action == AuditAction)
                .ToListAsync();

        var audit = Assert.Single(logs);

        Assert.Equal(
            scenario.AdministratorId,
            audit.UserId);

        Assert.False(
            string.IsNullOrWhiteSpace(
                audit.Details));

        using var document =
            JsonDocument.Parse(audit.Details!);

        var details =
            document.RootElement;

        Assert.Equal(
            scenario.StaffId,
            details
                .GetProperty("staffUserId")
                .GetGuid());

        Assert.Equal(
            scenario.AdministratorId,
            details
                .GetProperty(
                    "owningFarmAdministratorId")
                .GetGuid());

        var previousAssignment =
            details.GetProperty(
                "previousAssignment");

        Assert.Equal(
            scenario.CurrentAreaId,
            previousAssignment
                .GetProperty("farmingAreaId")
                .GetGuid());

        Assert.Equal(
            scenario.CurrentManagerId,
            previousAssignment
                .GetProperty("managerUserId")
                .GetGuid());

        var newAssignment =
            details.GetProperty("newAssignment");

        Assert.Equal(
            scenario.TargetAreaId,
            newAssignment
                .GetProperty("farmingAreaId")
                .GetGuid());

        Assert.Equal(
            scenario.TargetManagerId,
            newAssignment
                .GetProperty("managerUserId")
                .GetGuid());

        Assert.True(
            details
                .GetProperty("sessionsRevoked")
                .GetBoolean());

        // The old operational area must no longer
        // be accessible to the reassigned Staff.
        var currentUser =
            new Mock<ICurrentUserService>();

        currentUser
            .SetupGet(user => user.UserId)
            .Returns(scenario.StaffId);

        currentUser
            .SetupGet(user => user.IsAuthenticated)
            .Returns(true);

        var scope =
            new FarmAreaScope(
                new UnitOfWork(verify),
                currentUser.Object);

        var allowedAreas =
            await scope.AreaIdsAsync(
                CancellationToken.None);

        Assert.NotNull(allowedAreas);

        Assert.Equal(
            scenario.TargetAreaId,
            Assert.Single(allowedAreas!));

        var denied =
            await Assert.ThrowsAsync<AppException>(
                () => scope.EnsureAsync(
                    scenario.CurrentAreaId,
                    manage: false,
                    ct: CancellationToken.None));

        Assert.Equal(403, denied.StatusCode);

        await scope.EnsureAsync(
            scenario.TargetAreaId,
            manage: false,
            ct: CancellationToken.None);
    }

    /// <summary>
    /// PG-02:
    /// A failure after real database persistence
    /// but before transaction commit must roll
    /// back every mutation.
    /// </summary>
    [Wf01PostgresFact]
    public async Task
        StaffReassignment_PersistenceFailure_RollsBackAllChanges()
    {
        var scenario =
            await SeedScenarioAsync();

        var before =
            await CaptureStateAsync(scenario);

        var failureInterceptor =
            new FailAfterSaveInterceptor();

        await using (
            var db =
                CreateContext(failureInterceptor))
        {
            var uow = new UnitOfWork(db);

            var service =
                new UserAdminService(uow);

            var request =
                new UpdateStaffAssignmentRequest(
                    scenario.TargetAreaId,
                    scenario.TargetManagerId);

            var exception =
                await Assert.ThrowsAsync<
                    InvalidOperationException>(
                    () =>
                        service
                            .UpdateStaffAssignmentAsync(
                                scenario.StaffId,
                                request,
                                UserRole.FarmAdministrator,
                                scenario.AdministratorId));

            Assert.Same(
                failureInterceptor.Failure,
                exception);

            // Prove that the failure happened after
            // real SQL persistence, not before saving.
            Assert.Equal(
                1,
                failureInterceptor.CompletedSaveCount);

            Assert.True(
                failureInterceptor.AffectedEntries >= 3);

            Assert.True(
                failureInterceptor
                    .ObservedActiveTransaction);

            Assert.Null(
                db.Database.CurrentTransaction);

            Assert.Empty(
                db.ChangeTracker.Entries());
        }

        // Compare committed database values through
        // a completely fresh context.
        var after =
            await CaptureStateAsync(scenario);

        Assert.Equal(before, after);

        await using var verify = CreateContext();

        var staff =
            await verify.AppUsers
                .AsNoTracking()
                .SingleAsync(
                    user =>
                        user.Id == scenario.StaffId);

        var assignment =
            await verify.FarmStaffAssignments
                .AsNoTracking()
                .SingleAsync(
                    item =>
                        item.StaffUserId
                            == scenario.StaffId);

        Assert.Equal(
            scenario.AssignmentId,
            assignment.Id);

        Assert.Equal(
            scenario.CurrentAreaId,
            assignment.FarmingAreaId);

        Assert.Equal(
            scenario.CurrentManagerId,
            assignment.ManagerUserId);

        Assert.Equal(
            scenario.AdministratorId,
            staff.OwningFarmAdministratorId);

        Assert.Equal(
            OriginalTokenVersion,
            staff.TokenVersion);

        Assert.Equal(
            OriginalRefreshTokenVersion,
            staff.RefreshTokenVersion);

        Assert.Equal(
            OriginalRefreshToken,
            staff.RefreshToken);

        Assert.Equal(
            scenario.RefreshTokenHash,
            staff.RefreshTokenHash);

        Assert.Equal(
            RefreshExpiry,
            staff.RefreshTokenExpiry);

        Assert.False(
            await verify.OperationLogs
                .AnyAsync(
                    log =>
                        log.EntityId
                            == scenario.AssignmentId
                        && log.Action == AuditAction));
    }

    /// <summary>
/// PG-03B:
/// Losing the separate authorization coordination
/// connection must not allow a stale operational
/// request to commit after Staff reassignment.
/// </summary>
[Wf01PostgresFact]
public async Task
    CoordinationLockLoss_RevokedStaffMustNotCommitStaleMutation()
{
    var scenario =
        await SeedScenarioAsync();

    string originalAreaName;

    await using (var baseline = CreateContext())
    {
        originalAreaName =
            await baseline.FarmingAreas
                .AsNoTracking()
                .Where(area =>
                    area.Id == scenario.CurrentAreaId)
                .Select(area => area.Name)
                .SingleAsync();
    }

    var staleAreaName =
        $"STALE-{Guid.NewGuid():N}";

    var initialAuthorizationPassed = false;

    var lockLossConfirmed = false;

    var reassignmentCompleted = false;

    var staleCommitCompleted = false;

    using var timeout =
        new CancellationTokenSource(
            TimeSpan.FromSeconds(60));

    var ct = timeout.Token;

    await using var staffDb = CreateContext();

    var staffContext =
        CreateAuthenticatedContext(
            scenario.StaffId,
            UserRole.FarmStaff,
            OriginalTokenVersion,
            HttpMethods.Post);

    staffContext.RequestAborted = ct;

    var staffMiddleware =
        new AuthorizationCoordinationMiddleware(
            async _ =>
            {
                var staffUow =
                    new UnitOfWork(staffDb);

                var currentUser =
                    new Mock<ICurrentUserService>();

                currentUser
                    .SetupGet(user => user.UserId)
                    .Returns(scenario.StaffId);

                currentUser
                    .SetupGet(user =>
                        user.IsAuthenticated)
                    .Returns(true);

                var scope =
                    new FarmAreaScope(
                        staffUow,
                        currentUser.Object);

                await using var businessTransaction =
                    await staffDb.Database
                        .BeginTransactionAsync(
                            System.Data.IsolationLevel
                                .ReadCommitted,
                            ct);

                // Verify that the Staff originally
                // has operational access to this Area.
                await scope.EnsureAsync(
                    scenario.CurrentAreaId,
                    manage: false,
                    ct: ct);

                initialAuthorizationPassed = true;

                // Stage a synthetic business mutation
                // using the real relational transaction.
                var area =
                    await staffDb.FarmingAreas
                        .SingleAsync(
                            item =>
                                item.Id ==
                                    scenario.CurrentAreaId,
                            ct);

                area.Name = staleAreaName;

                await staffDb.SaveChangesAsync(ct);

                // The separate coordination connection
                // disappears while the business
                // transaction remains active.
                await TerminateCoordinationConnectionAsync();

                lockLossConfirmed = true;

                // Perform real Staff reassignment
                // through the administrative middleware
                // and production UserAdminService.
                await using var adminDb =
                    CreateContext();

                var adminContext =
                    CreateAuthenticatedContext(
                        scenario.AdministratorId,
                        UserRole.FarmAdministrator,
                        tokenVersion: 0,
                        method: HttpMethods.Put);

                adminContext.RequestAborted = ct;

                var adminMiddleware =
                    new AuthorizationCoordinationMiddleware(
                        async _ =>
                        {
                            var adminService =
                                new UserAdminService(
                                    new UnitOfWork(adminDb));

                            var response =
                                await adminService
                                    .UpdateStaffAssignmentAsync(
                                        scenario.StaffId,
                                        new UpdateStaffAssignmentRequest(
                                            scenario.TargetAreaId,
                                            scenario.TargetManagerId),
                                        UserRole.FarmAdministrator,
                                        scenario.AdministratorId,
                                        ct);

                            Assert.True(response.Success);
                        });

                await adminMiddleware.InvokeAsync(
                    adminContext,
                    adminDb);

                reassignmentCompleted = true;

                // Attempt to commit work authorized
                // under the old Staff assignment.
                await businessTransaction.CommitAsync(ct);

                staleCommitCompleted = true;
            });

    // A middleware disposal failure may occur
    // after the coordination connection is terminated.
    // The committed database state is authoritative.
    var requestFailure =
        await Record.ExceptionAsync(
            () => staffMiddleware.InvokeAsync(
                staffContext,
                staffDb));

    // Verify that the intended failure scenario
    // was actually reached.
    Assert.True(
        initialAuthorizationPassed,
        "Initial Staff authorization did not complete.");

    Assert.True(
        lockLossConfirmed,
        "Coordination connection loss was not reproduced.");

    Assert.True(
        reassignmentCompleted,
        $"Administrative reassignment did not complete. " +
        $"Request failure: {requestFailure}");

    // Reload actual committed database state.
    await using var verify = CreateContext();

    var persistedStaff =
        await verify.AppUsers
            .AsNoTracking()
            .SingleAsync(
                user => user.Id == scenario.StaffId);

    var persistedAssignment =
        await verify.FarmStaffAssignments
            .AsNoTracking()
            .SingleAsync(
                item =>
                    item.StaffUserId == scenario.StaffId);

    var persistedAreaName =
        await verify.FarmingAreas
            .AsNoTracking()
            .Where(area =>
                area.Id == scenario.CurrentAreaId)
            .Select(area => area.Name)
            .SingleAsync();

    // Confirm that authorization was actually revoked.
    Assert.Equal(
        OriginalTokenVersion + 1,
        persistedStaff.TokenVersion);

    Assert.Equal(
        scenario.TargetAreaId,
        persistedAssignment.FarmingAreaId);

    Assert.Equal(
        scenario.TargetManagerId,
        persistedAssignment.ManagerUserId);

    // A failed HTTP operation is insufficient if
    // the unauthorized database mutation committed.
    Assert.True(
        persistedAreaName == originalAreaName,
        "PG-03B SECURITY FAILURE: " +
        "A stale operational mutation was committed " +
        "after Staff authorization was revoked.");

    Assert.False(
        staleCommitCompleted,
        "The stale business transaction completed.");

    Assert.NotNull(requestFailure);
}

    private sealed class FailAfterSaveInterceptor
        : SaveChangesInterceptor
    {
        public InvalidOperationException Failure
        {
            get;
        } = new(
            "Injected failure after PostgreSQL persistence.");

        public int CompletedSaveCount
        {
            get;
            private set;
        }

        public int AffectedEntries
        {
            get;
            private set;
        }

        public bool ObservedActiveTransaction
        {
            get;
            private set;
        }

        public override ValueTask<int>
            SavedChangesAsync(
                SaveChangesCompletedEventData eventData,
                int result,
                CancellationToken cancellationToken = default)
        {
            CompletedSaveCount++;

            AffectedEntries = result;

            ObservedActiveTransaction =
                eventData.Context?
                    .Database.CurrentTransaction
                    is not null;

            throw Failure;
        }
    }
}
