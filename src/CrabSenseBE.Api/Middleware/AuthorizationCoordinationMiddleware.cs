
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using CrabSenseBE.Api.Controllers;
using Microsoft.AspNetCore.Mvc.Controllers;

namespace CrabSenseBE.Api.Middleware;

/// <summary>
/// Coordinates authenticated HTTP requests with administrative
/// mutations that may change account authorization.
///
/// Uses a separate PostgreSQL transaction for advisory locking
/// without replacing existing business transaction boundaries.
/// </summary>
public sealed class AuthorizationCoordinationMiddleware
{
    private const int LockNamespace = 437190;
    private const int AuthorizationLockKey = 4;

    private readonly RequestDelegate _next;


    public AuthorizationCoordinationMiddleware(
    RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(
        HttpContext context,
        AppDbContext db)
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            await _next(context);
            return;
        }

        // Preserve non-relational unit test hosts.
        // The production provider is PostgreSQL.
        if (!db.Database.IsNpgsql())
        {
            if (db.Database.IsRelational())
            {
                throw new InvalidOperationException(
                    "Authorization coordination requires PostgreSQL.");
            }

            await _next(context);
            return;
        }

        var rawUserId =
            context.User.FindFirstValue(
                JwtRegisteredClaimNames.Sub)
            ?? context.User.FindFirstValue(
                ClaimTypes.NameIdentifier);

        var rawRole =
            context.User.FindFirstValue(ClaimTypes.Role)
            ?? context.User.FindFirstValue("role");

        var rawTokenVersion =
            context.User.FindFirstValue("token_version");

        if (!Guid.TryParse(rawUserId, out var userId)
            || userId == Guid.Empty
            || !UserRoleParsing.TryParse(rawRole, out var role)
            || !int.TryParse(
                rawTokenVersion,
                out var tokenVersion))
        {
            throw AppException.Unauthorized(
                "Authenticated security claims are invalid.");
        }

        var isSelfSessionRevocation =
            IsSelfSessionRevocation(context);

        var isAdministrativeMutation =
            (role is UserRole.FarmAdministrator
                or UserRole.SystemAdministrator)
            && IsMutation(context.Request.Method);

        // Self-session revocation must be coordinated exclusively
        // with operational requests using the existing lock namespace.
        var requiresExclusiveCoordination =
            isAdministrativeMutation
            || isSelfSessionRevocation;

        var connectionString =
            db.Database.GetConnectionString();

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "Authorization coordination connection is unavailable.");
        }

        // Use a distinct connection pool for coordination.
        // The business DbContext keeps its own connection
        // and transaction ownership.
        var connectionOptions =
            new NpgsqlConnectionStringBuilder(
                connectionString)
            {
                ApplicationName =
                    "CrabSense.AuthorizationCoordination"
            };

        var ct = context.RequestAborted;

        await using var connection =
            new NpgsqlConnection(
                connectionOptions.ConnectionString);

        var openStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        await connection.OpenAsync(ct);
        if (context.Features.Get<DashboardTiming>() is { } timing)
            timing.OpenMs = System.Diagnostics.Stopwatch.GetElapsedTime(openStarted).TotalMilliseconds;

        await using var transaction =
            await connection.BeginTransactionAsync(ct);

        try
        {
            await AcquireLockAsync(
            connection,
            transaction,
            requiresExclusiveCoordination,
            ct);
        }
        catch (PostgresException ex)
            when (ex.SqlState == "55P03")
        {
            throw AppException.Conflict(
                "Account authorization is being updated. " +
                "Reload the current state before retrying.");
        }

        // Authentication may have loaded the AppUser before
        // the coordination lock was acquired.
        if (db.ChangeTracker.HasChanges())
        {
            throw new InvalidOperationException(
                "Authorization coordination cannot discard " +
                "pending business changes.");
        }

        db.ChangeTracker.Clear();

        var account = await db.AppUsers
            .AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => new
            {
                user.IsActive,
                user.Role,
                user.TokenVersion
            })
            .SingleOrDefaultAsync(ct);

        if (account is null
            || !account.IsActive
            || account.Role != role
            || !string.Equals(
                rawRole,
                account.Role.ToString(),
                StringComparison.Ordinal)
            || account.TokenVersion != tokenVersion)
        {
            throw AppException.Unauthorized(
                "Access token has been revoked.");
        }



        // Explicit self-session revocation changes the authenticated
        // account's security generation by design.
        //
        // These narrowly identified actions are coordinated exclusively
        // and retain the existing live account validation and optimistic
        // account concurrency protection.
        //
        // All other Staff and Manager operations retain commit-time
        // authorization protection.
        var protectOperationalCommit =
            !isSelfSessionRevocation
            && role is (
                UserRole.FarmStaff
                or UserRole.FarmManager);

        if (protectOperationalCommit)
        {
            db.BeginStaffCommitAuthorization(
                userId,
                role,
                tokenVersion);
        }


        try
        {
            // Preserve existing business transaction ownership.
            await _next(context);
        }
        finally
        {
            if (protectOperationalCommit)
            {
                db.EndStaffCommitAuthorization();
            }
        }

        // The coordination transaction owns no business writes.
        // Disposing it releases the transaction-level lock.

    }


private static bool IsSelfSessionRevocation(
    HttpContext context)
{
    if (!HttpMethods.IsPost(context.Request.Method))
    {
        return false;
    }

    var action = context.GetEndpoint()?
        .Metadata
        .GetMetadata<ControllerActionDescriptor>();

    if (action is null
        || action.ControllerTypeInfo.AsType()
            != typeof(AuthController))
    {
        return false;
    }

    return action.MethodInfo.Name is
        nameof(AuthController.Logout)
        or nameof(AuthController.ChangePassword);
}


    private static bool IsMutation(string method)
    {
        return !HttpMethods.IsGet(method)
            && !HttpMethods.IsHead(method)
            && !HttpMethods.IsOptions(method);
    }

    private static async Task AcquireLockAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        bool exclusive,
        CancellationToken ct)
    {
        // Execute in order on the same transaction, with one network round trip.
        await using var batch = new NpgsqlBatch(connection, transaction);
        batch.BatchCommands.Add(new NpgsqlBatchCommand("SET LOCAL lock_timeout = '5s'"));
        var acquire = new NpgsqlBatchCommand(exclusive
            ? "SELECT pg_advisory_xact_lock(@ns, @key)"
            : "SELECT pg_advisory_xact_lock_shared(@ns, @key)");
        acquire.Parameters.AddWithValue("ns", LockNamespace);
        acquire.Parameters.AddWithValue("key", AuthorizationLockKey);
        batch.BatchCommands.Add(acquire);
        await batch.ExecuteNonQueryAsync(ct);
    }
}
