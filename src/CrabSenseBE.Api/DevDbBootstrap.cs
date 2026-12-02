using System.ComponentModel.DataAnnotations;
using System.Data;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;


/// <summary>
/// Provides explicitly enabled development-only
/// bootstrap operations.
///
/// Database migrations and legacy data reconciliation
/// must be performed separately through reviewed
/// maintenance procedures.
/// </summary>
public static class DevDbBootstrap
{
    public static async Task InitializeAsync(
        WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        if (!app.Environment.IsDevelopment())
        {
            throw new InvalidOperationException(
                "Database bootstrap is restricted "
                + "to the Development environment.");
        }

        if (!app.Configuration.GetValue(
                "Database:Bootstrap:Enabled",
                false))
        {
            return;
        }

        using var scope = app.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<AppDbContext>();

        var logger = scope.ServiceProvider
            .GetRequiredService<ILoggerFactory>()
            .CreateLogger("DevDbBootstrap");

        var ct = app.Lifetime.ApplicationStopping;

        if (!db.Database.IsNpgsql())
        {
            throw new InvalidOperationException(
                "Development database bootstrap "
                + "requires PostgreSQL.");
        }

        if (app.Configuration.GetValue(
                "Auth:SeedDemoUsers:Enabled",
                false))
        {
            throw new InvalidOperationException(
                "Automatic demo account seeding "
                + "is no longer supported. "
                + "Create employees through the "
                + "authorized ownership workflow.");
        }

        await EnsureSchemaReadyAsync(db, ct);

        if (!app.Configuration.GetValue(
                "Database:Bootstrap:SeedInitialSystemAdministrator",
                false))
        {
            logger.LogInformation(
                "Database bootstrap verification completed. "
                + "No account mutations were requested.");

            return;
        }

        await EnsureInitialSystemAdministratorAsync(
            app.Configuration,
            db,
            logger,
            ct);
    }


    /// <summary>
    /// Verifies migration history without applying
    /// migrations or repairing database schema.
    /// </summary>
    private static async Task EnsureSchemaReadyAsync(
        AppDbContext db,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (!await db.Database.CanConnectAsync(ct))
        {
            throw new InvalidOperationException(
                "The configured database is unavailable.");
        }

        var knownMigrations = db.Database
            .GetMigrations()
            .ToHashSet(StringComparer.Ordinal);

        var appliedMigrations =
            (await db.Database
                .GetAppliedMigrationsAsync(ct))
            .ToHashSet(StringComparer.Ordinal);

        var unknownMigrations = appliedMigrations
            .Except(
                knownMigrations,
                StringComparer.Ordinal)
            .ToArray();

        if (unknownMigrations.Length > 0)
        {
            throw new InvalidOperationException(
                "The database contains migration history "
                + "entries that are not present in the "
                + "current application. "
                + "Manual migration reconciliation "
                + "is required.");
        }

        var pendingMigrations = knownMigrations
            .Except(
                appliedMigrations,
                StringComparer.Ordinal)
            .ToArray();

        if (pendingMigrations.Length > 0)
        {
            throw new InvalidOperationException(
                "The database has pending EF Core "
                + "migrations. Apply reviewed migrations "
                + "explicitly before enabling bootstrap.");
        }

        if (db.Database.HasPendingModelChanges())
        {
            throw new InvalidOperationException(
                "The current EF Core model differs "
                + "from the migration model snapshot. "
                + "Create and review the required "
                + "migration before enabling bootstrap.");
        }
    }


    /// <summary>
    /// Creates the initial System Administrator only
    /// when the account store is empty.
    ///
    /// Existing accounts are never promoted, demoted,
    /// activated, adopted or overwritten by bootstrap.
    /// </summary>
    private static async Task
        EnsureInitialSystemAdministratorAsync(
            IConfiguration configuration,
            AppDbContext db,
            ILogger logger,
            CancellationToken ct)
    {
        var username =
            configuration["Auth:SeedAdmin:Username"]
                ?.Trim();

        var email =
            configuration["Auth:SeedAdmin:Email"]
                ?.Trim()
                .ToLowerInvariant();

        var password =
            configuration["Auth:SeedAdmin:Password"];

        if (string.IsNullOrWhiteSpace(username)
            || string.IsNullOrWhiteSpace(email)
            || string.IsNullOrWhiteSpace(password))
        {
            throw new InvalidOperationException(
                "Initial administrator credentials "
                + "must be explicitly configured.");
        }

        if (!new EmailAddressAttribute()
                .IsValid(email))
        {
            throw new InvalidOperationException(
                "The configured administrator "
                + "email address is invalid.");
        }

        if (password.Length < 8)
        {
            throw new InvalidOperationException(
                "The administrator password must "
                + "contain at least eight characters.");
        }

        await using var transaction =
            await db.Database.BeginTransactionAsync(
                IsolationLevel.Serializable,
                ct);

        // This bootstrap operation does not pass through
        // authenticated HTTP middleware. Acquire the
        // authorization lock within the same transaction.
        await db.Database.ExecuteSqlRawAsync(
            "SET LOCAL lock_timeout = '5s'",
            ct);

        await db.Database.ExecuteSqlRawAsync(
            "SELECT pg_advisory_xact_lock(437190, 4)",
            ct);

        var hasExistingAccounts =
            await db.AppUsers
                .AsNoTracking()
                .AnyAsync(ct);

        if (hasExistingAccounts)
        {
            logger.LogInformation(
                "Initial administrator seeding skipped "
                + "because existing accounts were found. "
                + "No account changes were made.");

            await transaction.RollbackAsync(
                CancellationToken.None);

            return;
        }

        var administrator = new AppUser
        {
            Username = username,
            Email = email,
            FullName = "System Administrator",
            PasswordHash =
                BCrypt.Net.BCrypt.HashPassword(password),
            Role = UserRole.SystemAdministrator,
            IsActive = true
        };

        db.AppUsers.Add(administrator);

        await db.SaveChangesAsync(ct);

        ct.ThrowIfCancellationRequested();

        await transaction.CommitAsync(ct);

        logger.LogInformation(
            "Initial System Administrator account "
            + "created successfully.");
    }
}
