using CrabSenseBE.Api.Authentication;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Api.Controllers;

/// <summary>
/// Serializes reservation-changing harvest HTTP actions
/// across API instances.
///
/// The existing PostgreSQL transaction-level lock
/// protects reservation changes and voucher generation.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class HarvestMutationAttribute
    : Attribute, IAsyncActionFilter
{
    public bool Serializable { get; set; }

    public async Task OnActionExecutionAsync(
        ActionExecutingContext context,
        ActionExecutionDelegate next)
    {
        var db = context.HttpContext.RequestServices
            .GetRequiredService<AppDbContext>();

        if (!db.Database.IsNpgsql())
        {
            // Preserve existing non-PostgreSQL test behavior.
            await next();
            return;
        }

        var ct = context.HttpContext.RequestAborted;

        ct.ThrowIfCancellationRequested();

        await using var tx =
            Serializable
                ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct)
                : await db.Database.BeginTransactionAsync(ct);

        // Preserve the existing Harvest lock.
        await db.Database.ExecuteSqlRawAsync(
            "SELECT pg_advisory_xact_lock(437190, 3)",
            ct);

        // Do not allow stale tracked authorization state
        // to survive into the business operation.
        if (db.ChangeTracker.HasChanges())
        {
            throw new InvalidOperationException(
                "Harvest authorization cannot discard "
                + "pending tracked changes.");
        }

        db.ChangeTracker.Clear();

        // Revalidate the account after entering the
        // existing business transaction.
        await LiveAccountGuard.RequireAsync(
            context.HttpContext.User,
            db,
            ct);

        var result = await next();

        if (result.Exception is null
            && !result.Canceled
            && (result.Result as
                Microsoft.AspNetCore.Mvc.Infrastructure
                    .IStatusCodeActionResult)
                ?.StatusCode is not >= 400)
        {
            ct.ThrowIfCancellationRequested();

            // Defense in depth. This is not a substitute
            // for transaction-bound authorization locking.
            await LiveAccountGuard.RequireAsync(
                context.HttpContext.User,
                db,
                ct);

            await tx.CommitAsync(ct);
        }

        // Disposal rolls back an uncommitted transaction.
    }
}
