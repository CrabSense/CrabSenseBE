using System.Data.Common;
using System.Diagnostics;
using System.Threading.RateLimiting;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CrabSenseBE.Api.Middleware;

// Limit reads before authentication opens either pool. The lock and business
// transactions keep separate lifetimes and the same permission checks.
public sealed class DashboardReadMiddleware : IDisposable
{
    private readonly RequestDelegate _next;
    private readonly ConcurrencyLimiter _limiter;

    public DashboardReadMiddleware(RequestDelegate next, IConfiguration configuration)
    {
        _next = next;
        _limiter = new ConcurrencyLimiter(new ConcurrencyLimiterOptions
        {
            PermitLimit = Math.Clamp(configuration.GetValue("Dashboard:ConcurrentReads", 4), 1, 32),
            QueueLimit = 24,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst
        });
    }

    internal static bool Matches(HttpRequest request) => HttpMethods.IsGet(request.Method) &&
        (request.Path.StartsWithSegments("/api/dashboard") ||
         request.Path.Equals("/api/notifications/unread/count"));

    public async Task InvokeAsync(HttpContext context)
    {
        if (!Matches(context.Request))
        {
            await _next(context);
            return;
        }

        var started = Stopwatch.GetTimestamp();
        using var lease = await _limiter.AcquireAsync(1, context.RequestAborted);
        if (!lease.IsAcquired)
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            context.Response.Headers.RetryAfter = "1";
            return;
        }

        context.RequestAborted.ThrowIfCancellationRequested();
        var queued = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        var timing = new DashboardTiming();
        context.Features.Set(timing);
        context.Response.OnStarting(() =>
        {
            if (context.User.Identity?.IsAuthenticated == true)
                context.Response.Headers.Append("Server-Timing", FormattableString.Invariant(
                    $"queue;dur={queued:F1}, authPool;dur={timing.OpenMs:F1}, sql;dur={timing.ReadMs:F1};desc=\"{timing.Reads} reads\""));
            return Task.CompletedTask;
        });
        await _next(context);
    }

    public void Dispose() => _limiter.Dispose();
}

internal sealed class DashboardTiming
{
    public double OpenMs { get; set; }
    public double ReadMs { get; set; }
    public int Reads { get; set; }
}

// No query text, parameters or account data are collected.
internal sealed class DashboardReadInterceptor(IHttpContextAccessor accessor) : DbCommandInterceptor
{
    public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command,
        CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
    {
        if (accessor.HttpContext?.Features.Get<DashboardTiming>() is { } timing)
        {
            timing.Reads++;
            timing.ReadMs += eventData.Duration.TotalMilliseconds;
        }
        return ValueTask.FromResult(result);
    }
}
