using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Kiosk;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.UnitTests.Application;

// 2026-12-01 14:16 (+07): Kiosk của trại do quản trị viên trại đăng ký; quản trị hệ thống chỉ xem, thu hồi, từ chối.
public class FarmOwnerKioskRightsTests
{
    [Fact]
    public async Task Only_the_farm_administrator_of_the_area_registers_and_manages_its_kiosk()
    {
        var site = await Site.CreateAsync();

        foreach (var outsider in new[] { site.Platform, site.OtherOwner, site.Manager })
        {
            await Forbidden(() => site.Desk(outsider).CreateAsync(new CreateKioskRequest(site.AreaId, "K")));
        }
        var created = await site.Desk(site.Owner).CreateAsync(new CreateKioskRequest(site.AreaId, "Kiosk nhà 1"));
        var kioskId = (await site.Db.FarmKiosks.SingleAsync()).Id;
        created.Success.Should().BeTrue();

        foreach (var outsider in new[] { site.Platform, site.OtherOwner, site.Manager })
        {
            await Forbidden(() => site.Desk(outsider).IssueCodeAsync(kioskId));
            await Forbidden(() => site.Desk(outsider).DeleteAsync(kioskId));
            await Forbidden(() => site.Desk(outsider).ResetAreaAsync(site.AreaId));
        }
        (await site.Desk(site.Owner).IssueCodeAsync(kioskId)).Success.Should().BeTrue();
        (await site.Db.FarmKiosks.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task The_provisioning_code_is_shown_only_to_the_farm_administrator()
    {
        var site = await Site.CreateAsync();
        await site.Desk(site.Owner).CreateAsync(new CreateKioskRequest(site.AreaId, null));

        (await site.Desk(site.Owner).ListAsync(site.AreaId)).Data!.Single().ProvisioningCode.Should().NotBeNullOrEmpty();
        (await site.Desk(site.Platform).ListAsync(site.AreaId)).Data!.Single().ProvisioningCode.Should().BeNull();
        (await site.Desk(site.Manager).ListAsync(site.AreaId)).Data!.Single().ProvisioningCode.Should().BeNull();
    }

    [Fact]
    public async Task The_platform_may_block_a_kiosk_or_controller_but_not_approve_one()
    {
        var site = await Site.CreateAsync();
        await site.Desk(site.Owner).CreateAsync(new CreateKioskRequest(site.AreaId, null));
        var kiosk = await site.Db.FarmKiosks.SingleAsync();
        var device = new Device { DeviceCode = "ESP-1", KioskId = kiosk.Id, FarmingAreaId = site.AreaId, EdgeState = "Pending" };
        site.Db.Add(device);
        await site.Db.SaveChangesAsync();

        await Forbidden(() => site.Desk(site.Platform).ApproveControllerAsync(device.Id));
        await Forbidden(() => site.Desk(site.OtherOwner).ApproveControllerAsync(device.Id));
        await Forbidden(() => site.Desk(site.OtherOwner).RejectControllerAsync(device.Id));
        (await site.Desk(site.Owner).ApproveControllerAsync(device.Id)).Data!.EdgeState.Should().Be("Approved");
        (await site.Desk(site.Platform).RejectControllerAsync(device.Id)).Data!.EdgeState.Should().Be("Rejected");
        await Forbidden(() => site.Desk(site.OtherOwner).RevokeAsync(kiosk.Id));
        (await site.Desk(site.Platform).RevokeAsync(kiosk.Id)).Success.Should().BeTrue();
    }

    private static async Task Forbidden(Func<Task> act)
        => (await act.Should().ThrowAsync<AppException>()).Which.StatusCode.Should().Be(403);

    private sealed class Site
    {
        public required AppDbContext Db { get; init; }
        public Guid AreaId { get; init; }
        public Guid Platform { get; init; }
        public Guid Owner { get; init; }
        public Guid OtherOwner { get; init; }
        public Guid Manager { get; init; }

        public KioskProvisioningService Desk(Guid userId) => new(new UnitOfWork(Db), new FixedUser(userId));

        public static async Task<Site> CreateAsync()
        {
            var db = new AppDbContext(
                new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            var area = new FarmingArea { Code = "AREA-1", Name = "Nha 1" };
            var foreign = new FarmingArea { Code = "AREA-2", Name = "Nha 2" };
            var platform = Person(UserRole.SystemAdministrator, "qtht");
            var owner = Person(UserRole.FarmAdministrator, "qtvt");
            var other = Person(UserRole.FarmAdministrator, "qtvt2");
            var manager = Person(UserRole.FarmManager, "qlt");
            manager.OwningFarmAdministratorId = owner.Id;
            area.Administrators.Add(owner);
            foreign.Administrators.Add(other);
            db.AddRange(area, foreign, platform, owner, other, manager);
            db.FarmManagerAssignments.Add(new FarmManagerAssignment
            {
                ManagerUserId = manager.Id, FarmingAreaId = area.Id, AssignedByUserId = owner.Id
            });
            await db.SaveChangesAsync();
            return new Site
            {
                Db = db, AreaId = area.Id, Platform = platform.Id, Owner = owner.Id,
                OtherOwner = other.Id, Manager = manager.Id
            };
        }

        private static AppUser Person(UserRole role, string name) => new()
        {
            Username = name, Email = name + "@trang.local", PasswordHash = "x",
            FullName = name, Role = role, IsActive = true
        };
    }

    private sealed class FixedUser(Guid userId) : ICurrentUserService
    {
        public Guid UserId => userId;
        public bool IsAuthenticated => true;
    }
}
