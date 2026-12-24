using System.Data.Common;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CrabSenseBE.UnitTests.Infrastructure;

public sealed class FrozenLotExpiryWorkerTests
{
    private static readonly DateTimeOffset MidnightInVietnam =
        new(2026, 12, 14, 17, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(FrozenLotStatus.Available)]
    [InlineData(FrozenLotStatus.Reserved)]
    public void Stock_expires_at_midnight_in_Vietnam(FrozenLotStatus status)
    {
        var lot = new FrozenLot
        {
            Status = status,
            ExpiryDate = new DateTime(2026, 12, 14, 22, 0, 0, DateTimeKind.Utc)
        };

        var beforeMidnight = FrozenLotExpiry.BusinessDate(MidnightInVietnam.AddTicks(-1));
        var atMidnight = FrozenLotExpiry.BusinessDate(MidnightInVietnam);
        Assert.True(FrozenLotExpiry.CountsAsCurrentStock(lot, beforeMidnight));
        Assert.False(FrozenLotExpiry.CountsAsCurrentStock(lot, atMidnight));
        Assert.Equal(FrozenLotStatus.Expired, FrozenLotExpiry.EffectiveStatus(lot, atMidnight));

        lot.Status = FrozenLotStatus.Shipped;
        Assert.Equal(FrozenLotStatus.Shipped, FrozenLotExpiry.EffectiveStatus(lot, atMidnight));
    }

    [Fact]
    public async Task Worker_generates_one_conditional_PostgreSql_update()
    {
        var capture = new CaptureUpdate();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=unused;Username=unused")
            .AddInterceptors(new SuppressConnection(), capture)
            .Options;
        await using var db = new AppDbContext(options);

        // Dịch câu lệnh bằng provider PostgreSQL nhưng chặn kết nối và thực thi.
        Assert.Equal(1, await FrozenLotExpiryWorker.ExpireAsync(db, MidnightInVietnam));
        var sql = Assert.Single(capture.Commands);
        Assert.Contains("UPDATE be.\"FrozenLots\"", sql);
        Assert.Contains("\"Status\" = 'Expired'", sql);
        var inboundAssignment = Assert.Single(sql.Split('\n'),
            line => line.TrimStart().StartsWith("\"IsOpenForInbound\" ="));
        Assert.Contains("FZM-", inboundAssignment);
        Assert.Contains("AND f.\"IsOpenForInbound\"", inboundAssignment);
        Assert.Contains("\"ConcurrencyVersion\" + 1", sql);
        Assert.Contains("\"ExpiryDate\" <", sql);
        Assert.Contains("'Available'", sql);
        Assert.Contains("'Reserved'", sql);
        Assert.DoesNotContain("\"Quantity\"", sql);
        Assert.DoesNotContain("\"WeightKg\"", sql);
        Assert.Contains(new DateTime(2026, 12, 15, 0, 0, 0, DateTimeKind.Utc), capture.Parameters);
    }

    private sealed class SuppressConnection : DbConnectionInterceptor
    {
        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection, ConnectionEventData eventData,
            InterceptionResult result, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(InterceptionResult.Suppress());
    }

    private sealed class CaptureUpdate : DbCommandInterceptor
    {
        public List<string> Commands { get; } = [];
        public List<object?> Parameters { get; } = [];

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            Parameters.AddRange(command.Parameters.Cast<DbParameter>().Select(parameter => parameter.Value));
            return ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(1));
        }
    }
}
