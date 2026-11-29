using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Api.Services;

/// <summary>Gọi vòng lịch khi tới cửa sổ. Không gửi lệnh xuống mạch.</summary>
public sealed class RailScheduleWorker(IServiceScopeFactory scopes, ILogger<RailScheduleWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct);
                using var scope = scopes.CreateScope();
                if (scope.ServiceProvider.GetRequiredService<IDatabaseBackupService>().IsMaintenanceMode)
                    continue;
                await scope.ServiceProvider.GetRequiredService<RailDesk>().RunDueAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Rail schedule scan failed");
            }
        }
    }
}
