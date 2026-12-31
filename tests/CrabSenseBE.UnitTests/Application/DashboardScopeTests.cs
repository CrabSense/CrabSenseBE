using CrabSenseBE.Api.Controllers;
using CrabSenseBE.Api.Middleware;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace CrabSenseBE.UnitTests.Application;

public sealed class DashboardScopeTests
{
    [Theory]
    [InlineData("/api/dashboard/area-scope", true, 499)]
    [InlineData("/api/dashboard/area-scope", false, 500)]
    [InlineData("/api/notifications/unread/count", true, 499)]
    [InlineData("/api/notifications/unread/count", false, 500)]
    public async Task Only_client_aborts_are_treated_as_cancelled_before_the_controller(string path, bool aborted, int status)
    {
        var context = new DefaultHttpContext { RequestAborted = new CancellationToken(aborted) };
        context.Request.Method = HttpMethods.Get;
        context.Request.Path = path;
        var middleware = new ExceptionMiddleware(_ => throw new OperationCanceledException(),
            NullLogger<ExceptionMiddleware>.Instance);
        await middleware.InvokeAsync(context);
        Assert.Equal(status, context.Response.StatusCode);
    }

    private static AppDbContext Database() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static DashboardService Dashboard(AppDbContext db, AppUser actor) =>
        new(new UnitOfWork(db), Mock.Of<ICurrentUserService>(x => x.IsAuthenticated && x.UserId == actor.Id));

    private static FarmingArea Assign(AppUser actor, string code, FarmStatus status = FarmStatus.Active)
    {
        var area = new FarmingArea { Code = code, Name = code, Status = status, IsActive = status == FarmStatus.Active };
        area.Administrators.Add(actor);
        return area;
    }

    [Fact]
    public async Task Assigned_areas_match_cards_and_change_version_on_reassignment_even_in_all_mode()
    {
        await using var db = Database();
        var admin = new AppUser { Role = UserRole.FarmAdministrator, IsActive = true };
        var other = new AppUser { Role = UserRole.FarmAdministrator, IsActive = true };
        var first = Assign(admin, "A");
        var paused = Assign(admin, "B", FarmStatus.Suspended);
        var closed = Assign(admin, "C", FarmStatus.Closed);
        var hidden = Assign(other, "D");
        db.AddRange(first, paused, closed, hidden);
        foreach (var area in new[] { first, paused, hidden })
        {
            var row = new FarmingRow { FarmingAreaId = area.Id, Code = area.Code, Name = area.Code };
            db.AddRange(row, new Box { FarmingRowId = row.Id, Code = area.Code, Status = "maintenance" });
        }
        await db.SaveChangesAsync();
        var service = Dashboard(db, admin);
        var scope = (await service.GetAreaScopeAsync()).Data!;
        Assert.Equal(new[] { "A", "B", "C" }, scope.Areas.Select(a => a.Code));
        Assert.Equal((3, 1, 1, 1, 2), (scope.TotalAreas, scope.ActiveAreas, scope.SuspendedAreas,
            scope.ClosedAreas, scope.TotalBoxes));
        var overview = (await service.GetOverviewAsync(includeKpi: false)).Data!;
        Assert.Equal(scope.TotalBoxes, overview.TotalBoxes);
        Assert.Equal(scope.ScopeVersion, overview.ScopeVersion);
        var boxes = (await service.GetCardAsync("boxes", null, 1)).Data!;
        Assert.Equal(scope.ScopeVersion, boxes.ScopeVersion);
        Assert.Equal(scope.TotalBoxes, boxes.TotalCount);
        Assert.DoesNotContain(boxes.RowOptions!, r => r.AreaId == hidden.Id);
        var selected = boxes.Items.First();
        var detail = (await service.GetInventoryDetailAsync("boxes", selected.Id, null)).Data!;
        Assert.Equal(scope.ScopeVersion, detail.ScopeVersion);
        Assert.Equal(selected.Id, detail.Item.Id);
        await Assert.ThrowsAsync<AppException>(() => service.GetInventoryDetailAsync("boxes", selected.Id, hidden.Id));
        await Assert.ThrowsAsync<AppException>(() => service.GetInventoryDetailAsync("other", selected.Id, null));
        await Assert.ThrowsAsync<AppException>(() => service.GetCardAsync("boxes", hidden.Id, 1));
        var staff = new AppUser { Role = UserRole.FarmStaff, IsActive = true };
        db.Add(staff);
        await db.SaveChangesAsync();
        var detailDenied = await Assert.ThrowsAsync<AppException>(() =>
            Dashboard(db, staff).GetInventoryDetailAsync("boxes", selected.Id, null));
        Assert.Equal(403, detailDenied.StatusCode);
        var denied = await Assert.ThrowsAsync<AppException>(() => Dashboard(db, staff).GetCardAsync("boxes", null, 1));
        Assert.Equal(403, denied.StatusCode);
        Assert.Equal(scope.ScopeVersion, (await service.GetAreaStatusAsync(null, 1, 6)).Data!.ScopeVersion);
        Assert.Equal(1, (await service.GetOverviewAsync(paused.Id, includeKpi: false)).Data!.TotalBoxes);
        first.Administrators.Clear();
        hidden.Administrators.Clear();
        hidden.Administrators.Add(admin);
        await db.SaveChangesAsync();
        var changed = (await service.GetAreaScopeAsync()).Data!;
        Assert.Equal(scope.TotalAreas, changed.TotalAreas);
        Assert.NotEqual(scope.ScopeVersion, changed.ScopeVersion);
        Assert.Equal(changed.ScopeVersion, (await service.GetOverviewAsync(includeKpi: false)).Data!.ScopeVersion);
        Assert.Equal(403, (await Assert.ThrowsAsync<AppException>(() => service.GetLotOptionsAsync(first.Id))).StatusCode);
        Assert.Equal(400, (await Assert.ThrowsAsync<AppException>(() => service.GetLotOptionsAsync(Guid.Empty))).StatusCode);
    }

    [Fact]
    public async Task Multi_area_lot_appears_once_and_never_exposes_links_outside_selection()
    {
        await using var db = Database();
        var admin = new AppUser { Role = UserRole.FarmAdministrator, IsActive = true };
        var a = Assign(admin, "A");
        var b = Assign(admin, "B");
        var c = Assign(new AppUser { Role = UserRole.FarmAdministrator, IsActive = true }, "C");
        var lot = new CrabLot { LotCode = "shared" };
        var outside = new CrabLot { LotCode = "other" };
        db.AddRange(a, b, c, lot, outside);
        foreach (var area in new[] { a, b, c })
            db.Add(new CrabLotArea { CrabLotId = lot.Id, FarmingAreaId = area.Id });
        db.Add(new CrabLotArea { CrabLotId = outside.Id, FarmingAreaId = c.Id });
        await db.SaveChangesAsync();
        var service = Dashboard(db, admin);
        var all = (await service.GetLotOptionsAsync(null)).Data!;
        Assert.Equal(new[] { a.Id, b.Id }.Order(), Assert.Single(all.Items).FarmingAreaIds);
        var one = (await service.GetLotOptionsAsync(a.Id)).Data!;
        Assert.Equal(a.Id, Assert.Single(Assert.Single(one.Items).FarmingAreaIds));
        Assert.Equal(a.Id, one.FarmingAreaId);
        Assert.NotEqual(all.ScopeVersion, one.ScopeVersion);
    }

    [Fact]
    public async Task Empty_scope_is_explicit_and_other_roles_are_denied()
    {
        await using var db = Database();
        var actor = new AppUser { Role = UserRole.FarmAdministrator, IsActive = true };
        db.Add(actor);
        await db.SaveChangesAsync();
        var service = Dashboard(db, actor);
        Assert.Empty((await service.GetAreaScopeAsync()).Data!.Areas);
        Assert.Empty((await service.GetLotOptionsAsync(null)).Data!.Items);
        foreach (var role in new[] { UserRole.FarmManager, UserRole.FarmStaff, UserRole.SystemAdministrator })
        {
            actor.Role = role;
            await db.SaveChangesAsync();
            Assert.Equal(403, (await Assert.ThrowsAsync<AppException>(() => service.GetAreaScopeAsync())).StatusCode);
            Assert.Equal(403, (await Assert.ThrowsAsync<AppException>(() => service.GetLotOptionsAsync(null))).StatusCode);
        }
        var controller = new DashboardController(Mock.Of<IDashboardService>());
        var cancelled = new CancellationToken(true);
        Assert.Equal(499, Assert.IsType<StatusCodeResult>(await controller.AreaScope(cancelled)).StatusCode);
        Assert.Equal(499, Assert.IsType<StatusCodeResult>(await controller.CrabLots(ct: cancelled)).StatusCode);
    }
}
