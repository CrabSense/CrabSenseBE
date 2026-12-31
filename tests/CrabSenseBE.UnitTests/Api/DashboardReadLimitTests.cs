using CrabSenseBE.Api.Middleware;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace CrabSenseBE.UnitTests.Api;

public class DashboardReadLimitTests
{
    private static DefaultHttpContext Read(string path, CancellationToken token = default)
    {
        var ctx = new DefaultHttpContext { RequestAborted = token };
        ctx.Request.Method = HttpMethods.Get;
        ctx.Request.Path = path;
        return ctx;
    }

    [Fact]
    public async Task Busy_dashboard_does_not_block_other_routes_or_run_cancelled_reads()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int started = 0;
        using var middleware = new DashboardReadMiddleware(ctx =>
        {
            if (ctx.Request.Path == "/health") return Task.CompletedTask;
            Interlocked.Increment(ref started);
            return gate.Task;
        }, new ConfigurationBuilder().Build());
        var active = Enumerable.Range(0, 4)
            .Select(_ => middleware.InvokeAsync(Read("/api/dashboard/overview"))).ToArray();
        using var cancel = new CancellationTokenSource();
        var stale = middleware.InvokeAsync(Read("/api/notifications/unread/count", cancel.Token));
        var fresh = middleware.InvokeAsync(Read("/api/dashboard/area-status"));
        // The unrelated handler is synchronous. Verify bypass without relying on
        // the speed of the thread pool when the whole test suite runs in parallel.
        var health = middleware.InvokeAsync(Read("/health"));
        Assert.True(health.IsCompletedSuccessfully);
        Assert.Equal(4, started);
        cancel.Cancel();
        gate.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stale);
        await Task.WhenAll(active.Append(fresh));
        Assert.Equal(5, started);
    }
}
