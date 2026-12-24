using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CrabSenseBE.Infrastructure.Services;

public sealed class FrozenLotExpiryWorker(
    IServiceScopeFactory scopes,
    ILogger<FrozenLotExpiryWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        // Nhường luồng khởi động API trước khi truy cập kho.
        await Task.Yield();
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        try
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                    var count = await ExpireAsync(db, DateTimeOffset.UtcNow, ct);
                    if (count > 0)
                        logger.LogInformation("Đã chuyển {Count} lô cấp đông sang quá hạn.", count);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    logger.LogWarning(ex, "Không thể cập nhật các lô cấp đông quá hạn.");
                }

                if (!await timer.WaitForNextTickAsync(ct))
                    break;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Dừng theo vòng đời của máy chủ.
        }
    }

    public static Task<int> ExpireAsync(
        AppDbContext db, DateTimeOffset now, CancellationToken ct = default)
    {
        var businessDate = FrozenLotExpiry.BusinessDate(now);
        var updatedAt = now.UtcDateTime;

        // Cập nhật nguyên tử và tăng phiên bản để phiếu kho đang xử lý phát hiện xung đột.
        return db.FrozenLots
            .Where(lot => (lot.ExpiryDate < businessDate ||
                    (lot.LotCode.StartsWith(FrozenMonthPolicy.CodePrefix) && lot.ExpiryDate == businessDate))
                && (lot.Status == FrozenLotStatus.Available
                    || lot.Status == FrozenLotStatus.Reserved))
            .ExecuteUpdateAsync(update => update
                .SetProperty(lot => lot.Status, FrozenLotStatus.Expired)
                .SetProperty(lot => lot.IsOpenForInbound,
                    lot => lot.LotCode.StartsWith(FrozenMonthPolicy.CodePrefix) && lot.IsOpenForInbound)
                .SetProperty(lot => lot.UpdatedAt, updatedAt)
                .SetProperty(lot => lot.ConcurrencyVersion, lot => lot.ConcurrencyVersion + 1u), ct);
    }
}
