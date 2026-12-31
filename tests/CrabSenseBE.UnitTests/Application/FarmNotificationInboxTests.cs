using System.Text.Json;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Alert;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Options;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace CrabSenseBE.UnitTests.Application;

public sealed class FarmNotificationInboxTests : IDisposable
{
    private sealed record Principal(Guid UserId) : ICurrentUserService
    {
        public bool IsAuthenticated => true;
    }

    private readonly AppDbContext db = new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly AppUser admin = new() { Role = UserRole.FarmAdministrator, IsActive = true };
    private readonly FarmingArea a = new() { Code = "A", Name = "A" };
    private readonly FarmingArea b = new() { Code = "B", Name = "B" };
    private readonly NotificationService service;

    public FarmNotificationInboxTests()
    {
        a.Administrators.Add(admin);
        b.Administrators.Add(admin);
        db.AddRange(a, b);
        service = new(new UnitOfWork(db), Mock.Of<IHttpClientFactory>(), NullLogger<NotificationService>.Instance,
            Microsoft.Extensions.Options.Options.Create(new FcmOptions()),
            Microsoft.Extensions.Options.Options.Create(new NotificationOptions()), new Principal(admin.Id));
    }

    public void Dispose() => db.Dispose();

    private Notification Add(Guid? areaId, Alert? alert = null)
    {
        var n = new Notification { UserId = admin.Id, AlertId = alert?.Id, TargetAreaId = areaId,
            Channel = "in_app", TypeCode = NotificationTypeCodes.DeviceDisconnect };
        db.Add(n);
        return n;
    }

    private async Task<int> Count(Guid? areaId = null) =>
        (await service.GetUnreadCountAsync(admin.Id, default, areaId)).Data!.UnreadCount;

    private async Task<NotificationPageResponse> Page(Guid? areaId, int page = 1, bool unread = false) =>
        Assert.IsType<NotificationPageResponse>(await service.GetPageAsync(admin.Id, unread, true, false,
            page, 1, false, default, areaId));

    [Fact]
    public async Task Legacy_alert_resolves_area_and_current_status_without_changing_read_state()
    {
        var alert = new Alert { FarmingAreaId = a.Id, Status = AlertStatus.Recovered, IncidentType = "device_disconnect" };
        db.Add(alert);
        var legacy = Add(null, alert);
        Add(b.Id);
        await db.SaveChangesAsync();
        var page = await Page(a.Id);
        var row = Assert.Single(page.Data!);
        Assert.Equal(a.Id, row.TargetAreaId);
        Assert.Equal("A", row.AreaCode);
        Assert.Equal("Recovered", row.AlertStatus);
        Assert.True(row.CanNavigate);
        Assert.False(legacy.IsRead);
        Assert.Null(legacy.TargetAreaId);
        Assert.Equal(1, page.UnreadCount);
        Assert.Equal(2, await Count());
        var json = JsonSerializer.SerializeToElement((object)page, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.False(json.GetProperty("hasMore").GetBoolean());
        Assert.Equal(1, json.GetProperty("unreadCount").GetInt32());
        Assert.Single(json.GetProperty("data").EnumerateArray());
    }

    [Fact]
    public async Task Scope_excludes_hidden_unauthorized_or_conflicting_rows_even_with_molting_opt_in()
    {
        var other = new Alert { FarmingAreaId = Guid.NewGuid() };
        var molting = new Alert { FarmingAreaId = a.Id, IncidentType = "crab_molting" };
        var conflict = new Alert { FarmingAreaId = b.Id };
        db.AddRange(other, molting, conflict);
        Add(a.Id, other);
        Add(null, other);
        Add(a.Id, molting);
        Add(a.Id, conflict);
        Add(a.Id).AlertId = Guid.NewGuid();
        Add(a.Id).TypeCode = NotificationTypeCodes.CrabMolting;
        Add(a.Id).IsDismissed = true;
        Add(a.Id).Channel = "delivery";
        Add(a.Id).Channel = "push";
        Add(a.Id).UserId = Guid.NewGuid();
        Add(null);
        var visible = Add(a.Id);
        await db.SaveChangesAsync();
        Assert.Equal(1, await Count());
        Assert.Equal(visible.Id, Assert.Single((await Page(a.Id)).Data!).Id);
        await service.MarkAllReadAsync(admin.Id, includeMolting: true);
        Assert.Equal(visible.Id, Assert.Single(await db.Set<Notification>().Where(n => n.IsRead).ToListAsync()).Id);
    }

    [Fact]
    public async Task Pagination_is_stable_and_unread_count_is_for_the_whole_scope()
    {
        var first = Add(a.Id);
        var second = Add(a.Id);
        second.CreatedAt = first.CreatedAt;
        Add(a.Id).IsRead = true;
        await db.SaveChangesAsync();
        var p1 = await Page(a.Id, 1, true);
        var p2 = await Page(a.Id, 2, true);
        Assert.Equal(2, p1.UnreadCount);
        Assert.Equal(2, p2.UnreadCount);
        Assert.True(p1.HasMore);
        Assert.False(p2.HasMore);
        Assert.NotEqual(Assert.Single(p1.Data!).Id, Assert.Single(p2.Data!).Id);
    }

    [Fact]
    public async Task Single_and_bulk_reads_preserve_incidents_other_users_areas_and_first_timestamp()
    {
        var alert = new Alert { FarmingAreaId = a.Id, Status = AlertStatus.Active };
        db.Add(alert);
        var own = Add(null, alert);
        var peer = Add(a.Id);
        peer.UserId = Guid.NewGuid();
        var second = Add(a.Id);
        var outside = Add(b.Id);
        await db.SaveChangesAsync();
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() =>
            service.MarkReadAsync(peer.Id, admin.Id, farmingAreaId: a.Id))).StatusCode);
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() =>
            service.MarkReadAsync(outside.Id, admin.Id, farmingAreaId: a.Id))).StatusCode);
        await service.MarkReadAsync(own.Id, admin.Id, farmingAreaId: a.Id);
        var stamp = own.ReadAt;
        Assert.NotNull(stamp);
        Assert.Equal(1, await Count(a.Id));
        await service.MarkReadAsync(own.Id, admin.Id, farmingAreaId: a.Id);
        await service.MarkAllReadAsync(admin.Id, farmingAreaId: a.Id);
        db.ChangeTracker.Clear();
        Assert.Equal(stamp, (await db.FindAsync<Notification>(own.Id))!.ReadAt);
        Assert.True((await db.FindAsync<Notification>(second.Id))!.IsRead);
        Assert.False((await db.FindAsync<Notification>(peer.Id))!.IsRead);
        Assert.False((await db.FindAsync<Notification>(outside.Id))!.IsRead);
        Assert.Equal(AlertStatus.Active, (await db.FindAsync<Alert>(alert.Id))!.Status);
        Assert.Equal(0, await Count(a.Id));
        Assert.Equal(1, await Count());
    }

    [Fact]
    public async Task Revoking_assignment_blocks_list_count_and_both_writes()
    {
        var own = Add(a.Id);
        await db.SaveChangesAsync();
        Assert.Equal(1, await Count(a.Id));
        a.Administrators.Clear();
        await db.SaveChangesAsync();
        Assert.Equal(0, await Count());
        Assert.Equal(403, (await Assert.ThrowsAsync<AppException>(() => Page(a.Id))).StatusCode);
        await Assert.ThrowsAsync<AppException>(() => Count(a.Id));
        await Assert.ThrowsAsync<AppException>(() => service.MarkReadAsync(own.Id, admin.Id, farmingAreaId: a.Id));
        await Assert.ThrowsAsync<AppException>(() => service.MarkAllReadAsync(admin.Id, farmingAreaId: a.Id));
        Assert.False(own.IsRead);
    }
}
