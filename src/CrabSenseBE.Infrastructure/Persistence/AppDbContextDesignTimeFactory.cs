
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace CrabSenseBE.Infrastructure.Persistence;

/// <summary>
/// Creates the application database context for EF Core
/// design-time operations without starting the API host.
///
/// The default connection targets a local-only placeholder
/// database and must not be used for shared database deployment.
/// </summary>
public sealed class AppDbContextDesignTimeFactory
    : IDesignTimeDbContextFactory<AppDbContext>
{
    private const string DesignTimeConnectionString =
        "Host=127.0.0.1;" +
        "Port=1;" +
        "Database=crabsense_design_time;" +
        "Username=crabsense_design_time;" +
        "Password=design_time_only;" +
        "SSL Mode=Disable;" +
        "Timeout=3;" +
        "Pooling=false;";

    public AppDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder =
            new DbContextOptionsBuilder<AppDbContext>();

        optionsBuilder.UseNpgsql(
            DesignTimeConnectionString,
            npgsql =>
            {
                npgsql.MigrationsAssembly(
                    typeof(AppDbContext).Assembly.FullName);

                npgsql.MigrationsHistoryTable(
                    "__EFMigrationsHistory",
                    "be");

                npgsql.CommandTimeout(120);
            });

        return new AppDbContext(
            optionsBuilder.Options);
    }
}
