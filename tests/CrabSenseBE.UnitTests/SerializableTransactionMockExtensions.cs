
using CrabSenseBE.Domain.Interfaces;
using Moq;

namespace CrabSenseBE.UnitTests;

/// <summary>
/// Executes serializable operation callbacks in mocked
/// unit-of-work tests.
///
/// This helper does not emulate database transactions,
/// isolation levels, rollback, or concurrency behavior.
/// Those guarantees must be verified by integration tests.
/// </summary>
internal static class SerializableTransactionMockExtensions
{
    public static void SetupSerializableExecution<TResult>(
        this Mock<IUnitOfWork> uow)
    {
        ArgumentNullException.ThrowIfNull(uow);

        uow.Setup(x => x.ExecuteSerializableAsync<TResult>(
                It.IsAny<Func<CancellationToken, Task<TResult>>>(),
                It.IsAny<CancellationToken>()))
            .Returns((
                Func<CancellationToken, Task<TResult>> operation,
                CancellationToken ct) =>
            {
                ct.ThrowIfCancellationRequested();

                return operation(ct);
            });
    }
}
