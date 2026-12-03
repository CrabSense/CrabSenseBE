
using System.Data;
using System.Transactions;
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CrabSenseBE.UnitTests.Infrastructure;

public sealed class SerializableTransactionLifecycleTests
{
    private static void AssertSuccessfulTransaction(
        SerializableTransactionTestFixture fixture)
    {
        var manager = fixture.TransactionManager;

        Assert.Equal(1, manager.BeginCount);

        Assert.Equal(1, manager.CommitCount);

        Assert.Equal(
            1,
            manager.SuccessfulCommitCount);

        Assert.Equal(0, manager.RollbackCount);

        Assert.Equal(1, manager.DisposeCount);

        Assert.Equal(
            System.Data.IsolationLevel.Serializable,
            manager.LastIsolationLevel);

        Assert.Null(manager.CurrentTransaction);

        Assert.False(
            fixture.Context
                .HasActiveSerializablePersistenceScope);

        Assert.Equal(
            new[] { "Begin", "Commit", "Dispose" },
            manager.Events);
    }

    private static void AssertRolledBackTransaction(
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


[Fact]
public async Task ReadOnlyOperation_CommitsExactlyOnce()
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var callbackCount = 0;

    var result =
        await fixture.UnitOfWork.ExecuteSerializableAsync(
            ct =>
            {
                callbackCount++;

                Assert.True(
                    fixture.Context
                        .HasActiveSerializablePersistenceScope);

                Assert.NotNull(
                    fixture.TransactionManager
                        .CurrentTransaction);

                return Task.FromResult(
                    "read-only-result");
            });

    Assert.Equal(
        "read-only-result",
        result);

    Assert.Equal(1, callbackCount);

    Assert.Equal(
        0,
        fixture.SaveInterceptor.AttemptCount);

    AssertSuccessfulTransaction(fixture);
}



[Fact]
public async Task Transaction_AlwaysUsesSerializableIsolation()
{
    using var fixture =
        new SerializableTransactionTestFixture();

    await fixture.UnitOfWork.ExecuteSerializableAsync(
        ct =>
        {
            Assert.Equal(
                System.Data.IsolationLevel.Serializable,
                fixture.TransactionManager
                    .LastIsolationLevel);

            return Task.FromResult(true);
        });

    AssertSuccessfulTransaction(fixture);
}



[Fact]
public async Task SuccessfulSave_AllowsTransactionCommit()
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var user =
        SerializableTransactionTestFixture.CreateUser();

    var result =
        await fixture.UnitOfWork.ExecuteSerializableAsync(
            async ct =>
            {
                await fixture.UnitOfWork.Users.AddAsync(
                    user,
                    ct);

                Assert.True(
                    fixture.Context
                        .ChangeTracker.HasChanges());

                var affected =
                    await fixture.UnitOfWork
                        .SaveChangesAsync(ct);

                Assert.Equal(1, affected);

                Assert.False(
                    fixture.Context
                        .ChangeTracker.HasChanges());

                Assert.Equal(
                    0,
                    fixture.TransactionManager
                        .CommitCount);

                return user.Id;
            });

    Assert.Equal(user.Id, result);

    Assert.Equal(
        1,
        fixture.SaveInterceptor.AttemptCount);

    Assert.Equal(
        1,
        fixture.SaveInterceptor.SuccessfulSaveCount);

    AssertSuccessfulTransaction(fixture);
}



[Fact]
public async Task MultipleSuccessfulSaves_CommitOnlyOnce()
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var result =
        await fixture.UnitOfWork.ExecuteSerializableAsync(
            async ct =>
            {
                await fixture.UnitOfWork.Users.AddAsync(
                    SerializableTransactionTestFixture
                        .CreateUser(),
                    ct);

                await fixture.UnitOfWork
                    .SaveChangesAsync(ct);

                Assert.Equal(
                    0,
                    fixture.TransactionManager.CommitCount);

                await fixture.UnitOfWork.Users.AddAsync(
                    SerializableTransactionTestFixture
                        .CreateUser(),
                    ct);

                await fixture.UnitOfWork
                    .SaveChangesAsync(ct);

                Assert.Equal(
                    0,
                    fixture.TransactionManager.CommitCount);

                Assert.False(
                    fixture.Context
                        .ChangeTracker.HasChanges());

                return 2;
            });

    Assert.Equal(2, result);

    Assert.Equal(
        2,
        fixture.SaveInterceptor.AttemptCount);

    Assert.Equal(
        2,
        fixture.SaveInterceptor.SuccessfulSaveCount);

    AssertSuccessfulTransaction(fixture);
}



[Fact]
public async Task Transaction_ForwardsRequestCancellationToken()
{
    using var fixture =
        new SerializableTransactionTestFixture();

    using var cancellationSource =
        new CancellationTokenSource();

    var requestToken = cancellationSource.Token;

    await fixture.UnitOfWork.ExecuteSerializableAsync(
        ct =>
        {
            Assert.Equal(
                requestToken,
                ct);

            return Task.FromResult(true);
        },
        requestToken);

    Assert.Equal(
        requestToken,
        fixture.TransactionManager.LastBeginToken);

    Assert.Equal(
        requestToken,
        fixture.TransactionManager.LastCommitToken);

    AssertSuccessfulTransaction(fixture);
}



[Theory]
[InlineData("Added")]
[InlineData("Modified")]
[InlineData("Deleted")]
public async Task EntryValidation_RejectsExistingPendingChanges(
    string pendingState)
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var user =
        SerializableTransactionTestFixture.CreateUser();

    switch (pendingState)
    {
        case "Added":
            fixture.Context.AppUsers.Add(user);
            break;

        case "Modified":
            fixture.Context.AppUsers.Attach(user);

            user.FullName = "Pending modification";
            break;

        case "Deleted":
            fixture.Context.AppUsers.Attach(user);

            fixture.Context.AppUsers.Remove(user);
            break;

        default:
            throw new ArgumentOutOfRangeException(
                nameof(pendingState));
    }

    fixture.Context.ChangeTracker.DetectChanges();

    var originalState =
        fixture.Context.Entry(user).State;

    Assert.True(
        fixture.Context.ChangeTracker.HasChanges());

    var callbackCount = 0;

    var exception =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync(
                    ct =>
                    {
                        callbackCount++;

                        return Task.FromResult(true);
                    }));

    Assert.Contains(
        "pending tracked changes",
        exception.Message);

    Assert.Equal(0, callbackCount);

    Assert.Equal(
        0,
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
        originalState,
        fixture.Context.Entry(user).State);

    Assert.True(
        fixture.Context.ChangeTracker.HasChanges());

    Assert.False(
        fixture.Context
            .HasActiveSerializablePersistenceScope);
}



[Fact]
public async Task EntryValidation_ClearsPreviouslyTrackedSnapshots()
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var previouslyTrackedUser =
        SerializableTransactionTestFixture.CreateUser();

    fixture.Context.AppUsers.Attach(
        previouslyTrackedUser);

    Assert.Equal(
        EntityState.Unchanged,
        fixture.Context
            .Entry(previouslyTrackedUser).State);

    Assert.False(
        fixture.Context.ChangeTracker.HasChanges());

    await fixture.UnitOfWork.ExecuteSerializableAsync(
        ct =>
        {
            Assert.Empty(
                fixture.Context
                    .ChangeTracker.Entries());

            Assert.Equal(
                EntityState.Detached,
                fixture.Context
                    .Entry(previouslyTrackedUser).State);

            Assert.True(
                fixture.Context
                    .HasActiveSerializablePersistenceScope);

            return Task.FromResult(true);
        });

    AssertSuccessfulTransaction(fixture);
}



[Theory]
[InlineData("Added")]
[InlineData("Modified")]
[InlineData("Deleted")]
public async Task ExitValidation_RejectsUnsavedChanges(
    string pendingState)
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var user =
        SerializableTransactionTestFixture.CreateUser();

    var exception =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync(
                    ct =>
                    {
                        switch (pendingState)
                        {
                            case "Added":
                                fixture.Context.AppUsers
                                    .Add(user);
                                break;

                            case "Modified":
                                fixture.Context.AppUsers
                                    .Attach(user);

                                user.FullName =
                                    "Unsaved modification";
                                break;

                            case "Deleted":
                                fixture.Context.AppUsers
                                    .Attach(user);

                                fixture.Context.AppUsers
                                    .Remove(user);
                                break;

                            default:
                                throw new ArgumentOutOfRangeException(
                                    nameof(pendingState));
                        }

                        Assert.True(
                            fixture.Context
                                .ChangeTracker.HasChanges());

                        return Task.FromResult(true);
                    }));

    Assert.Contains(
        "unsaved changes",
        exception.Message);

    Assert.Equal(
        0,
        fixture.SaveInterceptor.AttemptCount);

    AssertRolledBackTransaction(fixture);
}



[Fact]
public async Task ExitValidation_RejectsChangesAddedAfterSuccessfulSave()
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var exception =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync(
                    async ct =>
                    {
                        await fixture.UnitOfWork.Users
                            .AddAsync(
                                SerializableTransactionTestFixture
                                    .CreateUser(),
                                ct);

                        await fixture.UnitOfWork
                            .SaveChangesAsync(ct);

                        Assert.False(
                            fixture.Context
                                .ChangeTracker.HasChanges());

                        fixture.Context.AppUsers.Add(
                            SerializableTransactionTestFixture
                                .CreateUser());

                        Assert.True(
                            fixture.Context
                                .ChangeTracker.HasChanges());

                        return true;
                    }));

    Assert.Contains(
        "unsaved changes",
        exception.Message);

    Assert.Equal(
        1,
        fixture.SaveInterceptor.AttemptCount);

    Assert.Equal(
        1,
        fixture.SaveInterceptor.SuccessfulSaveCount);

    AssertRolledBackTransaction(fixture);
}



[Fact]
public async Task NestedOperation_SameUnitOfWorkIsRejected()
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var innerCallbackCount = 0;

    await fixture.UnitOfWork.ExecuteSerializableAsync(
        async outerCt =>
        {
            var exception =
                await Assert.ThrowsAsync<InvalidOperationException>(
                    () => fixture.UnitOfWork
                        .ExecuteSerializableAsync(
                            innerCt =>
                            {
                                innerCallbackCount++;

                                return Task.FromResult(true);
                            },
                            outerCt));

            Assert.Contains(
                "Nested transactions",
                exception.Message);

            Assert.Equal(0, innerCallbackCount);

            Assert.True(
                fixture.Context
                    .HasActiveSerializablePersistenceScope);

            Assert.NotNull(
                fixture.TransactionManager
                    .CurrentTransaction);

            return true;
        });

    Assert.Equal(0, innerCallbackCount);

    AssertSuccessfulTransaction(fixture);
}



[Fact]
public async Task NestedOperation_AnotherUnitOfWorkCannotBypassProtection()
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var anotherUnitOfWork =
        new UnitOfWork(fixture.Context);

    var innerCallbackCount = 0;

    await fixture.UnitOfWork.ExecuteSerializableAsync(
        async ct =>
        {
            var exception =
                await Assert.ThrowsAsync<InvalidOperationException>(
                    () => anotherUnitOfWork
                        .ExecuteSerializableAsync(
                            innerCt =>
                            {
                                innerCallbackCount++;

                                return Task.FromResult(true);
                            },
                            ct));

            Assert.Contains(
                "Nested transactions",
                exception.Message);

            Assert.Equal(0, innerCallbackCount);

            Assert.Equal(
                1,
                fixture.TransactionManager.BeginCount);

            return true;
        });

    AssertSuccessfulTransaction(fixture);
}



[Fact]
public async Task NestedOperation_ActivePersistenceScopeIsRejected()
{
    using var fixture =
        new SerializableTransactionTestFixture();

    fixture.Context
        .BeginSerializablePersistenceScope();

    try
    {
        Assert.Null(
            fixture.TransactionManager
                .CurrentTransaction);

        var callbackCount = 0;

        var exception =
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => fixture.UnitOfWork
                    .ExecuteSerializableAsync(
                        ct =>
                        {
                            callbackCount++;

                            return Task.FromResult(true);
                        }));

        Assert.Contains(
            "Nested transactions",
            exception.Message);

        Assert.Equal(0, callbackCount);

        Assert.Equal(
            0,
            fixture.TransactionManager.BeginCount);

        Assert.True(
            fixture.Context
                .HasActiveSerializablePersistenceScope);
    }
    finally
    {
        fixture.Context
            .EndSerializablePersistenceScope();
    }
}



[Fact]
public async Task EntryValidation_RejectsExistingDatabaseTransaction()
{
    using var fixture =
        new SerializableTransactionTestFixture();

    await using var externalTransaction =
        await fixture.Context.Database
            .BeginTransactionAsync(
                System.Data.IsolationLevel.ReadCommitted);

    var callbackCount = 0;

    var exception =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync(
                    ct =>
                    {
                        callbackCount++;

                        return Task.FromResult(true);
                    }));

    Assert.Contains(
        "Nested transactions",
        exception.Message);

    Assert.Equal(0, callbackCount);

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

    Assert.Same(
        externalTransaction,
        fixture.Context.Database.CurrentTransaction);

    Assert.False(
        fixture.Context
            .HasActiveSerializablePersistenceScope);
}



[Fact]
public async Task EntryValidation_RejectsAmbientTransaction()
{
    using var fixture =
        new SerializableTransactionTestFixture();

    using var ambientScope =
        new TransactionScope(
            TransactionScopeOption.RequiresNew,
            TransactionScopeAsyncFlowOption.Enabled);

    Assert.NotNull(Transaction.Current);

    var callbackCount = 0;

    var exception =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync(
                    ct =>
                    {
                        callbackCount++;

                        return Task.FromResult(true);
                    }));

    Assert.Contains(
        "Nested transactions",
        exception.Message);

    Assert.Equal(0, callbackCount);

    Assert.Equal(
        0,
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

    Assert.False(
        fixture.Context
            .HasActiveSerializablePersistenceScope);

    ambientScope.Complete();
}



[Fact]
public async Task BeginFailure_PreventsCallbackAndCleansPersistenceScope()
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var originalFailure =
        new InvalidOperationException(
            "Injected transaction begin failure.");

    fixture.TransactionManager.BeginFailure =
        originalFailure;

    var callbackCount = 0;

    var actualFailure =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync(
                    ct =>
                    {
                        callbackCount++;

                        return Task.FromResult(true);
                    }));

    Assert.Same(
        originalFailure,
        actualFailure);

    Assert.Equal(0, callbackCount);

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

    Assert.Null(
        fixture.TransactionManager.CurrentTransaction);

    Assert.False(
        fixture.Context
            .HasActiveSerializablePersistenceScope);

    Assert.Empty(
        fixture.Context.ChangeTracker.Entries());

    Assert.Equal(
        new[] { "Begin" },
        fixture.TransactionManager.Events);
}



[Fact]
public async Task BeginFailure_DoesNotBlockLaterHealthyOperation()
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var originalFailure =
        new InvalidOperationException(
            "Injected transaction begin failure.");

    fixture.TransactionManager.BeginFailure =
        originalFailure;

    await Assert.ThrowsAsync<InvalidOperationException>(
        () => fixture.UnitOfWork
            .ExecuteSerializableAsync(
                ct => Task.FromResult(false)));

    Assert.False(
        fixture.Context
            .HasActiveSerializablePersistenceScope);

    fixture.TransactionManager.BeginFailure = null;

    var result =
        await fixture.UnitOfWork.ExecuteSerializableAsync(
            ct =>
            {
                Assert.True(
                    fixture.Context
                        .HasActiveSerializablePersistenceScope);

                return Task.FromResult(true);
            });

    Assert.True(result);

    Assert.Equal(
        2,
        fixture.TransactionManager.BeginCount);

    Assert.Equal(
        1,
        fixture.TransactionManager.CommitCount);

    Assert.Equal(
        1,
        fixture.TransactionManager.SuccessfulCommitCount);

    Assert.Equal(
        0,
        fixture.TransactionManager.RollbackCount);

    Assert.Equal(
        1,
        fixture.TransactionManager.DisposeCount);

    Assert.False(
        fixture.Context
            .HasActiveSerializablePersistenceScope);

    Assert.Null(
        fixture.TransactionManager.CurrentTransaction);

    Assert.Equal(
        new[]
        {
            "Begin",
            "Begin",
            "Commit",
            "Dispose"
        },
        fixture.TransactionManager.Events);
}



[Fact]
public async Task CallbackFailure_RollsBackAndPreservesOriginalException()
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var originalFailure =
        new InvalidOperationException(
            "Injected business operation failure.");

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

    Assert.Equal(
        0,
        fixture.SaveInterceptor.AttemptCount);

    AssertRolledBackTransaction(fixture);
}



[Fact]
public async Task CallbackFailure_AfterSuccessfulSaveStillRollsBack()
{
    using var fixture =
        new SerializableTransactionTestFixture();

    var originalFailure =
        new InvalidOperationException(
            "Failure after successful persistence.");

    var actualFailure =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync<bool>(
                    async ct =>
                    {
                        await fixture.UnitOfWork.Users
                            .AddAsync(
                                SerializableTransactionTestFixture
                                    .CreateUser(),
                                ct);

                        await fixture.UnitOfWork
                            .SaveChangesAsync(ct);

                        Assert.False(
                            fixture.Context
                                .ChangeTracker.HasChanges());

                        throw originalFailure;
                    }));

    Assert.Same(
        originalFailure,
        actualFailure);

    Assert.Equal(
        1,
        fixture.SaveInterceptor.SuccessfulSaveCount);

    AssertRolledBackTransaction(fixture);
}



[Fact]
public async Task Cancellation_AfterCallbackPreventsCommit()
{
    using var fixture =
        new SerializableTransactionTestFixture();

    using var cancellationSource =
        new CancellationTokenSource();

    var originalToken =
        cancellationSource.Token;

    var exception =
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync(
                    ct =>
                    {
                        Assert.Equal(
                            originalToken,
                            ct);

                        cancellationSource.Cancel();

                        // The callback returns normally,
                        // but the transaction must not commit.
                        return Task.FromResult(true);
                    },
                    originalToken));

    Assert.Equal(
        originalToken,
        exception.CancellationToken);

    Assert.True(
        originalToken.IsCancellationRequested);

    AssertRolledBackTransaction(fixture);
}



[Fact]
public async Task Cancellation_RollbackDoesNotUseCancelledRequestToken()
{
    using var fixture =
        new SerializableTransactionTestFixture();

    using var cancellationSource =
        new CancellationTokenSource();

    var requestToken =
        cancellationSource.Token;

    await Assert.ThrowsAnyAsync<OperationCanceledException>(
        () => fixture.UnitOfWork
            .ExecuteSerializableAsync<bool>(
                ct =>
                {
                    fixture.Context.AppUsers.Add(
                        SerializableTransactionTestFixture
                            .CreateUser());

                    cancellationSource.Cancel();

                    ct.ThrowIfCancellationRequested();

                    return Task.FromResult(true);
                },
                requestToken));

    Assert.True(
        requestToken.IsCancellationRequested);

    Assert.Equal(
        CancellationToken.None,
        fixture.TransactionManager.LastRollbackToken);

    Assert.False(
        fixture.TransactionManager
            .LastRollbackToken.IsCancellationRequested);

    AssertRolledBackTransaction(fixture);
}



}
