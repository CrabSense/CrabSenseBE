
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Xunit;
using Npgsql;

namespace CrabSenseBE.UnitTests.Infrastructure;

public sealed class SerializableTransactionPersistenceFailureTests
{
    private static void AssertFailedTransaction(
        SerializableTransactionTestFixture fixture)
    {
        var manager = fixture.TransactionManager;

        Assert.Equal(1, manager.BeginCount);

        Assert.Equal(0, manager.CommitCount);

        Assert.Equal(
            0,
            manager.SuccessfulCommitCount);

        Assert.Equal(1, manager.RollbackCount);

        Assert.Equal(
            1,
            manager.SuccessfulRollbackCount);

        Assert.Equal(1, manager.DisposeCount);

        Assert.Equal(
            CancellationToken.None,
            manager.LastRollbackToken);

        Assert.Null(manager.CurrentTransaction);

        Assert.False(
            fixture.Context
                .HasActiveSerializablePersistenceScope);

        Assert.Empty(
            fixture.Context.ChangeTracker.Entries());

        Assert.Equal(
            new[] { "Begin", "Rollback", "Dispose" },
            manager.Events);
    }

    private static async Task<int> SaveThroughEntryPointAsync(
        SerializableTransactionTestFixture fixture,
        string entryPoint,
        CancellationToken ct = default)
    {
        return entryPoint switch
        {
            "UnitOfWork" =>
                await fixture.UnitOfWork
                    .SaveChangesAsync(ct),

            "SyncDefault" =>
                fixture.Context.SaveChanges(),

            "SyncAcceptTrue" =>
                fixture.Context.SaveChanges(true),

            "SyncAcceptFalse" =>
                fixture.Context.SaveChanges(false),

            "AsyncDefault" =>
                await fixture.Context
                    .SaveChangesAsync(ct),

            "AsyncAcceptTrue" =>
                await fixture.Context
                    .SaveChangesAsync(true, ct),

            "AsyncAcceptFalse" =>
                await fixture.Context
                    .SaveChangesAsync(false, ct),

            _ => throw new ArgumentOutOfRangeException(
                nameof(entryPoint))
        };
    }

    private static void PrepareTrackedUser(
        SerializableTransactionTestFixture fixture,
        string trackingState)
    {
        var user =
            SerializableTransactionTestFixture.CreateUser();

        switch (trackingState)
        {
            case "Empty":
                break;

            case "Added":
                fixture.Context.AppUsers.Add(user);
                break;

            case "Modified":
                fixture.Context.AppUsers.Attach(user);

                user.FullName = "Modified Staff";
                break;

            case "Deleted":
                fixture.Context.AppUsers.Attach(user);

                fixture.Context.AppUsers.Remove(user);
                break;

            default:
                throw new ArgumentOutOfRangeException(
                    nameof(trackingState));
        }

        fixture.Context.ChangeTracker.DetectChanges();
    }


[Theory]
[InlineData("Empty")]
[InlineData("Added")]
[InlineData("Modified")]
[InlineData("Deleted")]
public async Task SwallowedSaveFailure_MustPreventCommit(
    string trackingState)
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var originalFailure =
        new InvalidOperationException(
            "Injected persistence failure.");

    var callbackReachedEnd = false;

    fixture.SaveInterceptor.Failure =
        originalFailure;

    var actualFailure =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync(
                    async ct =>
                    {
                        PrepareTrackedUser(
                            fixture,
                            trackingState);

                        Assert.Equal(
                            trackingState != "Empty",
                            fixture.Context.ChangeTracker
                                .HasChanges());

                        try
                        {
                            await fixture.UnitOfWork
                                .SaveChangesAsync(ct);
                        }
                        catch (InvalidOperationException ex)
                        {
                            Assert.Same(
                                originalFailure,
                                ex);
                        }

                        // The callback deliberately ignores
                        // the persistence failure.
                        callbackReachedEnd = true;

                        return true;
                    }));

    Assert.True(callbackReachedEnd);

    Assert.Same(
        originalFailure,
        actualFailure);

    Assert.Equal(
        1,
        fixture.SaveInterceptor.AttemptCount);

    Assert.Equal(
        0,
        fixture.SaveInterceptor.SuccessfulSaveCount);

    AssertFailedTransaction(fixture);
}



[Theory]
[InlineData("Clear")]
[InlineData("AcceptAllChanges")]
[InlineData("Detach")]
public async Task SwallowedSaveFailure_TrackerCleanupCannotPermitCommit(
    string cleanupMethod)
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var originalFailure =
        new InvalidOperationException(
            "Injected persistence failure.");

    var user =
        SerializableTransactionTestFixture.CreateUser();

    fixture.SaveInterceptor.Failure =
        originalFailure;

    var callbackReachedEnd = false;

    var actualFailure =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync(
                    async ct =>
                    {
                        fixture.Context.AppUsers.Add(user);

                        var saveFailure =
                            await Assert.ThrowsAsync<
                                InvalidOperationException>(
                                () => fixture.UnitOfWork
                                    .SaveChangesAsync(ct));

                        Assert.Same(
                            originalFailure,
                            saveFailure);

                        switch (cleanupMethod)
                        {
                            case "Clear":
                                fixture.Context.ChangeTracker
                                    .Clear();
                                break;

                            case "AcceptAllChanges":
                                fixture.Context.ChangeTracker
                                    .AcceptAllChanges();
                                break;

                            case "Detach":
                                fixture.Context.Entry(user)
                                    .State =
                                        EntityState.Detached;
                                break;

                            default:
                                throw new ArgumentOutOfRangeException(
                                    nameof(cleanupMethod));
                        }

                        // A tracker-only commit gate would
                        // incorrectly accept this operation.
                        Assert.False(
                            fixture.Context.ChangeTracker
                                .HasChanges());

                        fixture.SaveInterceptor.Failure =
                            null;

                        callbackReachedEnd = true;

                        return true;
                    }));

    Assert.True(callbackReachedEnd);

    Assert.Same(
        originalFailure,
        actualFailure);

    Assert.Equal(
        1,
        fixture.SaveInterceptor.AttemptCount);

    Assert.Equal(
        0,
        fixture.SaveInterceptor.SuccessfulSaveCount);

    AssertFailedTransaction(fixture);
}



[Theory]
[InlineData(false)]
[InlineData(true)]
public async Task SwallowedSecondSaveFailure_PreventsPartialCommit(
    bool clearTracker)
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var originalFailure =
        new InvalidOperationException(
            "Second persistence attempt failed.");

    var callbackReachedEnd = false;

    var actualFailure =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync(
                    async ct =>
                    {
                        // First persistence attempt succeeds.
                        await fixture.UnitOfWork.Users
                            .AddAsync(
                                SerializableTransactionTestFixture
                                    .CreateUser(),
                                ct);

                        var firstSave =
                            await fixture.UnitOfWork
                                .SaveChangesAsync(ct);

                        Assert.Equal(1, firstSave);

                        Assert.Equal(
                            1,
                            fixture.SaveInterceptor
                                .SuccessfulSaveCount);

                        Assert.Equal(
                            0,
                            fixture.TransactionManager
                                .CommitCount);

                        // Second persistence attempt fails.
                        await fixture.UnitOfWork.Users
                            .AddAsync(
                                SerializableTransactionTestFixture
                                    .CreateUser(),
                                ct);

                        fixture.SaveInterceptor.Failure =
                            originalFailure;

                        var secondFailure =
                            await Assert.ThrowsAsync<
                                InvalidOperationException>(
                                () => fixture.UnitOfWork
                                    .SaveChangesAsync(ct));

                        Assert.Same(
                            originalFailure,
                            secondFailure);

                        if (clearTracker)
                        {
                            fixture.Context.ChangeTracker
                                .Clear();

                            Assert.False(
                                fixture.Context.ChangeTracker
                                    .HasChanges());
                        }

                        callbackReachedEnd = true;

                        return true;
                    }));

    Assert.True(callbackReachedEnd);

    Assert.Same(
        originalFailure,
        actualFailure);

    Assert.Equal(
        2,
        fixture.SaveInterceptor.AttemptCount);

    Assert.Equal(
        1,
        fixture.SaveInterceptor.SuccessfulSaveCount);

    AssertFailedTransaction(fixture);
}



[Theory]
[InlineData("UnitOfWork")]
[InlineData("SyncDefault")]
[InlineData("SyncAcceptTrue")]
[InlineData("SyncAcceptFalse")]
[InlineData("AsyncDefault")]
[InlineData("AsyncAcceptTrue")]
[InlineData("AsyncAcceptFalse")]
public async Task SwallowedFailure_AllSaveEntryPointsPreventCommit(
    string entryPoint)
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var originalFailure =
        new InvalidOperationException(
            "Injected persistence failure.");

    fixture.SaveInterceptor.Failure =
        originalFailure;

    var callbackReachedEnd = false;

    var actualFailure =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync(
                    async ct =>
                    {
                        // The tracker is intentionally empty.
                        Assert.False(
                            fixture.Context.ChangeTracker
                                .HasChanges());

                        var saveFailure =
                            await Assert.ThrowsAsync<
                                InvalidOperationException>(
                                () => SaveThroughEntryPointAsync(
                                    fixture,
                                    entryPoint,
                                    ct));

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
        actualFailure);

    Assert.Equal(
        1,
        fixture.SaveInterceptor.AttemptCount);

    Assert.Equal(
        0,
        fixture.SaveInterceptor.SuccessfulSaveCount);

    AssertFailedTransaction(fixture);
}



[Theory]
[InlineData("UnitOfWork")]
[InlineData("SyncDefault")]
[InlineData("SyncAcceptTrue")]
[InlineData("SyncAcceptFalse")]
[InlineData("AsyncDefault")]
[InlineData("AsyncAcceptTrue")]
[InlineData("AsyncAcceptFalse")]
public async Task SwallowedFailure_SubsequentSaveCannotRestoreTransaction(
    string subsequentEntryPoint)
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var originalFailure =
        new InvalidOperationException(
            "First persistence attempt failed.");

    var callbackReachedEnd = false;

    var actualFailure =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync(
                    async ct =>
                    {
                        fixture.SaveInterceptor.Failure =
                            originalFailure;

                        var firstFailure =
                            await Assert.ThrowsAsync<
                                InvalidOperationException>(
                                () => fixture.UnitOfWork
                                    .SaveChangesAsync(ct));

                        Assert.Same(
                            originalFailure,
                            firstFailure);

                        // Remove the injected fault to ensure
                        // subsequent rejection is caused by
                        // sticky rollback-only protection.
                        fixture.SaveInterceptor.Failure =
                            null;

                        fixture.Context.ChangeTracker
                            .Clear();

                        Assert.False(
                            fixture.Context.ChangeTracker
                                .HasChanges());

                        var laterFailure =
                            await Assert.ThrowsAsync<
                                InvalidOperationException>(
                                () => SaveThroughEntryPointAsync(
                                    fixture,
                                    subsequentEntryPoint,
                                    ct));

                        Assert.Same(
                            originalFailure,
                            laterFailure);

                        // A second save must never reach
                        // the EF SaveChanges interceptor.
                        Assert.Equal(
                            1,
                            fixture.SaveInterceptor
                                .AttemptCount);

                        callbackReachedEnd = true;

                        return true;
                    }));

    Assert.True(callbackReachedEnd);

    Assert.Same(
        originalFailure,
        actualFailure);

    Assert.Equal(
        1,
        fixture.SaveInterceptor.AttemptCount);

    Assert.Equal(
        0,
        fixture.SaveInterceptor.SuccessfulSaveCount);

    AssertFailedTransaction(fixture);
}



[Fact]
public async Task SwallowedFailure_FirstPersistenceExceptionRemainsAuthoritative()
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var firstFailure =
        new InvalidOperationException(
            "First persistence failure.");

    var laterFailure =
        new InvalidOperationException(
            "Later persistence failure.");

    var actualFailure =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync(
                    async ct =>
                    {
                        fixture.SaveInterceptor.Failure =
                            firstFailure;

                        var firstResult =
                            await Assert.ThrowsAsync<
                                InvalidOperationException>(
                                () => fixture.UnitOfWork
                                    .SaveChangesAsync(ct));

                        Assert.Same(
                            firstFailure,
                            firstResult);

                        // Exercise the context's defensive
                        // recording contract explicitly.
                        fixture.Context
                            .RecordSerializablePersistenceFailure(
                                laterFailure);

                        fixture.Context.ChangeTracker
                            .Clear();

                        fixture.SaveInterceptor.Failure =
                            laterFailure;

                        var nextResult =
                            await Assert.ThrowsAsync<
                                InvalidOperationException>(
                                () => fixture.Context
                                    .SaveChangesAsync(ct));

                        Assert.Same(
                            firstFailure,
                            nextResult);

                        return true;
                    }));

    Assert.Same(
        firstFailure,
        actualFailure);

    Assert.NotSame(
        laterFailure,
        actualFailure);

    Assert.Equal(
        1,
        fixture.SaveInterceptor.AttemptCount);

    AssertFailedTransaction(fixture);
}



[Theory]
[InlineData("UnitOfWork")]
[InlineData("AsyncDefault")]
[InlineData("AsyncAcceptTrue")]
[InlineData("AsyncAcceptFalse")]
public async Task SwallowedSaveCancellation_PreventsCommit(
    string entryPoint)
{
    using var fixture =
        new SerializableTransactionTestFixture();

    using var saveCancellationSource =
        new CancellationTokenSource();

    saveCancellationSource.Cancel();

    OperationCanceledException? capturedFailure =
        null;

    var callbackReachedEnd = false;

    var actualFailure =
        await Assert.ThrowsAnyAsync<
            OperationCanceledException>(
                () => fixture.UnitOfWork
                    .ExecuteSerializableAsync(
                        async transactionCt =>
                        {
                            Assert.False(
                                transactionCt
                                    .IsCancellationRequested);

                            capturedFailure =
                                await Assert.ThrowsAnyAsync<
                                    OperationCanceledException>(
                                    () => SaveThroughEntryPointAsync(
                                        fixture,
                                        entryPoint,
                                        saveCancellationSource
                                            .Token));

                            Assert.Equal(
                                saveCancellationSource.Token,
                                capturedFailure
                                    .CancellationToken);

                            fixture.Context.ChangeTracker
                                .Clear();

                            Assert.False(
                                fixture.Context.ChangeTracker
                                    .HasChanges());

                            callbackReachedEnd = true;

                            return true;
                        },
                        CancellationToken.None));

    Assert.True(callbackReachedEnd);

    Assert.NotNull(capturedFailure);

    Assert.Same(
        capturedFailure,
        actualFailure);

    Assert.Equal(
        saveCancellationSource.Token,
        actualFailure.CancellationToken);

    Assert.Equal(
        0,
        fixture.SaveInterceptor.AttemptCount);

    Assert.Equal(
        0,
        fixture.SaveInterceptor.SuccessfulSaveCount);

    AssertFailedTransaction(fixture);
}



[Theory]
[InlineData("UnitOfWork")]
[InlineData("AsyncDefault")]
public async Task PrePersistenceDetectionFailure_CannotBeSwallowed(
    string entryPoint)
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var originalFailure =
        new InvalidOperationException(
            "Injected ChangeTracker detection failure.");

    var callbackReachedEnd = false;

    var detectionFailureCount = 0;

    var actualFailure =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync(
                    async ct =>
                    {
                        void ThrowDuringDetection(
                            object? sender,
                            Microsoft.EntityFrameworkCore.ChangeTracking
                                .DetectChangesEventArgs args)
                        {
                            detectionFailureCount++;

                            throw originalFailure;
                        }

                        fixture.Context.ChangeTracker
                            .DetectingAllChanges +=
                                ThrowDuringDetection;

                        try
                        {
                            var saveFailure =
                                await Assert.ThrowsAsync<
                                    InvalidOperationException>(
                                    () => SaveThroughEntryPointAsync(
                                        fixture,
                                        entryPoint,
                                        ct));

                            Assert.Same(
                                originalFailure,
                                saveFailure);
                        }
                        finally
                        {
                            fixture.Context.ChangeTracker
                                .DetectingAllChanges -=
                                    ThrowDuringDetection;
                        }

                        // Remove the fault before the
                        // transaction's exit validation.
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
        actualFailure);

    Assert.Equal(1, detectionFailureCount);

    Assert.Equal(
        0,
        fixture.SaveInterceptor.AttemptCount);

    Assert.Equal(
        0,
        fixture.SaveInterceptor.SuccessfulSaveCount);

    AssertFailedTransaction(fixture);
}



private sealed class ThrowingSaveDbContext
    : AppDbContext
{
    public Exception? InjectedFailure { get; set; }

    public int SaveAttemptCount { get; private set; }

    public ThrowingSaveDbContext(
        DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    public override Task<int> SaveChangesAsync(
        CancellationToken cancellationToken = default)
    {
        SaveAttemptCount++;

        if (InjectedFailure is not null)
        {
            throw InjectedFailure;
        }

        return base.SaveChangesAsync(
            cancellationToken);
    }
}



[Fact]
public async Task DerivedContextSaveFailure_UnitOfWorkStillPreventsCommit()
{
    using var fixture =
        new SerializableTransactionTestFixture(
            options => new ThrowingSaveDbContext(options));

    var throwingContext =
        Assert.IsType<ThrowingSaveDbContext>(
            fixture.Context);

    var originalFailure =
        new InvalidOperationException(
            "Derived context persistence failure.");

    throwingContext.InjectedFailure =
        originalFailure;

    var callbackReachedEnd = false;

    var actualFailure =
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
                            originalFailure,
                            saveFailure);

                        Assert.Equal(
                            1,
                            throwingContext
                                .SaveAttemptCount);

                        throwingContext.InjectedFailure =
                            null;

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
        actualFailure);

    Assert.Equal(
        1,
        throwingContext.SaveAttemptCount);

    Assert.Equal(
        0,
        fixture.SaveInterceptor.AttemptCount);

    AssertFailedTransaction(fixture);
}



[Fact]
public async Task SwallowedFailure_AnotherUnitOfWorkCannotBypassProtection()
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var anotherUnitOfWork =
        new UnitOfWork(fixture.Context);

    var originalFailure =
        new InvalidOperationException(
            "Original unit of work persistence failure.");

    var actualFailure =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync(
                    async ct =>
                    {
                        fixture.SaveInterceptor.Failure =
                            originalFailure;

                        var firstFailure =
                            await Assert.ThrowsAsync<
                                InvalidOperationException>(
                                () => fixture.UnitOfWork
                                    .SaveChangesAsync(ct));

                        Assert.Same(
                            originalFailure,
                            firstFailure);

                        fixture.SaveInterceptor.Failure =
                            null;

                        fixture.Context.ChangeTracker
                            .Clear();

                        var anotherFailure =
                            await Assert.ThrowsAsync<
                                InvalidOperationException>(
                                () => anotherUnitOfWork
                                    .SaveChangesAsync(ct));

                        Assert.Same(
                            originalFailure,
                            anotherFailure);

                        Assert.Equal(
                            1,
                            fixture.SaveInterceptor
                                .AttemptCount);

                        return true;
                    }));

    Assert.Same(
        originalFailure,
        actualFailure);

    Assert.Equal(
        1,
        fixture.SaveInterceptor.AttemptCount);

    AssertFailedTransaction(fixture);
}



[Theory]
[InlineData("40001")]
[InlineData("40P01")]
public async Task SwallowedPostgresConflict_IsMappedAndNeverCommitted(
    string sqlState)
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var postgresFailure =
        new PostgresException(
            messageText: "Injected PostgreSQL conflict.",
            severity: "ERROR",
            invariantSeverity: "ERROR",
            sqlState: sqlState);

    fixture.SaveInterceptor.Failure =
        postgresFailure;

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
                                    PostgresException>(
                                    () => fixture.UnitOfWork
                                        .SaveChangesAsync(ct));

                            Assert.Same(
                                postgresFailure,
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
        postgresFailure,
        actualFailure.InnerException);

    Assert.Equal(
        1,
        fixture.SaveInterceptor.AttemptCount);

    Assert.Equal(
        0,
        fixture.SaveInterceptor.SuccessfulSaveCount);

    AssertFailedTransaction(fixture);
}



}
