
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace CrabSenseBE.UnitTests.Infrastructure;

public sealed class SerializableTransactionIsolationTests
{
    private static PostgresException CreatePostgresFailure(
        string sqlState)
    {
        return new PostgresException(
            messageText: $"Injected PostgreSQL error {sqlState}.",
            severity: "ERROR",
            invariantSeverity: "ERROR",
            sqlState: sqlState);
    }

    private static void AssertCleanContext(
        SerializableTransactionTestFixture fixture)
    {
        Assert.False(
            fixture.Context
                .HasActiveSerializablePersistenceScope);

        Assert.Null(
            fixture.TransactionManager.CurrentTransaction);

        Assert.Empty(
            fixture.Context.ChangeTracker.Entries());

        fixture.Context
            .EnsurePersistenceContextUsable();

        fixture.Context
            .ThrowIfSerializablePersistenceFailed();
    }

    private static void AssertSingleRollback(
        SerializableTransactionTestFixture fixture)
    {
        var manager = fixture.TransactionManager;

        Assert.Equal(1, manager.BeginCount);
        Assert.Equal(0, manager.CommitCount);
        Assert.Equal(0, manager.SuccessfulCommitCount);
        Assert.Equal(1, manager.RollbackCount);
        Assert.Equal(1, manager.SuccessfulRollbackCount);
        Assert.Equal(1, manager.DisposeCount);

        Assert.Equal(
            CancellationToken.None,
            manager.LastRollbackToken);

        Assert.Equal(
            new[] { "Begin", "Rollback", "Dispose" },
            manager.Events);

        AssertCleanContext(fixture);
    }

    private static void AssertRollbackThenCommit(
        SerializableTransactionTestFixture fixture)
    {
        var manager = fixture.TransactionManager;

        Assert.Equal(2, manager.BeginCount);
        Assert.Equal(1, manager.CommitCount);
        Assert.Equal(1, manager.SuccessfulCommitCount);
        Assert.Equal(1, manager.RollbackCount);
        Assert.Equal(1, manager.SuccessfulRollbackCount);
        Assert.Equal(2, manager.DisposeCount);

        Assert.Null(manager.CurrentTransaction);

        Assert.False(
            fixture.Context
                .HasActiveSerializablePersistenceScope);

        Assert.Equal(
            new[]
            {
                "Begin",
                "Rollback",
                "Dispose",
                "Begin",
                "Commit",
                "Dispose"
            },
            manager.Events);

        fixture.Context
            .EnsurePersistenceContextUsable();

        fixture.Context
            .ThrowIfSerializablePersistenceFailed();
    }


[Fact]
public async Task BusinessFailure_HealthyRollbackAllowsNextOperation()
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var originalFailure =
        new InvalidOperationException(
            "Injected business operation failure.");

    var failedUser =
        SerializableTransactionTestFixture.CreateUser();

    var actualFailure =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync<bool>(
                    ct =>
                    {
                        fixture.Context.AppUsers.Add(
                            failedUser);

                        throw originalFailure;
                    }));

    Assert.Same(
        originalFailure,
        actualFailure);

    AssertSingleRollback(fixture);

    Assert.Equal(
        EntityState.Detached,
        fixture.Context.Entry(failedUser).State);

    var successfulUser =
        SerializableTransactionTestFixture.CreateUser();

    var result =
        await fixture.UnitOfWork.ExecuteSerializableAsync(
            async ct =>
            {
                Assert.Empty(
                    fixture.Context.ChangeTracker.Entries());

                await fixture.UnitOfWork.Users.AddAsync(
                    successfulUser,
                    ct);

                var affected =
                    await fixture.UnitOfWork
                        .SaveChangesAsync(ct);

                Assert.Equal(1, affected);

                return successfulUser.Id;
            });

    Assert.Equal(
        successfulUser.Id,
        result);

    Assert.Equal(
        1,
        fixture.SaveInterceptor.AttemptCount);

    Assert.Equal(
        1,
        fixture.SaveInterceptor.SuccessfulSaveCount);

    AssertRollbackThenCommit(fixture);
}



[Theory]
[InlineData(false)]
[InlineData(true)]
public async Task PersistenceFailure_HealthyRollbackAllowsNextOperation(
    bool swallowFailure)
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var originalFailure =
        new InvalidOperationException(
            "Injected first transaction save failure.");

    fixture.SaveInterceptor.Failure =
        originalFailure;

    var actualFailure =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync(
                    async ct =>
                    {
                        fixture.Context.AppUsers.Add(
                            SerializableTransactionTestFixture
                                .CreateUser());

                        if (swallowFailure)
                        {
                            var saveFailure =
                                await Assert.ThrowsAsync<
                                    InvalidOperationException>(
                                    () => fixture.UnitOfWork
                                        .SaveChangesAsync(ct));

                            Assert.Same(
                                originalFailure,
                                saveFailure);

                            fixture.Context.ChangeTracker
                                .Clear();
                        }
                        else
                        {
                            await fixture.UnitOfWork
                                .SaveChangesAsync(ct);
                        }

                        return true;
                    }));

    Assert.Same(
        originalFailure,
        actualFailure);

    AssertSingleRollback(fixture);

    fixture.SaveInterceptor.Failure = null;

    var result =
        await fixture.UnitOfWork.ExecuteSerializableAsync(
            async ct =>
            {
                fixture.Context
                    .ThrowIfSerializablePersistenceFailed();

                fixture.Context.AppUsers.Add(
                    SerializableTransactionTestFixture
                        .CreateUser());

                await fixture.UnitOfWork
                    .SaveChangesAsync(ct);

                return true;
            });

    Assert.True(result);

    Assert.Equal(
        2,
        fixture.SaveInterceptor.AttemptCount);

    Assert.Equal(
        1,
        fixture.SaveInterceptor.SuccessfulSaveCount);

    AssertRollbackThenCommit(fixture);
}



[Fact]
public async Task HealthyRollback_AllowsLaterNonTransactionalSave()
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var originalFailure =
        new InvalidOperationException(
            "Injected persistence failure.");

    fixture.SaveInterceptor.Failure =
        originalFailure;

    var actualFailure =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync(
                    async ct =>
                    {
                        await fixture.UnitOfWork
                            .SaveChangesAsync(ct);

                        return true;
                    }));

    Assert.Same(
        originalFailure,
        actualFailure);

    AssertSingleRollback(fixture);

    fixture.SaveInterceptor.Failure = null;

    var user =
        SerializableTransactionTestFixture.CreateUser();

    fixture.Context.AppUsers.Add(user);

    var affected =
        await fixture.UnitOfWork.SaveChangesAsync();

    Assert.Equal(1, affected);

    Assert.Equal(
        2,
        fixture.SaveInterceptor.AttemptCount);

    Assert.Equal(
        1,
        fixture.SaveInterceptor.SuccessfulSaveCount);

    Assert.Equal(
        1,
        fixture.TransactionManager.BeginCount);

    Assert.Equal(
        0,
        fixture.TransactionManager.CommitCount);

    Assert.Equal(
        EntityState.Unchanged,
        fixture.Context.Entry(user).State);

    Assert.False(
        fixture.Context
            .HasActiveSerializablePersistenceScope);
}



[Fact]
public async Task HealthyRollback_AnotherUnitOfWorkCanReuseContext()
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var originalFailure =
        new InvalidOperationException(
            "Injected operation failure.");

    var actualFailure =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync<bool>(
                    ct => throw originalFailure));

    Assert.Same(
        originalFailure,
        actualFailure);

    AssertSingleRollback(fixture);

    var anotherUnitOfWork =
        new UnitOfWork(fixture.Context);

    var result =
        await anotherUnitOfWork.ExecuteSerializableAsync(
            async ct =>
            {
                await anotherUnitOfWork.Users.AddAsync(
                    SerializableTransactionTestFixture
                        .CreateUser(),
                    ct);

                await anotherUnitOfWork
                    .SaveChangesAsync(ct);

                return true;
            });

    Assert.True(result);

    AssertRollbackThenCommit(fixture);
}



[Fact]
public async Task ActivePersistenceFailure_DoesNotAffectIndependentContext()
{
    using var failedFixture =
        new SerializableTransactionTestFixture();

    using var healthyFixture =
        new SerializableTransactionTestFixture();

    Assert.NotSame(
        failedFixture.Context,
        healthyFixture.Context);

    Assert.NotSame(
        failedFixture.TransactionManager,
        healthyFixture.TransactionManager);

    var originalFailure =
        new InvalidOperationException(
            "Injected failure in first context.");

    failedFixture.SaveInterceptor.Failure =
        originalFailure;

    var actualFailure =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => failedFixture.UnitOfWork
                .ExecuteSerializableAsync(
                    async failedCt =>
                    {
                        var saveFailure =
                            await Assert.ThrowsAsync<
                                InvalidOperationException>(
                                () => failedFixture.UnitOfWork
                                    .SaveChangesAsync(failedCt));

                        Assert.Same(
                            originalFailure,
                            saveFailure);

                        Assert.True(
                            failedFixture.Context
                                .HasActiveSerializablePersistenceScope);

                        var healthyResult =
                            await healthyFixture.UnitOfWork
                                .ExecuteSerializableAsync(
                                    async healthyCt =>
                                    {
                                        healthyFixture.Context
                                            .AppUsers.Add(
                                                SerializableTransactionTestFixture
                                                    .CreateUser());

                                        await healthyFixture
                                            .UnitOfWork
                                            .SaveChangesAsync(
                                                healthyCt);

                                        return true;
                                    });

                        Assert.True(healthyResult);

                        Assert.Equal(
                            1,
                            healthyFixture.TransactionManager
                                .SuccessfulCommitCount);

                        Assert.Equal(
                            0,
                            failedFixture.TransactionManager
                                .CommitCount);

                        return true;
                    }));

    Assert.Same(
        originalFailure,
        actualFailure);

    AssertSingleRollback(failedFixture);

    Assert.Equal(
        1,
        healthyFixture.TransactionManager.BeginCount);

    Assert.Equal(
        1,
        healthyFixture.TransactionManager
            .SuccessfulCommitCount);

    Assert.Equal(
        0,
        healthyFixture.TransactionManager.RollbackCount);

    Assert.Equal(
        1,
        healthyFixture.TransactionManager.DisposeCount);

    Assert.False(
        healthyFixture.Context
            .HasActiveSerializablePersistenceScope);
}



[Theory]
[InlineData("Rollback")]
[InlineData("Commit")]
[InlineData("Dispose")]
public async Task PoisonedContext_DoesNotAffectIndependentContext(
    string failurePhase)
{
    using var failedFixture =
        new SerializableTransactionTestFixture();

    using var healthyFixture =
        new SerializableTransactionTestFixture();

    var cleanupFailure =
        new IOException(
            $"Injected {failurePhase} failure.");

    switch (failurePhase)
    {
        case "Rollback":
            failedFixture.TransactionManager.RollbackFailure =
                cleanupFailure;

            var operationFailure =
                new InvalidOperationException(
                    "Original operation failure.");

            var actualOperationFailure =
                await Assert.ThrowsAsync<
                    InvalidOperationException>(
                    () => failedFixture.UnitOfWork
                        .ExecuteSerializableAsync<bool>(
                            ct => throw operationFailure));

            Assert.Same(
                operationFailure,
                actualOperationFailure);

            break;

        case "Commit":
            failedFixture.TransactionManager.CommitFailure =
                cleanupFailure;

            var actualCommitFailure =
                await Assert.ThrowsAsync<IOException>(
                    () => failedFixture.UnitOfWork
                        .ExecuteSerializableAsync(
                            ct => Task.FromResult(true)));

            Assert.Same(
                cleanupFailure,
                actualCommitFailure);

            break;

        case "Dispose":
            failedFixture.TransactionManager.DisposeFailure =
                cleanupFailure;

            var actualDisposalFailure =
                await Assert.ThrowsAsync<
                    InvalidOperationException>(
                    () => failedFixture.UnitOfWork
                        .ExecuteSerializableAsync(
                            ct => Task.FromResult(true)));

            Assert.Same(
                cleanupFailure,
                actualDisposalFailure.InnerException);

            break;

        default:
            throw new ArgumentOutOfRangeException(
                nameof(failurePhase));
    }

    Assert.Throws<InvalidOperationException>(
        () => failedFixture.Context
            .EnsurePersistenceContextUsable());

    healthyFixture.Context
        .EnsurePersistenceContextUsable();

    var healthyResult =
        await healthyFixture.UnitOfWork
            .ExecuteSerializableAsync(
                async ct =>
                {
                    healthyFixture.Context.AppUsers.Add(
                        SerializableTransactionTestFixture
                            .CreateUser());

                    await healthyFixture.UnitOfWork
                        .SaveChangesAsync(ct);

                    return true;
                });

    Assert.True(healthyResult);

    Assert.Equal(
        1,
        healthyFixture.TransactionManager.BeginCount);

    Assert.Equal(
        1,
        healthyFixture.TransactionManager
            .SuccessfulCommitCount);

    Assert.Equal(
        0,
        healthyFixture.TransactionManager.RollbackCount);

    Assert.Equal(
        1,
        healthyFixture.TransactionManager.DisposeCount);

    Assert.Equal(
        1,
        healthyFixture.SaveInterceptor
            .SuccessfulSaveCount);

    Assert.False(
        healthyFixture.Context
            .HasActiveSerializablePersistenceScope);

    // A healthy transaction on another context must
    // not restore the poisoned context.
    Assert.Throws<InvalidOperationException>(
        () => failedFixture.Context
            .EnsurePersistenceContextUsable());
}



[Fact]
public async Task IndependentContexts_MaintainSeparateTransactionState()
{
    using var firstFixture =
        new SerializableTransactionTestFixture();

    using var secondFixture =
        new SerializableTransactionTestFixture();

    var firstResult =
        await firstFixture.UnitOfWork
            .ExecuteSerializableAsync(
                async firstCt =>
                {
                    Assert.True(
                        firstFixture.Context
                            .HasActiveSerializablePersistenceScope);

                    Assert.False(
                        secondFixture.Context
                            .HasActiveSerializablePersistenceScope);

                    var secondResult =
                        await secondFixture.UnitOfWork
                            .ExecuteSerializableAsync(
                                secondCt =>
                                {
                                    Assert.True(
                                        secondFixture.Context
                                            .HasActiveSerializablePersistenceScope);

                                    Assert.True(
                                        firstFixture.Context
                                            .HasActiveSerializablePersistenceScope);

                                    return Task.FromResult(
                                        "second-context");
                                });

                    Assert.Equal(
                        "second-context",
                        secondResult);

                    Assert.False(
                        secondFixture.Context
                            .HasActiveSerializablePersistenceScope);

                    Assert.True(
                        firstFixture.Context
                            .HasActiveSerializablePersistenceScope);

                    return "first-context";
                });

    Assert.Equal(
        "first-context",
        firstResult);

    Assert.Equal(
        1,
        firstFixture.TransactionManager.BeginCount);

    Assert.Equal(
        1,
        secondFixture.TransactionManager.BeginCount);

    Assert.Equal(
        1,
        firstFixture.TransactionManager
            .SuccessfulCommitCount);

    Assert.Equal(
        1,
        secondFixture.TransactionManager
            .SuccessfulCommitCount);

    Assert.Equal(
        0,
        firstFixture.TransactionManager.RollbackCount);

    Assert.Equal(
        0,
        secondFixture.TransactionManager.RollbackCount);

    Assert.Equal(
        1,
        firstFixture.TransactionManager.DisposeCount);

    Assert.Equal(
        1,
        secondFixture.TransactionManager.DisposeCount);

    AssertCleanContext(firstFixture);

    AssertCleanContext(secondFixture);
}



[Theory]
[InlineData("40001", 1)]
[InlineData("40001", 2)]
[InlineData("40001", 3)]
[InlineData("40P01", 1)]
[InlineData("40P01", 2)]
[InlineData("40P01", 3)]
public async Task WrappedPostgresConflict_PreservesExceptionChain(
    string sqlState,
    int wrapperDepth)
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var postgresFailure =
        CreatePostgresFailure(sqlState);

    Exception originalFailure =
        postgresFailure;

    for (var index = 0;
        index < wrapperDepth;
        index++)
    {
        originalFailure =
            new DbUpdateException(
                $"Injected wrapper {index + 1}.",
                originalFailure);
    }

    fixture.SaveInterceptor.Failure =
        originalFailure;

    var actualFailure =
        await Assert.ThrowsAsync<
            DbUpdateConcurrencyException>(
                () => fixture.UnitOfWork
                    .ExecuteSerializableAsync(
                        async ct =>
                        {
                            await fixture.UnitOfWork
                                .SaveChangesAsync(ct);

                            return true;
                        }));

    Assert.Same(
        originalFailure,
        actualFailure.InnerException);

    Exception? current =
        actualFailure.InnerException;

    for (var index = 0;
        index < wrapperDepth;
        index++)
    {
        Assert.IsType<DbUpdateException>(
            current);

        current = current!.InnerException;
    }

    Assert.Same(
        postgresFailure,
        current);

    Assert.Equal(
        sqlState,
        postgresFailure.SqlState);

    AssertSingleRollback(fixture);
}



[Theory]
[InlineData("40001")]
[InlineData("40P01")]
public async Task WrappedSwallowedConflict_IsMappedAfterCallbackReturns(string sqlState)
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var postgresFailure =
        CreatePostgresFailure(sqlState);

    var originalFailure =
        new DbUpdateException(
            "Injected wrapped persistence failure.",
            postgresFailure);

    fixture.SaveInterceptor.Failure =
        originalFailure;

    var callbackReachedEnd = false;

    var actualFailure =
        await Assert.ThrowsAsync<
            DbUpdateConcurrencyException>(
                () => fixture.UnitOfWork
                    .ExecuteSerializableAsync(
                        async ct =>
                        {
                            var saveFailure =
                                await Assert.ThrowsAsync<
                                    DbUpdateException>(
                                    () => fixture.UnitOfWork
                                        .SaveChangesAsync(ct));

                            Assert.Same(
                                originalFailure,
                                saveFailure);

                            fixture.Context.ChangeTracker
                                .Clear();

                            Assert.False(
                                fixture.Context.ChangeTracker
                                    .HasChanges());

                            callbackReachedEnd = true;

                            return true;
                        }));

    Assert.True(callbackReachedEnd);

    Assert.Same(
        originalFailure,
        actualFailure.InnerException);

    Assert.Same(
        postgresFailure,
        actualFailure.InnerException!
            .InnerException);

    AssertSingleRollback(fixture);
}



[Theory]
[InlineData("23505")]
[InlineData("23503")]
[InlineData("23502")]
[InlineData("23514")]
[InlineData("57014")]
public async Task NonConcurrencyPostgresFailure_IsNotRemapped(
    string sqlState)
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var originalFailure =
        CreatePostgresFailure(sqlState);

    fixture.SaveInterceptor.Failure =
        originalFailure;

    var actualFailure =
        await Assert.ThrowsAsync<PostgresException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync(
                    async ct =>
                    {
                        await fixture.UnitOfWork
                            .SaveChangesAsync(ct);

                        return true;
                    }));

    Assert.Same(
        originalFailure,
        actualFailure);

    Assert.Equal(
        sqlState,
        actualFailure.SqlState);

    AssertSingleRollback(fixture);
}



[Theory]
[InlineData("23505")]
[InlineData("23503")]
[InlineData("23514")]
public async Task WrappedNonConcurrencyFailure_PreservesOriginalWrapper(
    string sqlState)
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var postgresFailure =
        CreatePostgresFailure(sqlState);

    var originalFailure =
        new DbUpdateException(
            "Injected constraint failure.",
            postgresFailure);

    fixture.SaveInterceptor.Failure =
        originalFailure;

    var actualFailure =
        await Assert.ThrowsAsync<DbUpdateException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync(
                    async ct =>
                    {
                        await fixture.UnitOfWork
                            .SaveChangesAsync(ct);

                        return true;
                    }));

    Assert.Same(
        originalFailure,
        actualFailure);

    Assert.Same(
        postgresFailure,
        actualFailure.InnerException);

    Assert.Equal(
        sqlState,
        postgresFailure.SqlState);

    AssertSingleRollback(fixture);
}



[Theory]
[InlineData("40001")]
[InlineData("40P01")]
public async Task ConflictLikeErrorMessage_DoesNotTriggerProviderMapping(
    string sqlState)
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var originalFailure =
        new InvalidOperationException(
            $"Injected error containing SQLSTATE {sqlState}.");

    var actualFailure =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync<bool>(
                    ct => throw originalFailure));

    Assert.Same(
        originalFailure,
        actualFailure);

    AssertSingleRollback(fixture);
}



[Theory]
[InlineData(false)]
[InlineData(true)]
public async Task ExistingConcurrencyException_IsPreserved(
    bool swallowFailure)
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var originalFailure =
        new DbUpdateConcurrencyException(
            "Injected EF optimistic concurrency failure.");

    fixture.SaveInterceptor.Failure =
        originalFailure;

    var actualFailure =
        await Assert.ThrowsAsync<
            DbUpdateConcurrencyException>(
                () => fixture.UnitOfWork
                    .ExecuteSerializableAsync(
                        async ct =>
                        {
                            if (swallowFailure)
                            {
                                var saveFailure =
                                    await Assert.ThrowsAsync<
                                        DbUpdateConcurrencyException>(
                                        () => fixture.UnitOfWork
                                            .SaveChangesAsync(ct));

                                Assert.Same(
                                    originalFailure,
                                    saveFailure);

                                fixture.Context.ChangeTracker
                                    .Clear();
                            }
                            else
                            {
                                await fixture.UnitOfWork
                                    .SaveChangesAsync(ct);
                            }

                            return true;
                        }));

    Assert.Same(
        originalFailure,
        actualFailure);

    AssertSingleRollback(fixture);
}



[Fact]
public async Task ExistingConcurrencyFailure_HealthyRollbackAllowsFreshOperation()
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var originalFailure =
        new DbUpdateConcurrencyException(
            "Injected optimistic concurrency failure.");

    fixture.SaveInterceptor.Failure =
        originalFailure;

    var actualFailure =
        await Assert.ThrowsAsync<
            DbUpdateConcurrencyException>(
                () => fixture.UnitOfWork
                    .ExecuteSerializableAsync(
                        async ct =>
                        {
                            await fixture.UnitOfWork
                                .SaveChangesAsync(ct);

                            return true;
                        }));

    Assert.Same(
        originalFailure,
        actualFailure);

    AssertSingleRollback(fixture);

    fixture.SaveInterceptor.Failure = null;

    var freshResult =
        await fixture.UnitOfWork.ExecuteSerializableAsync(
            async ct =>
            {
                fixture.Context.AppUsers.Add(
                    SerializableTransactionTestFixture
                        .CreateUser());

                await fixture.UnitOfWork
                    .SaveChangesAsync(ct);

                return true;
            });

    Assert.True(freshResult);

    AssertRollbackThenCommit(fixture);
}



[Theory]
[InlineData("40001")]
[InlineData("40P01")]
public async Task CommitConflict_IsMappedAndPreventsContextReuse(
    string sqlState)
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var postgresFailure =
        CreatePostgresFailure(sqlState);

    fixture.TransactionManager.CommitFailure =
        postgresFailure;

    var callbackCount = 0;

    var actualFailure =
        await Assert.ThrowsAsync<
            DbUpdateConcurrencyException>(
                () => fixture.UnitOfWork
                    .ExecuteSerializableAsync(
                        async ct =>
                        {
                            callbackCount++;

                            fixture.Context.AppUsers.Add(
                                SerializableTransactionTestFixture
                                    .CreateUser());

                            await fixture.UnitOfWork
                                .SaveChangesAsync(ct);

                            return true;
                        }));

    Assert.Equal(1, callbackCount);

    Assert.Same(
        postgresFailure,
        actualFailure.InnerException);

    Assert.Equal(
        sqlState,
        postgresFailure.SqlState);

    var manager =
        fixture.TransactionManager;

    Assert.Equal(1, manager.BeginCount);
    Assert.Equal(1, manager.CommitCount);
    Assert.Equal(0, manager.SuccessfulCommitCount);
    Assert.Equal(1, manager.RollbackCount);
    Assert.Equal(1, manager.SuccessfulRollbackCount);
    Assert.Equal(1, manager.DisposeCount);

    Assert.Equal(
        new[]
        {
            "Begin",
            "Commit",
            "Rollback",
            "Dispose"
        },
        manager.Events);

    Assert.False(
        fixture.Context
            .HasActiveSerializablePersistenceScope);

    Assert.Empty(
        fixture.Context.ChangeTracker.Entries());

    Assert.Throws<InvalidOperationException>(
        () => fixture.Context
            .EnsurePersistenceContextUsable());

    fixture.TransactionManager.CommitFailure = null;

    var nextCallbackExecuted = false;

    await Assert.ThrowsAsync<InvalidOperationException>(
        () => fixture.UnitOfWork
            .ExecuteSerializableAsync(
                ct =>
                {
                    nextCallbackExecuted = true;

                    return Task.FromResult(true);
                }));

    Assert.False(nextCallbackExecuted);

    Assert.Equal(
        1,
        manager.BeginCount);
}



[Theory]
[InlineData("40001")]
[InlineData("40P01")]
public async Task BeginConflict_IsMappedWithoutExecutingCallback(
    string sqlState)
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var postgresFailure =
        CreatePostgresFailure(sqlState);

    fixture.TransactionManager.BeginFailure =
        postgresFailure;

    var callbackExecuted = false;

    var actualFailure =
        await Assert.ThrowsAsync<
            DbUpdateConcurrencyException>(
                () => fixture.UnitOfWork
                    .ExecuteSerializableAsync(
                        ct =>
                        {
                            callbackExecuted = true;

                            return Task.FromResult(true);
                        }));

    Assert.False(callbackExecuted);

    // NpgsqlExecutionStrategy wraps transient PostgreSQL
    // failures before they reach the UnitOfWork.
    var executionStrategyFailure =
        Assert.IsType<InvalidOperationException>(
            actualFailure.InnerException);

    // The original PostgreSQL exception must remain
    // available inside the execution strategy wrapper.
    var originalPostgresFailure =
        Assert.IsType<PostgresException>(
            executionStrategyFailure.InnerException);

    Assert.Same(
        postgresFailure,
        originalPostgresFailure);

    Assert.Equal(
        sqlState,
        originalPostgresFailure.SqlState);

    Assert.Equal(
        1,
        fixture.TransactionManager.BeginCount);

    Assert.Equal(
        0,
        fixture.TransactionManager.CommitCount);

    Assert.Equal(
        0,
        fixture.TransactionManager.RollbackCount);

    Assert.Equal(
        0,
        fixture.TransactionManager.DisposeCount);

    Assert.Equal(
        new[] { "Begin" },
        fixture.TransactionManager.Events);

    AssertCleanContext(fixture);
}



[Fact]
public async Task ConsecutiveFailedTransactions_PreserveIndependentFailures()
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var firstFailure =
        new InvalidOperationException(
            "First transaction failure.");

    var secondFailure =
        new InvalidOperationException(
            "Second transaction failure.");

    fixture.SaveInterceptor.Failure =
        firstFailure;

    var firstResult =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync(
                    async ct =>
                    {
                        await fixture.UnitOfWork
                            .SaveChangesAsync(ct);

                        return true;
                    }));

    Assert.Same(
        firstFailure,
        firstResult);

    AssertCleanContext(fixture);

    fixture.SaveInterceptor.Failure =
        secondFailure;

    var secondResult =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync(
                    async ct =>
                    {
                        var saveFailure =
                            await Assert.ThrowsAsync<
                                InvalidOperationException>(
                                () => fixture.UnitOfWork
                                    .SaveChangesAsync(ct));

                        Assert.Same(
                            secondFailure,
                            saveFailure);

                        fixture.Context.ChangeTracker
                            .Clear();

                        return true;
                    }));

    Assert.Same(
        secondFailure,
        secondResult);

    Assert.NotSame(
        firstFailure,
        secondResult);

    Assert.Equal(
        2,
        fixture.TransactionManager.BeginCount);

    Assert.Equal(
        0,
        fixture.TransactionManager.CommitCount);

    Assert.Equal(
        2,
        fixture.TransactionManager.RollbackCount);

    Assert.Equal(
        2,
        fixture.TransactionManager.DisposeCount);

    Assert.Equal(
        2,
        fixture.SaveInterceptor.AttemptCount);

    AssertCleanContext(fixture);

    fixture.SaveInterceptor.Failure = null;

    var healthyResult =
        await fixture.UnitOfWork.ExecuteSerializableAsync(
            async ct =>
            {
                fixture.Context.AppUsers.Add(
                    SerializableTransactionTestFixture
                        .CreateUser());

                await fixture.UnitOfWork
                    .SaveChangesAsync(ct);

                return true;
            });

    Assert.True(healthyResult);

    Assert.Equal(
        3,
        fixture.TransactionManager.BeginCount);

    Assert.Equal(
        1,
        fixture.TransactionManager
            .SuccessfulCommitCount);

    Assert.Equal(
        2,
        fixture.TransactionManager.RollbackCount);

    Assert.Equal(
        3,
        fixture.TransactionManager.DisposeCount);

    Assert.Equal(
        3,
        fixture.SaveInterceptor.AttemptCount);

    Assert.Equal(
        1,
        fixture.SaveInterceptor.SuccessfulSaveCount);

    Assert.Equal(
        new[]
        {
            "Begin",
            "Rollback",
            "Dispose",
            "Begin",
            "Rollback",
            "Dispose",
            "Begin",
            "Commit",
            "Dispose"
        },
        fixture.TransactionManager.Events);

    Assert.False(
        fixture.Context
            .HasActiveSerializablePersistenceScope);
}



}
