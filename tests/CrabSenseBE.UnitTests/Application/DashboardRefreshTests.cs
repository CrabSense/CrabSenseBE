using CrabSenseBE.Api.Controllers;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace CrabSenseBE.UnitTests.Application;

public sealed class DashboardRefreshTests
{
    [Fact]
    public async Task Overview_and_pages_echo_authorized_scope_without_implying_new_observations()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var admin = new AppUser { Role = UserRole.FarmAdministrator, IsActive = true };
        var area = new FarmingArea { Code = "A", Name = "A" };
        area.Administrators.Add(admin);
        db.Add(area);
        await db.SaveChangesAsync();
        var user = Mock.Of<ICurrentUserService>(u => u.IsAuthenticated && u.UserId == admin.Id);
        var service = new DashboardService(new UnitOfWork(db), user);
        var before = DateTime.UtcNow;
        var first = (await service.GetOverviewAsync(area.Id, includeKpi: false)).Data!;
        Assert.Equal(area.Id, first.FarmingAreaId);
        Assert.Equal(first.LastUpdated, first.AsOfUtc);
        Assert.Equal(area.Id, first.MoltingReview!.FarmingAreaId);
        Assert.Equal(first.AsOfUtc, first.MoltingReview.AsOfUtc);
        Assert.Null(first.KpiSummary);
        var page = (await service.GetRecentActivitiesAsync(area.Id, "all", 5, null)).Data!;
        Assert.InRange(page.AsOfUtc, before, DateTime.UtcNow);
        Assert.Equal(area.Id, page.FarmingAreaId);
        Assert.Empty(page.Items);
        Assert.Null((await service.GetOverviewAsync(null, includeKpi: false)).Data!.FarmingAreaId);
        area.Administrators.Clear();
        await db.SaveChangesAsync();
        var denied = await Assert.ThrowsAsync<AppException>(() => service.GetOverviewAsync(area.Id, includeKpi: false));
        Assert.Equal(403, denied.StatusCode);
    }

    [Fact]
    public async Task Canceled_reads_stop_before_querying_and_responses_are_not_cached()
    {
        var service = new Mock<IDashboardService>(MockBehavior.Strict);
        var controller = new DashboardController(service.Object);
        var canceled = new CancellationToken(true);
        var actions = new[] { controller.Overview(ct: canceled), controller.Card("devices", ct: canceled),
            controller.AreaStatus(ct: canceled), controller.MoltingReviews(ct: canceled) };
        foreach (var action in actions) Assert.Equal(499, Assert.IsType<StatusCodeResult>(await action).StatusCode);
        service.VerifyNoOtherCalls();
        Assert.True(Assert.Single(typeof(DashboardController)
            .GetCustomAttributes(typeof(ResponseCacheAttribute), true).Cast<ResponseCacheAttribute>()).NoStore);
    }

    [Fact]
    public void Fresh_api_timestamp_does_not_make_stale_water_live()
    {
        var now = DateTime.UtcNow;
        var last = now.AddDays(-3);
        var water = new DashboardWaterDto(Guid.NewGuid(), "24h", now.AddDays(-1), now,
            "stale", last, null, [], []);
        Assert.Equal(now, water.AsOfUtc);
        Assert.Equal(last, water.LastContactUtc);
        Assert.Null(water.FreshUntilUtc);
    }
}
