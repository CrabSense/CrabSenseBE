
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace CrabSenseBE.Infrastructure.Persistence;

/// <summary>
/// Creates the application database context for EF Core
/// design-time operations without starting the API host.
///
/// When ConnectionStrings__DefaultConnection is set it is used (migration
/// bundles, CI). Otherwise the default targets a local-only placeholder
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
        // 2026-12-02 12:40 (+07): ưu tiên chuỗi kết nối từ biến môi trường để
        // EF bundle và script migration trong CI/deploy nối đúng database;
        // chỉ dùng chuỗi giả khi chạy thiết kế (không có biến).
        var connectionString =
            Environment.GetEnvironmentVariable(
                "ConnectionStrings__DefaultConnection");

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            connectionString = DesignTimeConnectionString;
        }

        var optionsBuilder =
            new DbContextOptionsBuilder<AppDbContext>();

        optionsBuilder.UseNpgsql(
            connectionString,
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
