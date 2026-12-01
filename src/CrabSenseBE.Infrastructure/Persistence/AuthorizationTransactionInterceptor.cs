
using System.Data.Common;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Infrastructure.Persistence;

/// <summary>
/// Protects operational business transactions against account
/// authorization revocation between request validation
/// and database commit.
///
/// Supports Farm Staff and Farm Manager authorization contexts.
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

        // Lock and validate the authenticated account first.
        using (var command = CreateAuthorizationCommand(
            db,
            transaction,
            authorization.UserId))
        {
            using var reader = command.ExecuteReader();

            ValidateAccount(
                reader.Read(),
                reader,
                authorization.Role,
                authorization.TokenVersion);
        }

        // The previous reader must be disposed before another
        // command is executed on the same PostgreSQL connection.
        if (string.Equals(
                authorization.Role,
                nameof(UserRole.FarmManager),
                StringComparison.Ordinal))
        {
            ValidateManagerAuthorization(
                transaction,
                authorization.UserId);
        }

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

        // Lock and validate the authenticated account first.
        await using (var command = CreateAuthorizationCommand(
            db,
            transaction,
            authorization.UserId))
        {
            await using var reader =
                await command.ExecuteReaderAsync(
                    cancellationToken);

            ValidateAccount(
                await reader.ReadAsync(cancellationToken),
                reader,
                authorization.Role,
                authorization.TokenVersion);
        }

        // Dispose the account reader before executing
        // the Manager-specific authorization command.
        if (string.Equals(
                authorization.Role,
                nameof(UserRole.FarmManager),
                StringComparison.Ordinal))
        {
            await ValidateManagerAuthorizationAsync(
                transaction,
                authorization.UserId,
                cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();

        return result;
    }
    catch
    {
        db.MarkStaffCommitAuthorizationFailed();
        throw;
    }
}



        /// <summary>
        /// Verifies and locks the existing authorization dependencies
        /// of a Farm Manager inside the business transaction.
        ///
        /// Manager assignment changes through UserAdminService must
        /// also advance the Manager account security generation.
        /// </summary>
        private static DbCommand CreateManagerAuthorizationCommand(
            DbTransaction transaction,
            Guid managerUserId)
        {
            var connection = transaction.Connection
                ?? throw new InvalidOperationException(
                    "The business transaction connection is unavailable.");

            var command = connection.CreateCommand();

            command.Transaction = transaction;
            command.CommandTimeout = 5;

            command.CommandText = """
                WITH valid_owner AS MATERIALIZED
                (
                    SELECT owner."Id"
                    FROM be."AppUsers" AS manager
                    INNER JOIN be."AppUsers" AS owner
                        ON owner."Id" =
                            manager."OwningFarmAdministratorId"
                    WHERE manager."Id" = @managerUserId
                        AND manager."IsActive" = TRUE
                        AND manager."Role" = 'FarmManager'
                        AND owner."IsActive" = TRUE
                        AND owner."Role" = 'FarmAdministrator'
                    FOR SHARE OF manager, owner
                ),
                manager_assignments AS MATERIALIZED
                (
                    SELECT assignment."FarmingAreaId"
                    FROM be."FarmManagerAssignments" AS assignment
                    WHERE assignment."ManagerUserId" = @managerUserId
                    FOR SHARE OF assignment
                ),
                area_ownership AS MATERIALIZED
                (
                    SELECT ownership."FarmingAreaId",
                        ownership."UserId"
                    FROM be."FarmingAreaAdministrators" AS ownership
                    INNER JOIN manager_assignments AS assignment
                        ON assignment."FarmingAreaId" =
                            ownership."FarmingAreaId"
                    FOR SHARE OF ownership
                )
                SELECT
                    EXISTS
                    (
                        SELECT 1 FROM valid_owner
                    )
                    AND EXISTS
                    (
                        SELECT 1 FROM manager_assignments
                    )
                    AND NOT EXISTS
                    (
                        SELECT 1
                        FROM manager_assignments AS assignment
                        WHERE NOT EXISTS
                        (
                            SELECT 1
                            FROM area_ownership AS ownership
                            INNER JOIN valid_owner AS owner
                                ON owner."Id" = ownership."UserId"
                            WHERE ownership."FarmingAreaId" =
                                assignment."FarmingAreaId"
                        )
                        OR EXISTS
                        (
                            SELECT 1
                            FROM area_ownership AS ownership
                            WHERE ownership."FarmingAreaId" =
                                assignment."FarmingAreaId"
                            AND NOT EXISTS
                            (
                                SELECT 1
                                FROM valid_owner AS owner
                                WHERE owner."Id" = ownership."UserId"
                            )
                        )
                    )
                    AND NOT EXISTS
                    (
                        SELECT 1
                        FROM be."FarmStaffAssignments" AS staff
                        WHERE staff."StaffUserId" = @managerUserId
                    );
                """;

            var parameter = command.CreateParameter();

            parameter.ParameterName = "managerUserId";
            parameter.Value = managerUserId;

            command.Parameters.Add(parameter);

            return command;
        }


private static void ValidateManagerAuthorization(
    DbTransaction transaction,
    Guid managerUserId)
{
    using var command =
        CreateManagerAuthorizationCommand(
            transaction,
            managerUserId);

    if (command.ExecuteScalar() is not true)
    {
        throw AppException.Forbidden(
            "The Farm Manager no longer has valid " +
            "operational authorization. " +
            "The business transaction cannot commit.");
    }
}

private static async Task ValidateManagerAuthorizationAsync(
    DbTransaction transaction,
    Guid managerUserId,
    CancellationToken ct)
{
    ct.ThrowIfCancellationRequested();

    await using var command =
        CreateManagerAuthorizationCommand(
            transaction,
            managerUserId);

    var result = await command.ExecuteScalarAsync(ct);

    if (result is not true)
    {
        throw AppException.Forbidden(
            "The Farm Manager no longer has valid " +
            "operational authorization. " +
            "The business transaction cannot commit.");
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
