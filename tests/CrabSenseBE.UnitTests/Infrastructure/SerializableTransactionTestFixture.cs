
using System.Data;
using System.Data.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Moq;

namespace CrabSenseBE.UnitTests.Infrastructure;

internal sealed class SerializableTransactionTestFixture
    : IDisposable
{
    public AppDbContext Context { get; }

    public UnitOfWork UnitOfWork { get; }

    public ControlledSerializableTransactionManager
        TransactionManager { get; }

    public ControlledPersistenceInterceptor
        SaveInterceptor { get; } = new();


public SerializableTransactionTestFixture(
    Func<DbContextOptions<AppDbContext>, AppDbContext>?
        contextFactory = null)
{
    var options =
        new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(
                "Host=127.0.0.1;" +
                "Port=1;" +
                "Database=wf01_transaction_tests;" +
                "Username=unused;" +
                "Password=unused;" +
                "Timeout=1;" +
                "Pooling=false")
            .ReplaceService<
                IDbContextTransactionManager,
                ControlledSerializableTransactionManager>()
            .AddInterceptors(
                SaveInterceptor,
                new RejectDatabaseConnectionInterceptor())
            .Options;

    Context = contextFactory is null
        ? new AppDbContext(options)
        : contextFactory(options);

    UnitOfWork = new UnitOfWork(Context);

    TransactionManager =
        (ControlledSerializableTransactionManager)
            Context.GetService<
                IDbContextTransactionManager>();
}


    public static AppUser CreateUser()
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

    public void Dispose()
    {
        UnitOfWork.Dispose();
    }
}

/// <summary>
/// Provides deterministic transaction lifecycle behavior
/// without opening a relational database connection.
/// </summary>
internal sealed class ControlledSerializableTransactionManager
    : IRelationalTransactionManager
{
    public ControlledSerializableTransactionManager()
    {
    }

    public int BeginCount { get; private set; }

    public int CommitCount { get; private set; }

    public int SuccessfulCommitCount { get; private set; }

    public int RollbackCount { get; private set; }

    public int SuccessfulRollbackCount { get; private set; }

    public int DisposeCount { get; private set; }

    public IsolationLevel? LastIsolationLevel { get; private set; }

    public CancellationToken LastBeginToken { get; private set; }

    public CancellationToken LastCommitToken { get; private set; }

    public CancellationToken LastRollbackToken { get; private set; }

    public Exception? BeginFailure { get; set; }

    public Exception? CommitFailure { get; set; }

    public Exception? RollbackFailure { get; set; }

    public Exception? DisposeFailure { get; set; }

    public IDbContextTransaction? CurrentTransaction
    {
        get;
        private set;
    }

    public List<string> Events { get; } = new();

    public IDbContextTransaction BeginTransaction()
    {
        return BeginTransaction(
            IsolationLevel.Unspecified);
    }

    public Task<IDbContextTransaction> BeginTransactionAsync(
        CancellationToken cancellationToken = default)
    {
        return BeginTransactionAsync(
            IsolationLevel.Unspecified,
            cancellationToken);
    }

    public IDbContextTransaction BeginTransaction(
        IsolationLevel isolationLevel)
    {
        BeginCount++;

        LastIsolationLevel = isolationLevel;

        Events.Add("Begin");

        if (BeginFailure is not null)
        {
            throw BeginFailure;
        }

        if (CurrentTransaction is not null)
        {
            throw new InvalidOperationException(
                "A controlled transaction is already active.");
        }

        var transaction =
            new Mock<IDbContextTransaction>(
                MockBehavior.Strict);

        transaction
            .SetupGet(x => x.TransactionId)
            .Returns(Guid.NewGuid());

        transaction
            .SetupGet(x => x.SupportsSavepoints)
            .Returns(false);

        transaction
            .Setup(x => x.Commit())
            .Callback(CommitCore);

        transaction
            .Setup(x => x.CommitAsync(
                It.IsAny<CancellationToken>()))
            .Returns((CancellationToken ct) =>
            {
                LastCommitToken = ct;

                ct.ThrowIfCancellationRequested();

                CommitCore();

                return Task.CompletedTask;
            });

        transaction
            .Setup(x => x.Rollback())
            .Callback(RollbackCore);

        transaction
            .Setup(x => x.RollbackAsync(
                It.IsAny<CancellationToken>()))
            .Returns((CancellationToken ct) =>
            {
                LastRollbackToken = ct;

                ct.ThrowIfCancellationRequested();

                RollbackCore();

                return Task.CompletedTask;
            });

        transaction
            .Setup(x => x.Dispose())
            .Callback(DisposeCore);

        transaction
            .Setup(x => x.DisposeAsync())
            .Returns(() =>
            {
                DisposeCore();

                return ValueTask.CompletedTask;
            });

        CurrentTransaction = transaction.Object;

        return CurrentTransaction;
    }

    public Task<IDbContextTransaction> BeginTransactionAsync(
        IsolationLevel isolationLevel,
        CancellationToken cancellationToken = default)
    {
        LastBeginToken = cancellationToken;

        cancellationToken.ThrowIfCancellationRequested();

        return Task.FromResult(
            BeginTransaction(isolationLevel));
    }

    private void CommitCore()
    {
        CommitCount++;

        Events.Add("Commit");

        if (CommitFailure is not null)
        {
            throw CommitFailure;
        }

        SuccessfulCommitCount++;
    }

    private void RollbackCore()
    {
        RollbackCount++;

        Events.Add("Rollback");

        if (RollbackFailure is not null)
        {
            throw RollbackFailure;
        }

        SuccessfulRollbackCount++;
    }

    private void DisposeCore()
    {
        DisposeCount++;

        Events.Add("Dispose");

        if (DisposeFailure is not null)
        {
            throw DisposeFailure;
        }

        CurrentTransaction = null;
    }

    public void CommitTransaction()
    {
        var transaction = CurrentTransaction
            ?? throw new InvalidOperationException(
                "No controlled transaction is active.");

        transaction.Commit();
    }

    public Task CommitTransactionAsync(
        CancellationToken cancellationToken = default)
    {
        var transaction = CurrentTransaction
            ?? throw new InvalidOperationException(
                "No controlled transaction is active.");

        return transaction.CommitAsync(
            cancellationToken);
    }

    public void RollbackTransaction()
    {
        var transaction = CurrentTransaction
            ?? throw new InvalidOperationException(
                "No controlled transaction is active.");

        transaction.Rollback();
    }

    public Task RollbackTransactionAsync(
        CancellationToken cancellationToken = default)
    {
        var transaction = CurrentTransaction
            ?? throw new InvalidOperationException(
                "No controlled transaction is active.");

        return transaction.RollbackAsync(
            cancellationToken);
    }

    public IDbContextTransaction? UseTransaction(
        DbTransaction? transaction)
    {
        throw new NotSupportedException(
            "External database transactions are not supported " +
            "by the controlled transaction manager.");
    }

    public IDbContextTransaction? UseTransaction(
        DbTransaction? transaction,
        Guid transactionId)
    {
        throw new NotSupportedException(
            "External database transactions are not supported " +
            "by the controlled transaction manager.");
    }

    public Task<IDbContextTransaction?> UseTransactionAsync(
        DbTransaction? transaction,
        CancellationToken cancellationToken = default)
    {
        throw new NotSupportedException(
            "External database transactions are not supported " +
            "by the controlled transaction manager.");
    }

    public Task<IDbContextTransaction?> UseTransactionAsync(
        DbTransaction? transaction,
        Guid transactionId,
        CancellationToken cancellationToken = default)
    {
        throw new NotSupportedException(
            "External database transactions are not supported " +
            "by the controlled transaction manager.");
    }

    public void ResetState()
    {
        CurrentTransaction = null;
    }

    public Task ResetStateAsync(
        CancellationToken cancellationToken = default)
    {
        ResetState();

        return Task.CompletedTask;
    }
}

/// <summary>
/// Injects deterministic SaveChanges failures or
/// suppresses database command execution during tests.
/// </summary>
internal sealed class ControlledPersistenceInterceptor
    : SaveChangesInterceptor
{
    public int AttemptCount { get; private set; }

    public int SuccessfulSaveCount { get; private set; }

    public Exception? Failure { get; set; }

    public bool SuppressDatabaseSave { get; set; } = true;

    private InterceptionResult<int> HandleSaving(
        DbContextEventData eventData,
        InterceptionResult<int> result)
    {
        AttemptCount++;

        if (Failure is not null)
        {
            throw Failure;
        }

        if (!SuppressDatabaseSave)
        {
            throw new InvalidOperationException(
                "Real database saves are forbidden " +
                "in transaction lifecycle tests.");
        }

        var context = eventData.Context
            ?? throw new InvalidOperationException(
                "The persistence context is required.");

        var affectedEntries = context.ChangeTracker
            .Entries()
            .Count(entry =>
                entry.State == EntityState.Added ||
                entry.State == EntityState.Modified ||
                entry.State == EntityState.Deleted);

        // Simulate successful persistence without
        // executing any database command.
        context.ChangeTracker.AcceptAllChanges();

        return InterceptionResult<int>
            .SuppressWithResult(affectedEntries);
    }

    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData,
        InterceptionResult<int> result)
    {
        return HandleSaving(
            eventData,
            result);
    }

    public override ValueTask<InterceptionResult<int>>
        SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
    {
        return ValueTask.FromResult(
            HandleSaving(eventData, result));
    }

    public override int SavedChanges(
        SaveChangesCompletedEventData eventData,
        int result)
    {
        SuccessfulSaveCount++;

        return result;
    }

    public override ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        SuccessfulSaveCount++;

        return ValueTask.FromResult(result);
    }
}

/// <summary>
/// Fails immediately if any test attempts to open
/// a real relational database connection.
/// </summary>
internal sealed class RejectDatabaseConnectionInterceptor
    : DbConnectionInterceptor
{
    public override InterceptionResult ConnectionOpening(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result)
    {
        throw new InvalidOperationException(
            "Real database connections are forbidden " +
            "in transaction lifecycle tests.");
    }

    public override ValueTask<InterceptionResult>
        ConnectionOpeningAsync(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default)
    {
        throw new InvalidOperationException(
            "Real database connections are forbidden " +
            "in transaction lifecycle tests.");
    }
}
