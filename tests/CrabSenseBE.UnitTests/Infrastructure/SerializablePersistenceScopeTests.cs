
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Xunit;

namespace CrabSenseBE.UnitTests.Infrastructure;

public sealed class SerializablePersistenceScopeTests
{
    private static readonly InMemoryDatabaseRoot DatabaseRoot = new();

    private sealed class ControlledSaveInterceptor
        : SaveChangesInterceptor
    {
        public Exception? Failure { get; set; }

        public int AttemptCount { get; private set; }

        public override InterceptionResult<int> SavingChanges(
            DbContextEventData eventData,
            InterceptionResult<int> result)
        {
            AttemptCount++;

            if (Failure is not null)
            {
                throw Failure;
            }

            return result;
        }

        public override ValueTask<InterceptionResult<int>>
            SavingChangesAsync(
                DbContextEventData eventData,
                InterceptionResult<int> result,
                CancellationToken cancellationToken = default)
        {
            AttemptCount++;

            if (Failure is not null)
            {
                throw Failure;
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed class TestFixture : IDisposable
    {
        public ControlledSaveInterceptor Interceptor { get; }
            = new();

        public AppDbContext Context { get; }

        public UnitOfWork UnitOfWork { get; }

        public TestFixture()
        {
            var options =
                new DbContextOptionsBuilder<AppDbContext>()
                    .UseInMemoryDatabase(
                        $"wf01-persistence-{Guid.NewGuid():N}",
                        DatabaseRoot)
                    .AddInterceptors(Interceptor)
                    .Options;

            Context = new AppDbContext(options);

            UnitOfWork = new UnitOfWork(Context);
        }

        public void BeginScope()
        {
            Context.BeginSerializablePersistenceScope();
        }

        public void EndScope()
        {
            Context.EndSerializablePersistenceScope();
        }

        public void Dispose()
        {
            UnitOfWork.Dispose();
        }
    }

    private static async Task<int> SaveAsync(
        TestFixture fixture,
        string entryPoint,
        CancellationToken ct = default)
    {
        return entryPoint switch
        {
            "UnitOfWork" =>
                await fixture.UnitOfWork.SaveChangesAsync(ct),

            "SyncDefault" =>
                fixture.Context.SaveChanges(),

            "SyncAcceptTrue" =>
                fixture.Context.SaveChanges(true),

            "SyncAcceptFalse" =>
                fixture.Context.SaveChanges(false),

            "AsyncDefault" =>
                await fixture.Context.SaveChangesAsync(ct),

            "AsyncAcceptTrue" =>
                await fixture.Context.SaveChangesAsync(true, ct),

            "AsyncAcceptFalse" =>
                await fixture.Context.SaveChangesAsync(false, ct),

            _ => throw new ArgumentOutOfRangeException(
                nameof(entryPoint))
        };
    }

    private static AppUser CreateUser()
    {
        return new AppUser
        {
            Id = Guid.NewGuid(),
            Username = $"staff-{Guid.NewGuid():N}",
            Email = $"{Guid.NewGuid():N}@example.test",
            FullName = "Transaction Test Staff",
            PasswordHash = "test-only-password-hash",
            Role = UserRole.FarmStaff,
            IsActive = true
        };
    }


[Theory]
[InlineData("UnitOfWork")]
[InlineData("SyncDefault")]
[InlineData("SyncAcceptTrue")]
[InlineData("SyncAcceptFalse")]
[InlineData("AsyncDefault")]
[InlineData("AsyncAcceptTrue")]
[InlineData("AsyncAcceptFalse")]
public async Task SaveFailure_AllEntryPointsRecordOriginalFailure(
    string entryPoint)
{
    using var fixture = new TestFixture();

    fixture.BeginScope();

    var originalFailure = new InvalidOperationException(
        "Injected persistence failure.");

    fixture.Interceptor.Failure = originalFailure;

    var actualFailure =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => SaveAsync(fixture, entryPoint));

    Assert.Same(originalFailure, actualFailure);

    Assert.Equal(
        1,
        fixture.Interceptor.AttemptCount);

    Assert.True(
        fixture.Context.HasActiveSerializablePersistenceScope);

    var recordedFailure =
        Assert.Throws<InvalidOperationException>(
            () => fixture.Context
                .ThrowIfSerializablePersistenceFailed());

    Assert.Same(originalFailure, recordedFailure);

    fixture.EndScope();

    Assert.False(
        fixture.Context.HasActiveSerializablePersistenceScope);
}



[Theory]
[InlineData("Clear")]
[InlineData("AcceptAllChanges")]
[InlineData("Detach")]
public async Task SaveFailure_TrackerCleanupCannotRestorePersistence(
    string cleanupMethod)
{
    using var fixture = new TestFixture();

    fixture.BeginScope();

    var user = CreateUser();

    fixture.Context.AppUsers.Add(user);

    var originalFailure = new InvalidOperationException(
        "Injected persistence failure.");

    fixture.Interceptor.Failure = originalFailure;

    var firstFailure =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork.SaveChangesAsync());

    Assert.Same(originalFailure, firstFailure);

    switch (cleanupMethod)
    {
        case "Clear":
            fixture.Context.ChangeTracker.Clear();
            break;

        case "AcceptAllChanges":
            fixture.Context.ChangeTracker.AcceptAllChanges();
            break;

        case "Detach":
            fixture.Context.Entry(user).State =
                EntityState.Detached;
            break;

        default:
            throw new ArgumentOutOfRangeException(
                nameof(cleanupMethod));
    }

    Assert.False(
        fixture.Context.ChangeTracker.HasChanges());

    fixture.Interceptor.Failure = null;

    var recordedFailure =
        Assert.Throws<InvalidOperationException>(
            () => fixture.Context
                .ThrowIfSerializablePersistenceFailed());

    Assert.Same(originalFailure, recordedFailure);

    var laterSaveFailure =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork.SaveChangesAsync());

    Assert.Same(originalFailure, laterSaveFailure);

    // The rejected second save must never reach EF's
    // persistence pipeline.
    Assert.Equal(
        1,
        fixture.Interceptor.AttemptCount);

    fixture.EndScope();
}



[Fact]
public async Task SaveFailure_FirstExceptionRemainsAuthoritative()
{
    using var fixture = new TestFixture();

    fixture.BeginScope();

    var firstFailure = new InvalidOperationException(
        "First persistence failure.");

    var secondFailure = new InvalidOperationException(
        "Second persistence failure.");

    fixture.Interceptor.Failure = firstFailure;

    var firstResult =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork.SaveChangesAsync());

    Assert.Same(firstFailure, firstResult);

    fixture.Context.RecordSerializablePersistenceFailure(
        secondFailure);

    fixture.Interceptor.Failure = secondFailure;

    var recordedFailure =
        Assert.Throws<InvalidOperationException>(
            () => fixture.Context
                .ThrowIfSerializablePersistenceFailed());

    Assert.Same(firstFailure, recordedFailure);

    var secondResult =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.Context.SaveChangesAsync());

    Assert.Same(firstFailure, secondResult);

    Assert.Equal(
        1,
        fixture.Interceptor.AttemptCount);

    fixture.EndScope();
}



[Theory]
[InlineData("UnitOfWork")]
[InlineData("SyncDefault")]
[InlineData("SyncAcceptTrue")]
[InlineData("SyncAcceptFalse")]
[InlineData("AsyncDefault")]
[InlineData("AsyncAcceptTrue")]
[InlineData("AsyncAcceptFalse")]
public async Task SaveFailure_AllLaterEntryPointsAreBlocked(
    string laterEntryPoint)
{
    using var fixture = new TestFixture();

    fixture.BeginScope();

    var originalFailure = new InvalidOperationException(
        "Original persistence failure.");

    fixture.Interceptor.Failure = originalFailure;

    await Assert.ThrowsAsync<InvalidOperationException>(
        () => fixture.UnitOfWork.SaveChangesAsync());

    fixture.Context.ChangeTracker.Clear();

    fixture.Interceptor.Failure = null;

    var laterFailure =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => SaveAsync(
                fixture,
                laterEntryPoint));

    Assert.Same(originalFailure, laterFailure);

    Assert.Equal(
        1,
        fixture.Interceptor.AttemptCount);

    fixture.EndScope();
}



[Theory]
[InlineData("UnitOfWork")]
[InlineData("AsyncDefault")]
[InlineData("AsyncAcceptTrue")]
[InlineData("AsyncAcceptFalse")]
public async Task CancelledSave_MarksPersistenceScopeAsFailed(
    string entryPoint)
{
    using var fixture = new TestFixture();

    fixture.BeginScope();

    using var cancellationSource =
        new CancellationTokenSource();

    cancellationSource.Cancel();

    var actualFailure =
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => SaveAsync(
                fixture,
                entryPoint,
                cancellationSource.Token));

    Assert.Equal(
        cancellationSource.Token,
        actualFailure.CancellationToken);

    var recordedFailure =
        Assert.ThrowsAny<OperationCanceledException>(
            () => fixture.Context
                .ThrowIfSerializablePersistenceFailed());

    Assert.Same(actualFailure, recordedFailure);

    Assert.Equal(
        0,
        fixture.Interceptor.AttemptCount);

    var laterFailure =
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => fixture.UnitOfWork.SaveChangesAsync(
                CancellationToken.None));

    Assert.Same(actualFailure, laterFailure);

    Assert.Equal(
        0,
        fixture.Interceptor.AttemptCount);

    fixture.EndScope();
}



[Fact]
public async Task HealthyScope_AllowsMultipleSuccessfulSaves()
{
    using var fixture = new TestFixture();

    fixture.BeginScope();

    var firstUser = CreateUser();

    fixture.Context.AppUsers.Add(firstUser);

    var firstResult =
        await fixture.UnitOfWork.SaveChangesAsync();

    Assert.Equal(1, firstResult);

    fixture.Context
        .ThrowIfSerializablePersistenceFailed();

    var secondUser = CreateUser();

    fixture.Context.AppUsers.Add(secondUser);

    var secondResult =
        await fixture.Context.SaveChangesAsync();

    Assert.Equal(1, secondResult);

    fixture.Context
        .ThrowIfSerializablePersistenceFailed();

    Assert.Equal(
        2,
        fixture.Interceptor.AttemptCount);

    Assert.False(
        fixture.Context.ChangeTracker.HasChanges());

    fixture.EndScope();

    Assert.False(
        fixture.Context.HasActiveSerializablePersistenceScope);
}



[Fact]
public async Task NestedScope_CannotResetOriginalFailure()
{
    using var fixture = new TestFixture();

    fixture.BeginScope();

    var originalFailure = new InvalidOperationException(
        "Original persistence failure.");

    fixture.Interceptor.Failure = originalFailure;

    await Assert.ThrowsAsync<InvalidOperationException>(
        () => fixture.UnitOfWork.SaveChangesAsync());

    Assert.Throws<InvalidOperationException>(
        () => fixture.BeginScope());

    Assert.True(
        fixture.Context.HasActiveSerializablePersistenceScope);

    var recordedFailure =
        Assert.Throws<InvalidOperationException>(
            () => fixture.Context
                .ThrowIfSerializablePersistenceFailed());

    Assert.Same(originalFailure, recordedFailure);

    fixture.EndScope();
}



[Fact]
public async Task NewScope_DoesNotInheritPreviousFailure()
{
    using var fixture = new TestFixture();

    fixture.BeginScope();

    fixture.Interceptor.Failure =
        new InvalidOperationException(
            "Failure in first scope.");

    await Assert.ThrowsAsync<InvalidOperationException>(
        () => fixture.UnitOfWork.SaveChangesAsync());

    fixture.EndScope();

    fixture.Context.ChangeTracker.Clear();

    fixture.Interceptor.Failure = null;

    fixture.BeginScope();

    fixture.Context
        .ThrowIfSerializablePersistenceFailed();

    fixture.Context.AppUsers.Add(CreateUser());

    var result =
        await fixture.UnitOfWork.SaveChangesAsync();

    Assert.Equal(1, result);

    Assert.Equal(
        2,
        fixture.Interceptor.AttemptCount);

    fixture.EndScope();

    Assert.False(
        fixture.Context.HasActiveSerializablePersistenceScope);
}



[Fact]
public async Task FailureState_IsIsolatedBetweenContexts()
{
    using var failedFixture = new TestFixture();

    using var healthyFixture = new TestFixture();

    failedFixture.BeginScope();
    healthyFixture.BeginScope();

    var originalFailure = new InvalidOperationException(
        "Failure in first context.");

    failedFixture.Interceptor.Failure =
        originalFailure;

    await Assert.ThrowsAsync<InvalidOperationException>(
        () => failedFixture.UnitOfWork.SaveChangesAsync());

    healthyFixture.Context
        .ThrowIfSerializablePersistenceFailed();

    healthyFixture.Context.AppUsers.Add(CreateUser());

    var result =
        await healthyFixture.UnitOfWork.SaveChangesAsync();

    Assert.Equal(1, result);

    Assert.Equal(
        1,
        healthyFixture.Interceptor.AttemptCount);

    var failedContextException =
        Assert.Throws<InvalidOperationException>(
            () => failedFixture.Context
                .ThrowIfSerializablePersistenceFailed());

    Assert.Same(
        originalFailure,
        failedContextException);

    failedFixture.EndScope();
    healthyFixture.EndScope();
}



[Fact]
public async Task SaveFailure_OutsideScopeDoesNotCreateStickyFailure()
{
    using var fixture = new TestFixture();

    var originalFailure = new InvalidOperationException(
        "Failure outside protected scope.");

    fixture.Interceptor.Failure =
        originalFailure;

    var actualFailure =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork.SaveChangesAsync());

    Assert.Same(originalFailure, actualFailure);

    Assert.False(
        fixture.Context.HasActiveSerializablePersistenceScope);

    fixture.Context
        .ThrowIfSerializablePersistenceFailed();

    fixture.Context.ChangeTracker.Clear();

    fixture.Interceptor.Failure = null;

    fixture.BeginScope();

    fixture.Context.AppUsers.Add(CreateUser());

    var result =
        await fixture.UnitOfWork.SaveChangesAsync();

    Assert.Equal(1, result);

    Assert.Equal(
        2,
        fixture.Interceptor.AttemptCount);

    fixture.EndScope();
}



[Theory]
[InlineData("UnitOfWork")]
[InlineData("SyncDefault")]
[InlineData("SyncAcceptTrue")]
[InlineData("SyncAcceptFalse")]
[InlineData("AsyncDefault")]
[InlineData("AsyncAcceptTrue")]
[InlineData("AsyncAcceptFalse")]
public async Task CleanupFailure_BlocksAllPersistenceEntryPoints(
    string entryPoint)
{
    using var fixture = new TestFixture();

    fixture.Context.MarkPersistenceCleanupFailed();

    var exception =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => SaveAsync(fixture, entryPoint));

    Assert.Contains(
        "transaction cleanup failure",
        exception.Message);

    Assert.Equal(
        0,
        fixture.Interceptor.AttemptCount);
}



[Fact]
public async Task CleanupFailure_EndingScopeDoesNotRestoreContext()
{
    using var fixture = new TestFixture();

    fixture.BeginScope();

    fixture.Context.MarkPersistenceCleanupFailed();

    fixture.EndScope();

    Assert.False(
        fixture.Context.HasActiveSerializablePersistenceScope);

    Assert.Throws<InvalidOperationException>(
        () => fixture.BeginScope());

    Assert.Throws<InvalidOperationException>(
        () => fixture.Context
            .EnsurePersistenceContextUsable());

    await Assert.ThrowsAsync<InvalidOperationException>(
        () => fixture.UnitOfWork.SaveChangesAsync());

    Assert.Equal(
        0,
        fixture.Interceptor.AttemptCount);
}



[Fact]
public async Task CleanupFailure_AnotherUnitOfWorkCannotBypassProtection()
{
    using var fixture = new TestFixture();

    fixture.Context.MarkPersistenceCleanupFailed();

    var anotherUnitOfWork =
        new UnitOfWork(fixture.Context);

    var exception =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => anotherUnitOfWork.SaveChangesAsync());

    Assert.Contains(
        "transaction cleanup failure",
        exception.Message);

    Assert.Equal(
        0,
        fixture.Interceptor.AttemptCount);
}



[Fact]
public async Task SerializableOperation_RejectsNonRelationalProvider()
{
    using var fixture = new TestFixture();

    var operationExecuted = false;

    var exception =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork.ExecuteSerializableAsync(
                ct =>
                {
                    operationExecuted = true;

                    return Task.FromResult(true);
                }));

    Assert.Contains(
        "relational database",
        exception.Message);

    Assert.False(operationExecuted);

    Assert.False(
        fixture.Context.HasActiveSerializablePersistenceScope);

    Assert.Equal(
        0,
        fixture.Interceptor.AttemptCount);
}



[Fact]
public async Task SerializableOperation_RejectsPoisonedContext()
{
    using var fixture = new TestFixture();

    fixture.Context.MarkPersistenceCleanupFailed();

    var operationExecuted = false;

    var exception =
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.UnitOfWork.ExecuteSerializableAsync(
                ct =>
                {
                    operationExecuted = true;

                    return Task.FromResult(true);
                }));

    Assert.Contains(
        "transaction cleanup failure",
        exception.Message);

    Assert.False(operationExecuted);

    Assert.Equal(
        0,
        fixture.Interceptor.AttemptCount);
}



[Fact]
public async Task SerializableOperation_PreCancelledRequestCannotExecute()
{
    using var fixture = new TestFixture();

    using var cancellationSource =
        new CancellationTokenSource();

    cancellationSource.Cancel();

    var operationExecuted = false;

    var exception =
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => fixture.UnitOfWork.ExecuteSerializableAsync(
                ct =>
                {
                    operationExecuted = true;

                    return Task.FromResult(true);
                },
                cancellationSource.Token));

    Assert.Equal(
        cancellationSource.Token,
        exception.CancellationToken);

    Assert.False(operationExecuted);

    Assert.False(
        fixture.Context.HasActiveSerializablePersistenceScope);
}



[Fact]
public async Task SerializableOperation_RejectsNullCallback()
{
    using var fixture = new TestFixture();

    var exception =
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => fixture.UnitOfWork
                .ExecuteSerializableAsync<bool>(null!));

    Assert.Equal(
        "operation",
        exception.ParamName);

    Assert.False(
        fixture.Context.HasActiveSerializablePersistenceScope);

    Assert.Equal(
        0,
        fixture.Interceptor.AttemptCount);
}

}
