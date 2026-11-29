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
                // 2026-11-29 20:15 (+07): quét 5 giây một lần để chụp ngay và hộp kế tiếp không phải chờ lâu.
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
                // ponytail: tắt máy hoặc bảo trì suốt cửa sổ thì không ghi bù. Bù đòi một lần quét lúc mở máy.
                List<Guid> ids;
                using (var scope = scopes.CreateScope())
                {
                    if (scope.ServiceProvider.GetRequiredService<IDatabaseBackupService>().IsMaintenanceMode)
                        continue;
                    ids = (await scope.ServiceProvider.GetRequiredService<RailDesk>().DueRailIdsAsync(ct)).ToList();
                }
                foreach (var id in ids)
                {
                    try
                    {
                        using var scope = scopes.CreateScope();
                        await scope.ServiceProvider.GetRequiredService<RailDesk>().RunRailAsync(id, ct);
                    }
                    catch (Exception ex)
                    {
                        logger.LogWarning(ex, "Rail {RailId} schedule failed", id);
                    }
                }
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
