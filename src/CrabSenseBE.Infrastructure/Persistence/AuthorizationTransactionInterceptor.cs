
using System.Data.Common;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CrabSenseBE.Infrastructure.Persistence;

/// <summary>
/// Protects Staff business transactions against authorization
/// revocation between request validation and database commit.
/// </summary>
internal sealed class AuthorizationTransactionInterceptor
    : DbTransactionInterceptor
{
    internal static readonly AuthorizationTransactionInterceptor
        Instance = new();

    private AuthorizationTransactionInterceptor()
    {
    }

    public override InterceptionResult TransactionCommitting(
        DbTransaction transaction,
        TransactionEventData eventData,
        InterceptionResult result)
    {
        if (eventData.Context is not AppDbContext db
            || db.StaffCommitAuthorization is not { } authorization)
        {
            return result;
        }

        try
        {
            db.EnsureStaffCommitAuthorizationUsable();

            using var command = CreateAuthorizationCommand(
                db,
                transaction,
                authorization.UserId);

            using var reader = command.ExecuteReader();

            ValidateAccount(
                reader.Read(),
                reader,
                authorization.Role,
                authorization.TokenVersion);

            return result;
        }
        catch
        {
            db.MarkStaffCommitAuthorizationFailed();
            throw;
        }
    }

    public override async ValueTask<InterceptionResult>
        TransactionCommittingAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default)
    {
        if (eventData.Context is not AppDbContext db
            || db.StaffCommitAuthorization is not { } authorization)
        {
            return result;
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            db.EnsureStaffCommitAuthorizationUsable();

            await using var command =
                CreateAuthorizationCommand(
                    db,
                    transaction,
                    authorization.UserId);

            await using var reader =
                await command.ExecuteReaderAsync(
                    cancellationToken);

            ValidateAccount(
                await reader.ReadAsync(cancellationToken),
                reader,
                authorization.Role,
                authorization.TokenVersion);

            cancellationToken.ThrowIfCancellationRequested();

            return result;
        }
        catch
        {
            db.MarkStaffCommitAuthorizationFailed();
            throw;
        }
    }

    private static DbCommand CreateAuthorizationCommand(
        AppDbContext db,
        DbTransaction transaction,
        Guid userId)
    {
        var entityType = db.Model.FindEntityType(
            typeof(AppUser))
            ?? throw new InvalidOperationException(
                "The account entity mapping is unavailable.");

        var tableName = entityType.GetTableName()
            ?? throw new InvalidOperationException(
                "The account table mapping is unavailable.");

        var schema = entityType.GetSchema()
            ?? db.Model.GetDefaultSchema()
            ?? "public";

        var storeObject = StoreObjectIdentifier.Table(
            tableName,
            schema);

        string Column(string propertyName)
        {
            var property = entityType.FindProperty(propertyName)
                ?? throw new InvalidOperationException(
                    $"Missing account property: {propertyName}.");

            var columnName =
                property.GetColumnName(storeObject)
                ?? throw new InvalidOperationException(
                    $"Missing account column: {propertyName}.");

            return QuoteIdentifier(columnName);
        }

        var idColumn = Column(nameof(AppUser.Id));

        var activeColumn = Column(nameof(AppUser.IsActive));

        var roleColumn = Column(nameof(AppUser.Role));

        var tokenColumn = Column(nameof(AppUser.TokenVersion));

        var connection = transaction.Connection
            ?? throw new InvalidOperationException(
                "The business transaction connection is unavailable.");

        var command = connection.CreateCommand();

        command.Transaction = transaction;

        command.CommandTimeout = 5;

        command.CommandText = $"""
            SELECT
                {activeColumn},
                {roleColumn},
                {tokenColumn}
            FROM {QuoteIdentifier(schema)}.{QuoteIdentifier(tableName)}
            WHERE {idColumn} = @userId
            FOR SHARE
            """;

        var parameter = command.CreateParameter();

        parameter.ParameterName = "userId";

        parameter.Value = userId;

        command.Parameters.Add(parameter);

        return command;
    }

    private static void ValidateAccount(
        bool exists,
        DbDataReader reader,
        string expectedRole,
        int expectedTokenVersion)
    {
        if (!exists
            || !reader.GetBoolean(0)
            || !string.Equals(
                reader.GetString(1),
                expectedRole,
                StringComparison.Ordinal)
            || reader.GetInt32(2) != expectedTokenVersion)
        {
            throw AppException.Unauthorized(
                "Access token has been revoked. "
                + "The business transaction cannot commit.");
        }
    }

    private static string QuoteIdentifier(string identifier)
    {
        return "\"" + identifier.Replace("\"", "\"\"") + "\"";
    }
}
