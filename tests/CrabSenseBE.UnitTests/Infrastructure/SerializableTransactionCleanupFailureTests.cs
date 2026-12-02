
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace CrabSenseBE.UnitTests.Infrastructure;

public sealed class SerializableTransactionCleanupFailureTests
{
    private const string RollbackFailureKey =
        "CrabSense.TransactionCleanup.Rollback";

    private const string DisposeFailureKey =
        "CrabSense.TransactionCleanup.Dispose";

    private const string TrackerFailureKey =
        "CrabSense.TransactionCleanup.ChangeTrackerClear";

    private static void AssertPersistenceScopeEnded(
        SerializableTransactionTestFixture fixture)
    {
        Assert.False(
            fixture.Context
                .HasActiveSerializablePersistenceScope);
    }

    private static void AssertTransactionCounts(
        SerializableTransactionTestFixture fixture,
        int begin,
        int commit,
        int successfulCommit,
        int rollback,
        int successfulRollback,
        int dispose)
    {
        var manager = fixture.TransactionManager;

        Assert.Equal(begin, manager.BeginCount);
        Assert.Equal(commit, manager.CommitCount);

        Assert.Equal(
            successfulCommit,
            manager.SuccessfulCommitCount);

        Assert.Equal(rollback, manager.RollbackCount);

        Assert.Equal(
            successfulRollback,
            manager.SuccessfulRollbackCount);

        Assert.Equal(dispose, manager.DisposeCount);
    }

    private static async Task AssertContextPoisonedAsync(
        SerializableTransactionTestFixture fixture)
    {
        AssertPersistenceScopeEnded(fixture);

        Assert.Throws<InvalidOperationException>(
            () => fixture.Context
                .EnsurePersistenceContextUsable());

        var originalBeginCount =
            fixture.TransactionManager.BeginCount;

        var originalSaveCount =
            fixture.SaveInterceptor.AttemptCount;

        var callbackExecuted = false;

        var transactionFailure =
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => fixture.UnitOfWork
                    .ExecuteSerializableAsync(
                        ct =>
                        {
                            callbackExecuted = true;

                            return Task.FromResult(true);
                        }));

        Assert.Contains(
            "transaction cleanup failure",
            transactionFailure.Message);

        Assert.False(callbackExecuted);

        Assert.Equal(
            originalBeginCount,
            fixture.TransactionManager.BeginCount);

        var persistenceFailure =
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => fixture.UnitOfWork
                    .SaveChangesAsync());

        Assert.Contains(
            "transaction cleanup failure",
            persistenceFailure.Message);

        Assert.Equal(
            originalSaveCount,
            fixture.SaveInterceptor.AttemptCount);
    }


[Fact]
public async Task RollbackFailure_PreservesOriginalCallbackException()
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var originalFailure =
        new InvalidOperationException(
            "Original operation failure.");

    var rollbackFailure =
        new IOException(
            "Injected rollback failure.");

    fixture.TransactionManager.RollbackFailure =
        rollbackFailure;

    var actualFailure =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync<bool>(
                    ct =>
                    {
                        fixture.Context.AppUsers.Add(
                            SerializableTransactionTestFixture
                                .CreateUser());

                        throw originalFailure;
                    }));

    Assert.Same(
        originalFailure,
        actualFailure);

    Assert.Same(
        rollbackFailure,
        actualFailure.Data[RollbackFailureKey]);

    AssertTransactionCounts(
        fixture,
        begin: 1,
        commit: 0,
        successfulCommit: 0,
        rollback: 1,
        successfulRollback: 0,
        dispose: 1);

    Assert.Equal(
        new[] { "Begin", "Rollback", "Dispose" },
        fixture.TransactionManager.Events);

    Assert.Empty(
        fixture.Context.ChangeTracker.Entries());

    AssertPersistenceScopeEnded(fixture);

    Assert.Equal(
        CancellationToken.None,
        fixture.TransactionManager.LastRollbackToken);

    await AssertContextPoisonedAsync(fixture);
}


[Theory]
[InlineData(false)]
[InlineData(true)]
public async Task RollbackFailure_PreservesOriginalPersistenceException(
    bool swallowSaveFailure)
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var originalFailure =
        new InvalidOperationException(
            "Original SaveChanges failure.");

    var rollbackFailure =
        new IOException(
            "Injected rollback failure.");

    fixture.SaveInterceptor.Failure =
        originalFailure;

    fixture.TransactionManager.RollbackFailure =
        rollbackFailure;

    var actualFailure =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync(
                    async ct =>
                    {
                        if (swallowSaveFailure)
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

                            Assert.False(
                                fixture.Context.ChangeTracker
                                    .HasChanges());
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

    Assert.Same(
        rollbackFailure,
        actualFailure.Data[RollbackFailureKey]);

    Assert.Equal(
        1,
        fixture.SaveInterceptor.AttemptCount);

    AssertTransactionCounts(
        fixture,
        begin: 1,
        commit: 0,
        successfulCommit: 0,
        rollback: 1,
        successfulRollback: 0,
        dispose: 1);

    Assert.Empty(
        fixture.Context.ChangeTracker.Entries());

    await AssertContextPoisonedAsync(fixture);
}


[Fact]
public async Task DisposalFailure_AfterRollbackPreservesOriginalException()
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var originalFailure =
        new InvalidOperationException(
            "Original operation failure.");

    var disposalFailure =
        new IOException(
            "Injected transaction disposal failure.");

    fixture.TransactionManager.DisposeFailure =
        disposalFailure;

    var actualFailure =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync<bool>(
                    ct => throw originalFailure));

    Assert.Same(
        originalFailure,
        actualFailure);

    Assert.Same(
        disposalFailure,
        actualFailure.Data[DisposeFailureKey]);

    Assert.False(
        actualFailure.Data.Contains(
            RollbackFailureKey));

    AssertTransactionCounts(
        fixture,
        begin: 1,
        commit: 0,
        successfulCommit: 0,
        rollback: 1,
        successfulRollback: 1,
        dispose: 1);

    Assert.Equal(
        new[] { "Begin", "Rollback", "Dispose" },
        fixture.TransactionManager.Events);

    Assert.Empty(
        fixture.Context.ChangeTracker.Entries());

    await AssertContextPoisonedAsync(fixture);
}



[Fact]
public async Task MultipleCleanupFailures_PreserveAllDiagnostics()
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var originalFailure =
        new InvalidOperationException(
            "Original operation failure.");

    var rollbackFailure =
        new IOException(
            "Injected rollback failure.");

    var disposalFailure =
        new InvalidOperationException(
            "Injected disposal failure.");

    fixture.TransactionManager.RollbackFailure =
        rollbackFailure;

    fixture.TransactionManager.DisposeFailure =
        disposalFailure;

    var actualFailure =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync<bool>(
                    ct => throw originalFailure));

    Assert.Same(
        originalFailure,
        actualFailure);

    Assert.Same(
        rollbackFailure,
        actualFailure.Data[RollbackFailureKey]);

    Assert.Same(
        disposalFailure,
        actualFailure.Data[DisposeFailureKey]);

    AssertTransactionCounts(
        fixture,
        begin: 1,
        commit: 0,
        successfulCommit: 0,
        rollback: 1,
        successfulRollback: 0,
        dispose: 1);

    Assert.Equal(
        new[] { "Begin", "Rollback", "Dispose" },
        fixture.TransactionManager.Events);

    await AssertContextPoisonedAsync(fixture);
}



[Fact]
public async Task CommitFailure_PreventsSuccessfulResult()
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var commitFailure =
        new IOException(
            "Injected transaction commit failure.");

    fixture.TransactionManager.CommitFailure =
        commitFailure;

    var callbackCount = 0;

    var actualFailure =
        await Assert.ThrowsAsync<IOException>(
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

                        return "successful-callback";
                    }));

    Assert.Same(
        commitFailure,
        actualFailure);

    Assert.Equal(1, callbackCount);

    Assert.Equal(
        1,
        fixture.SaveInterceptor.SuccessfulSaveCount);

    AssertTransactionCounts(
        fixture,
        begin: 1,
        commit: 1,
        successfulCommit: 0,
        rollback: 1,
        successfulRollback: 1,
        dispose: 1);

    Assert.Equal(
        new[]
        {
            "Begin",
            "Commit",
            "Rollback",
            "Dispose"
        },
        fixture.TransactionManager.Events);

    Assert.Empty(
        fixture.Context.ChangeTracker.Entries());

    await AssertContextPoisonedAsync(fixture);
}



[Theory]
[InlineData(true, false)]
[InlineData(false, true)]
[InlineData(true, true)]
public async Task CommitFailure_WithCleanupFailuresPreservesPrimaryException(
    bool failRollback,
    bool failDispose)
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var commitFailure =
        new IOException(
            "Injected commit failure.");

    var rollbackFailure =
        new InvalidOperationException(
            "Injected rollback failure.");

    var disposalFailure =
        new InvalidOperationException(
            "Injected disposal failure.");

    fixture.TransactionManager.CommitFailure =
        commitFailure;

    fixture.TransactionManager.RollbackFailure =
        failRollback
            ? rollbackFailure
            : null;

    fixture.TransactionManager.DisposeFailure =
        failDispose
            ? disposalFailure
            : null;

    var actualFailure =
        await Assert.ThrowsAsync<IOException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync(
                    ct => Task.FromResult(true)));

    Assert.Same(
        commitFailure,
        actualFailure);

    if (failRollback)
    {
        Assert.Same(
            rollbackFailure,
            actualFailure.Data[RollbackFailureKey]);
    }
    else
    {
        Assert.False(
            actualFailure.Data.Contains(
                RollbackFailureKey));
    }

    if (failDispose)
    {
        Assert.Same(
            disposalFailure,
            actualFailure.Data[DisposeFailureKey]);
    }
    else
    {
        Assert.False(
            actualFailure.Data.Contains(
                DisposeFailureKey));
    }

    AssertTransactionCounts(
        fixture,
        begin: 1,
        commit: 1,
        successfulCommit: 0,
        rollback: 1,
        successfulRollback: failRollback ? 0 : 1,
        dispose: 1);

    Assert.Equal(
        new[]
        {
            "Begin",
            "Commit",
            "Rollback",
            "Dispose"
        },
        fixture.TransactionManager.Events);

    await AssertContextPoisonedAsync(fixture);
}



[Theory]
[InlineData(false)]
[InlineData(true)]
public async Task DisposalFailure_AfterSuccessfulCommitReportsCommittedOutcome(
    bool performSave)
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var disposalFailure =
        new IOException(
            "Injected post-commit disposal failure.");

    fixture.TransactionManager.DisposeFailure =
        disposalFailure;

    var callbackCount = 0;

    var actualFailure =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync(
                    async ct =>
                    {
                        callbackCount++;

                        if (performSave)
                        {
                            fixture.Context.AppUsers.Add(
                                SerializableTransactionTestFixture
                                    .CreateUser());

                            await fixture.UnitOfWork
                                .SaveChangesAsync(ct);
                        }

                        return true;
                    }));

    Assert.Equal(1, callbackCount);

    Assert.Contains(
        "committed successfully",
        actualFailure.Message);

    Assert.Contains(
        "Do not retry",
        actualFailure.Message);

    Assert.Same(
        disposalFailure,
        actualFailure.InnerException);

    Assert.Equal(
        performSave ? 1 : 0,
        fixture.SaveInterceptor.SuccessfulSaveCount);

    AssertTransactionCounts(
        fixture,
        begin: 1,
        commit: 1,
        successfulCommit: 1,
        rollback: 0,
        successfulRollback: 0,
        dispose: 1);

    Assert.Equal(
        new[] { "Begin", "Commit", "Dispose" },
        fixture.TransactionManager.Events);

    AssertPersistenceScopeEnded(fixture);

    await AssertContextPoisonedAsync(fixture);
}



[Theory]
[InlineData(true, false)]
[InlineData(false, true)]
[InlineData(true, true)]
public async Task Cancellation_WithCleanupFailuresPreservesCancellation(
    bool failRollback,
    bool failDispose)
{
    using var fixture =
        new SerializableTransactionTestFixture();

    using var cancellationSource =
        new CancellationTokenSource();

    var requestToken =
        cancellationSource.Token;

    var rollbackFailure =
        new IOException(
            "Injected rollback failure.");

    var disposalFailure =
        new IOException(
            "Injected disposal failure.");

    fixture.TransactionManager.RollbackFailure =
        failRollback
            ? rollbackFailure
            : null;

    fixture.TransactionManager.DisposeFailure =
        failDispose
            ? disposalFailure
            : null;

    OperationCanceledException? originalFailure =
        null;

    var actualFailure =
        await Assert.ThrowsAnyAsync<
            OperationCanceledException>(
                () => fixture.UnitOfWork
                    .ExecuteSerializableAsync<bool>(
                        ct =>
                        {
                            cancellationSource.Cancel();

                            originalFailure =
                                new OperationCanceledException(
                                    "Original request cancellation.",
                                    ct);

                            throw originalFailure;
                        },
                        requestToken));

    Assert.NotNull(originalFailure);

    Assert.Same(
        originalFailure,
        actualFailure);

    Assert.Equal(
        requestToken,
        actualFailure.CancellationToken);

    Assert.True(
        requestToken.IsCancellationRequested);

    Assert.Equal(
        CancellationToken.None,
        fixture.TransactionManager.LastRollbackToken);

    if (failRollback)
    {
        Assert.Same(
            rollbackFailure,
            actualFailure.Data[RollbackFailureKey]);
    }
    else
    {
        Assert.False(
            actualFailure.Data.Contains(
                RollbackFailureKey));
    }

    if (failDispose)
    {
        Assert.Same(
            disposalFailure,
            actualFailure.Data[DisposeFailureKey]);
    }
    else
    {
        Assert.False(
            actualFailure.Data.Contains(
                DisposeFailureKey));
    }

    AssertTransactionCounts(
        fixture,
        begin: 1,
        commit: 0,
        successfulCommit: 0,
        rollback: 1,
        successfulRollback: failRollback ? 0 : 1,
        dispose: 1);

    AssertPersistenceScopeEnded(fixture);

    await AssertContextPoisonedAsync(fixture);
}



[Fact]
public async Task CommitCancellation_PreventsContextReuse()
{
    using var fixture =
        new SerializableTransactionTestFixture();

    using var cancellationSource =
        new CancellationTokenSource();

    cancellationSource.Cancel();

    var commitFailure =
        new OperationCanceledException(
            "Injected cancellation during commit.",
            cancellationSource.Token);

    fixture.TransactionManager.CommitFailure =
        commitFailure;

    var actualFailure =
        await Assert.ThrowsAnyAsync<
            OperationCanceledException>(
                () => fixture.UnitOfWork
                    .ExecuteSerializableAsync(
                        ct => Task.FromResult(true),
                        CancellationToken.None));

    Assert.Same(
        commitFailure,
        actualFailure);

    AssertTransactionCounts(
        fixture,
        begin: 1,
        commit: 1,
        successfulCommit: 0,
        rollback: 1,
        successfulRollback: 1,
        dispose: 1);

    Assert.Equal(
        CancellationToken.None,
        fixture.TransactionManager.LastRollbackToken);

    await AssertContextPoisonedAsync(fixture);
}


[Theory]
[InlineData("UnitOfWork")]
[InlineData("SyncDefault")]
[InlineData("SyncAcceptTrue")]
[InlineData("SyncAcceptFalse")]
[InlineData("AsyncDefault")]
[InlineData("AsyncAcceptTrue")]
[InlineData("AsyncAcceptFalse")]
public async Task RollbackFailure_BlocksEveryLaterPersistenceEntryPoint(
    string entryPoint)
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var originalFailure =
        new InvalidOperationException(
            "Original operation failure.");

    fixture.TransactionManager.RollbackFailure =
        new IOException(
            "Injected rollback failure.");

    var actualFailure =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync<bool>(
                    ct => throw originalFailure));

    Assert.Same(
        originalFailure,
        actualFailure);

    // Remove the injected failure to verify that
    // the context remains poisoned independently.
    fixture.TransactionManager.RollbackFailure =
        null;

    AssertPersistenceScopeEnded(fixture);

    var originalAttemptCount =
        fixture.SaveInterceptor.AttemptCount;

    var rejectedSave =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => SaveThroughEntryPointAsync(
                fixture,
                entryPoint));

    Assert.Contains(
        "transaction cleanup failure",
        rejectedSave.Message);

    Assert.Equal(
        originalAttemptCount,
        fixture.SaveInterceptor.AttemptCount);

    AssertTransactionCounts(
        fixture,
        begin: 1,
        commit: 0,
        successfulCommit: 0,
        rollback: 1,
        successfulRollback: 0,
        dispose: 1);
}



[Theory]
[InlineData("Rollback")]
[InlineData("Commit")]
[InlineData("Dispose")]
public async Task CleanupFailure_AnotherUnitOfWorkCannotReuseContext(
    string failurePhase)
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var injectedFailure =
        new IOException(
            $"Injected {failurePhase} failure.");

    switch (failurePhase)
    {
        case "Rollback":
            fixture.TransactionManager.RollbackFailure =
                injectedFailure;
            break;

        case "Commit":
            fixture.TransactionManager.CommitFailure =
                injectedFailure;
            break;

        case "Dispose":
            fixture.TransactionManager.DisposeFailure =
                injectedFailure;
            break;

        default:
            throw new ArgumentOutOfRangeException(
                nameof(failurePhase));
    }

    if (failurePhase == "Rollback")
    {
        var originalFailure =
            new InvalidOperationException(
                "Original operation failure.");

        var actualFailure =
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => fixture.UnitOfWork
                    .ExecuteSerializableAsync<bool>(
                        ct => throw originalFailure));

        Assert.Same(
            originalFailure,
            actualFailure);
    }
    else if (failurePhase == "Commit")
    {
        var actualFailure =
            await Assert.ThrowsAsync<IOException>(
                () => fixture.UnitOfWork
                    .ExecuteSerializableAsync(
                        ct => Task.FromResult(true)));

        Assert.Same(
            injectedFailure,
            actualFailure);
    }
    else
    {
        var actualFailure =
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => fixture.UnitOfWork
                    .ExecuteSerializableAsync(
                        ct => Task.FromResult(true)));

        Assert.Same(
            injectedFailure,
            actualFailure.InnerException);
    }

    fixture.TransactionManager.RollbackFailure = null;
    fixture.TransactionManager.CommitFailure = null;
    fixture.TransactionManager.DisposeFailure = null;

    AssertPersistenceScopeEnded(fixture);

    var anotherUnitOfWork =
        new UnitOfWork(fixture.Context);

    var originalBeginCount =
        fixture.TransactionManager.BeginCount;

    var originalSaveCount =
        fixture.SaveInterceptor.AttemptCount;

    var persistenceFailure =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => anotherUnitOfWork.SaveChangesAsync());

    Assert.Contains(
        "transaction cleanup failure",
        persistenceFailure.Message);

    var callbackExecuted = false;

    var transactionFailure =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => anotherUnitOfWork
                .ExecuteSerializableAsync(
                    ct =>
                    {
                        callbackExecuted = true;

                        return Task.FromResult(true);
                    }));

    Assert.Contains(
        "transaction cleanup failure",
        transactionFailure.Message);

    Assert.False(callbackExecuted);

    Assert.Equal(
        originalBeginCount,
        fixture.TransactionManager.BeginCount);

    Assert.Equal(
        originalSaveCount,
        fixture.SaveInterceptor.AttemptCount);
}



[Theory]
[InlineData("40001", true, false)]
[InlineData("40001", false, true)]
[InlineData("40001", true, true)]
[InlineData("40P01", true, false)]
[InlineData("40P01", false, true)]
[InlineData("40P01", true, true)]
public async Task PostgresConflict_WithCleanupFailuresPreservesMapping(
    string sqlState,
    bool failRollback,
    bool failDispose)
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var postgresFailure =
        new PostgresException(
            messageText: "Injected PostgreSQL conflict.",
            severity: "ERROR",
            invariantSeverity: "ERROR",
            sqlState: sqlState);

    var rollbackFailure =
        new IOException(
            "Injected rollback failure.");

    var disposalFailure =
        new IOException(
            "Injected disposal failure.");

    fixture.TransactionManager.RollbackFailure =
        failRollback
            ? rollbackFailure
            : null;

    fixture.TransactionManager.DisposeFailure =
        failDispose
            ? disposalFailure
            : null;

    fixture.SaveInterceptor.Failure =
        postgresFailure;

    var actualFailure =
        await Assert.ThrowsAsync<
            DbUpdateConcurrencyException>(
                () => fixture.UnitOfWork
                    .ExecuteSerializableAsync(
                        async ct =>
                        {
                            var saveFailure =
                                await Assert.ThrowsAsync<
                                    PostgresException>(
                                    () => fixture.UnitOfWork
                                        .SaveChangesAsync(ct));

                            Assert.Same(
                                postgresFailure,
                                saveFailure);

                            fixture.Context.ChangeTracker
                                .Clear();

                            return true;
                        }));

    var originalPostgresFailure =
        Assert.IsType<PostgresException>(
            actualFailure.InnerException);

    Assert.Same(
        postgresFailure,
        originalPostgresFailure);

    Assert.Equal(
        sqlState,
        originalPostgresFailure.SqlState);

    if (failRollback)
    {
        Assert.Same(
            rollbackFailure,
            originalPostgresFailure
                .Data[RollbackFailureKey]);
    }
    else
    {
        Assert.False(
            originalPostgresFailure.Data.Contains(
                RollbackFailureKey));
    }

    if (failDispose)
    {
        Assert.Same(
            disposalFailure,
            originalPostgresFailure
                .Data[DisposeFailureKey]);
    }
    else
    {
        Assert.False(
            originalPostgresFailure.Data.Contains(
                DisposeFailureKey));
    }

    AssertTransactionCounts(
        fixture,
        begin: 1,
        commit: 0,
        successfulCommit: 0,
        rollback: 1,
        successfulRollback: failRollback ? 0 : 1,
        dispose: 1);

    Assert.Equal(
        1,
        fixture.SaveInterceptor.AttemptCount);

    await AssertContextPoisonedAsync(fixture);
}



[Theory]
[InlineData("Callback")]
[InlineData("Persistence")]
[InlineData("Commit")]
[InlineData("Dispose")]
public async Task TransactionFailure_DoesNotAutomaticallyRetry(
    string failurePhase)
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var originalFailure =
        new InvalidOperationException(
            $"Injected {failurePhase} failure.");

    if (failurePhase == "Commit")
    {
        fixture.TransactionManager.CommitFailure =
            originalFailure;
    }

    if (failurePhase == "Dispose")
    {
        fixture.TransactionManager.DisposeFailure =
            originalFailure;
    }

    var callbackCount = 0;

    var actualFailure =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync(
                    async ct =>
                    {
                        callbackCount++;

                        if (failurePhase == "Callback")
                        {
                            throw originalFailure;
                        }

                        if (failurePhase == "Persistence")
                        {
                            fixture.SaveInterceptor.Failure =
                                originalFailure;

                            await fixture.UnitOfWork
                                .SaveChangesAsync(ct);
                        }

                        return true;
                    }));

    if (failurePhase == "Dispose")
    {
        Assert.Same(
            originalFailure,
            actualFailure.InnerException);
    }
    else
    {
        Assert.Same(
            originalFailure,
            actualFailure);
    }

    Assert.Equal(1, callbackCount);

    Assert.Equal(
        1,
        fixture.TransactionManager.BeginCount);

    Assert.Equal(
        1,
        fixture.TransactionManager.DisposeCount);

    AssertPersistenceScopeEnded(fixture);
}




private static async Task<int> SaveThroughEntryPointAsync(
    SerializableTransactionTestFixture fixture,
    string entryPoint)
{
    return entryPoint switch
    {
        "UnitOfWork" =>
            await fixture.UnitOfWork.SaveChangesAsync(),

        "SyncDefault" =>
            fixture.Context.SaveChanges(),

        "SyncAcceptTrue" =>
            fixture.Context.SaveChanges(true),

        "SyncAcceptFalse" =>
            fixture.Context.SaveChanges(false),

        "AsyncDefault" =>
            await fixture.Context.SaveChangesAsync(),

        "AsyncAcceptTrue" =>
            await fixture.Context.SaveChangesAsync(true),

        "AsyncAcceptFalse" =>
            await fixture.Context.SaveChangesAsync(false),

        _ => throw new ArgumentOutOfRangeException(
            nameof(entryPoint))
    };
}

}
