using System.Security.Cryptography;
using System.Text;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Kiosk;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using FluentAssertions;
using Moq;

namespace CrabSenseBE.UnitTests.Application;

public sealed class KioskProvisioningScopeTests
{
    [Fact]
    public async Task Prepared_device_binding_keeps_selected_profile_and_rejects_foreign_mac()
    {
        var (uow, current) = Fixture(Guid.NewGuid(), UserRole.SystemAdministrator, null);
        var kiosk = new FarmKiosk { Code = "KIOSK-011", FarmingAreaId = Guid.NewGuid() };
        var profile = new Device
        {
            DeviceCode = $"CTRL-{Guid.NewGuid():D}".ToUpperInvariant(), DeviceType = "esp32-ras",
            EdgeState = "Unprovisioned", KioskId = kiosk.Id, FarmingAreaId = kiosk.FarmingAreaId
        };
        var foreign = new Device { DeviceCode = "CrabSense-A518", MacAddress = "80:F1:B2:D6:85:46" };
        var inventory = new[] { profile, foreign };
        var kiosks = new Mock<IRepository<FarmKiosk>>();
        kiosks.Setup(repo => repo.GetByIdAsync(kiosk.Id, It.IsAny<CancellationToken>())).ReturnsAsync(kiosk);
        var devices = new Mock<IRepository<Device>>();
        devices.Setup(repo => repo.GetByIdAsync(profile.Id, It.IsAny<CancellationToken>())).ReturnsAsync(profile);
        devices.Setup(repo => repo.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Device, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<Device, bool>> filter, CancellationToken _) => inventory.Where(filter.Compile()).ToArray());
        uow.Setup(unit => unit.FarmKiosks).Returns(kiosks.Object);
        uow.Setup(unit => unit.Devices).Returns(devices.Object);
        uow.Setup(unit => unit.ExecuteSerializableAsync(It.IsAny<Func<CancellationToken, Task<ApiResponse<EdgeControllerDto>>>>(), It.IsAny<CancellationToken>()))
            .Returns((Func<CancellationToken, Task<ApiResponse<EdgeControllerDto>>> operation, CancellationToken token) => operation(token));
        var service = new KioskProvisioningService(uow.Object, current.Object);
        var scope = await service.GetDeviceBindingScopeAsync(profile.Id);
        await Assert.ThrowsAsync<AppException>(() => service.BindPreparedDeviceAsync(scope, foreign.MacAddress!));
        await Assert.ThrowsAsync<AppException>(() => service.BindPreparedDeviceAsync(scope with { KioskId = Guid.NewGuid() }, "82:F1:B2:D6:85:46"));

        var bound = await service.BindPreparedDeviceAsync(scope, "82:F1:B2:D6:85:46");
        Assert.Equal(profile.Id, bound.Data!.Id);
        Assert.Equal(scope.ProfileCode, bound.Data.DeviceCode);
        Assert.Equal("82:F1:B2:D6:85:46", bound.Data.Mac);
        Assert.Equal("Unprovisioned", profile.EdgeState);
    }

    [Theory]
    [InlineData("RailCam-A518", "esp32-rail", "CTRL", "esp32-ras", null)]
    [InlineData("CrabSense-A518", "esp32", "CTRL", "esp32-ras", null)]
    [InlineData("CTRL-303E2E3A-36F3-477A-BBF8-139677B2B8FE", "esp32-ras", "CrabSense-A518", "esp32", null)]
    [InlineData("CTRL-303E2E3A-36F3-477A-BBF8-139677B2B8FE", "esp32-ras", "CrabSense-SIM1", "esp32", "02:00:00:00:51:01")]
    public async Task Prepared_device_binding_transfers_existing_board_only_after_confirmation(string oldCode, string oldType, string targetCode, string targetType, string? targetMac)
    {
        var (uow, current) = Fixture(Guid.NewGuid(), UserRole.SystemAdministrator, null);
        var kiosk = new FarmKiosk { Code = "KIOSK-011", FarmingAreaId = Guid.NewGuid() };
        var profile = new Device
        {
            DeviceCode = targetCode == "CTRL" ? $"CTRL-{Guid.NewGuid():D}".ToUpperInvariant() : targetCode,
            DeviceType = targetType, MacAddress = targetMac,
            EdgeState = targetMac is null ? "Unprovisioned" : "Approved",
            CredentialHash = targetMac is null ? null : "target-key",
            KioskId = kiosk.Id, FarmingAreaId = kiosk.FarmingAreaId
        };
        var old = new Device
        {
            DeviceCode = oldCode, DeviceType = oldType, MacAddress = "68:FE:71:16:A5:18",
            EdgeState = "Approved", CredentialHash = "old-key", PendingSecret = "old-secret",
            KioskId = kiosk.Id, FarmingAreaId = kiosk.FarmingAreaId
        };
        var sensor = new Sensor
        {
            DeviceId = old.Id, FarmingAreaId = kiosk.FarmingAreaId, SensorCode = "float_1",
            ControllerPortId = Guid.NewGuid(), LastSeenAt = DateTime.UtcNow,
            ConfigurationVersion = 1, AppliedConfigurationVersion = 1,
            LastConfigurationAppliedAt = DateTime.UtcNow
        };
        var inventory = new[] { profile, old };
        var kiosks = new Mock<IRepository<FarmKiosk>>();
        kiosks.Setup(repo => repo.GetByIdAsync(kiosk.Id, It.IsAny<CancellationToken>())).ReturnsAsync(kiosk);
        var devices = new Mock<IRepository<Device>>();
        devices.Setup(repo => repo.GetByIdAsync(profile.Id, It.IsAny<CancellationToken>())).ReturnsAsync(profile);
        devices.Setup(repo => repo.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Device, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<Device, bool>> filter, CancellationToken _) => inventory.Where(filter.Compile()).ToArray());
        var commands = new Mock<IRepository<EdgeCommand>>();
        commands.Setup(repo => repo.AnyAsync(It.IsAny<System.Linq.Expressions.Expression<Func<EdgeCommand, bool>>>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var rails = new Mock<IRepository<CameraRail>>();
        rails.Setup(repo => repo.AnyAsync(It.IsAny<System.Linq.Expressions.Expression<Func<CameraRail, bool>>>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var sensors = new Mock<IRepository<Sensor>>();
        sensors.Setup(repo => repo.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Sensor, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<Sensor, bool>> filter, CancellationToken _) =>
                new[] { sensor }.Where(filter.Compile()).ToArray());
        uow.Setup(unit => unit.FarmKiosks).Returns(kiosks.Object);
        uow.Setup(unit => unit.Devices).Returns(devices.Object);
        uow.Setup(unit => unit.EdgeCommands).Returns(commands.Object);
        uow.Setup(unit => unit.CameraRails).Returns(rails.Object);
        uow.Setup(unit => unit.Sensors).Returns(sensors.Object);
        uow.Setup(unit => unit.ExecuteSerializableAsync(It.IsAny<Func<CancellationToken, Task<ApiResponse<EdgeControllerDto>>>>(), It.IsAny<CancellationToken>()))
            .Returns((Func<CancellationToken, Task<ApiResponse<EdgeControllerDto>>> operation, CancellationToken token) => operation(token));

        var service = new KioskProvisioningService(uow.Object, current.Object);
        var scope = await service.GetDeviceBindingScopeAsync(profile.Id);
        if (targetMac is not null)
        {
            await Assert.ThrowsAsync<AppException>(() => service.BindPreparedDeviceAsync(scope, old.MacAddress!));
            Assert.Equal(targetMac, profile.MacAddress);
            Assert.Equal("Approved", profile.EdgeState);
        }
        var prompt = await Assert.ThrowsAsync<RailBoardInUseException>(() => service.BindPreparedDeviceAsync(scope, old.MacAddress!, replaceTargetMac: targetMac));
        Assert.True(prompt.CanReuse);
        Assert.Equal(old.Id, prompt.OwnerId);
        Assert.Equal("Approved", old.EdgeState);
        Assert.Equal(old.Id, sensor.DeviceId);

        await service.BindPreparedDeviceAsync(scope, old.MacAddress!, reuseOwnerId: old.Id, replaceTargetMac: targetMac);
        Assert.Equal("Revoked", old.EdgeState);
        Assert.Null(old.MacAddress);
        Assert.Null(old.CredentialHash);
        Assert.Null(old.PendingSecret);
        Assert.Equal("68:FE:71:16:A5:18", profile.MacAddress);
        Assert.Null(profile.CredentialHash);
        Assert.Equal(oldType is "esp32" or "esp32-ras" ? profile.Id : old.Id, sensor.DeviceId);
        Assert.Equal("esp32-ras", profile.DeviceType);
        if (oldType is "esp32" or "esp32-ras")
        {
            Assert.Null(sensor.ControllerPortId);
            Assert.Null(sensor.LastSeenAt);
            Assert.Null(sensor.AppliedConfigurationVersion);
            Assert.Equal(2, sensor.ConfigurationVersion);
            sensors.Verify(repo => repo.Update(sensor), Times.Once);
        }
    }

    [Fact]
    public async Task Prepared_rail_binding_preserves_the_profile_and_cannot_be_retargeted()
    {
        var (uow, current) = Fixture(Guid.NewGuid(), UserRole.SystemAdministrator, null);
        var kiosk = new FarmKiosk { Code = "KIOSK-011", FarmingAreaId = Guid.NewGuid() };
        var profile = new Device
        {
            DeviceCode = "CTRL-21CE30E1-5C44-4F10-BA82-9C99187F9565",
            DeviceType = "esp32-rail", EdgeState = "Unprovisioned", Name = "Rail profile",
            FarmingAreaId = kiosk.FarmingAreaId, KioskId = kiosk.Id
        };
        var kiosks = new Mock<IRepository<FarmKiosk>>();
        kiosks.Setup(repo => repo.GetByIdAsync(kiosk.Id, It.IsAny<CancellationToken>())).ReturnsAsync(kiosk);
        var devices = new Mock<IRepository<Device>>();
        devices.Setup(repo => repo.GetByIdAsync(profile.Id, It.IsAny<CancellationToken>())).ReturnsAsync(profile);
        devices.Setup(repo => repo.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Device, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<Device, bool>> filter, CancellationToken _) => new[] { profile }.Where(filter.Compile()).ToArray());
        uow.Setup(unit => unit.FarmKiosks).Returns(kiosks.Object);
        uow.Setup(unit => unit.Devices).Returns(devices.Object);
        uow.Setup(unit => unit.EdgeCommands).Returns(Mock.Of<IRepository<EdgeCommand>>());
        uow.Setup(unit => unit.ExecuteSerializableAsync(It.IsAny<Func<CancellationToken, Task<ApiResponse<EdgeControllerDto>>>>(), It.IsAny<CancellationToken>()))
            .Returns((Func<CancellationToken, Task<ApiResponse<EdgeControllerDto>>> operation, CancellationToken token) => operation(token));
        var service = new KioskProvisioningService(uow.Object, current.Object);
        var scope = await service.GetRailBindingScopeAsync(profile.Id);
        const string mac = "80:F1:B2:D6:85:46";
        await Assert.ThrowsAsync<AppException>(() => service.BindPreparedRailAsync(scope with { KioskId = Guid.NewGuid() }, mac));

        var result = await service.BindPreparedRailAsync(scope, mac);
        Assert.Equal(profile.Id, result.Data!.Id);
        Assert.Equal(scope.ProfileCode, profile.DeviceCode);
        Assert.Equal(mac, result.Data.Mac);
        Assert.Equal("Rail profile", profile.Name);
        Assert.Equal(kiosk.Id, profile.KioskId);
        Assert.Equal("Unprovisioned", profile.EdgeState);
        Assert.Null(profile.CredentialHash);
        await service.BindPreparedRailAsync(scope, "80-f1-b2-d6-85-46");
        await Assert.ThrowsAsync<AppException>(() => service.BindPreparedRailAsync(scope, "80:F1:B2:D6:00:01"));
        uow.Verify(unit => unit.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reusing_rail_board_requires_revocation_and_confirmation_and_allows_binding_back(bool crossesArea)
    {
        var (uow, current) = Fixture(Guid.NewGuid(), UserRole.SystemAdministrator, null);
        var kiosk = new FarmKiosk { Code = "KIOSK-011", FarmingAreaId = Guid.NewGuid() };
        var sourceKiosk = crossesArea ? new FarmKiosk { Code = "KIOSK-012", FarmingAreaId = Guid.NewGuid() } : kiosk;
        const string boardCode = "RailCam-8546";
        const string mac = "80:F1:B2:D6:85:46";
        var original = new Device
        {
            DeviceCode = boardCode, Name = "Original", DeviceType = "esp32-rail",
            EdgeState = "Approved", MacAddress = mac, CredentialHash = "old-key",
            KioskId = sourceKiosk.Id, FarmingAreaId = sourceKiosk.FarmingAreaId
        };
        var target = new Device
        {
            DeviceCode = $"CTRL-{Guid.NewGuid():D}".ToUpperInvariant(), Name = "Target", DeviceType = "esp32-rail",
            EdgeState = "Unprovisioned", KioskId = kiosk.Id, FarmingAreaId = kiosk.FarmingAreaId
        };
        var inventory = new[] { original, target };
        var sourceRail = new CameraRail { ControllerDeviceId = original.Id, KioskId = sourceKiosk.Id, FarmingAreaId = sourceKiosk.FarmingAreaId };
        var history = new EdgeCommand { DeviceCode = boardCode, Status = "acknowledged" };
        var kiosks = new Mock<IRepository<FarmKiosk>>();
        kiosks.Setup(repo => repo.GetByIdAsync(kiosk.Id, It.IsAny<CancellationToken>())).ReturnsAsync(kiosk);
        kiosks.Setup(repo => repo.GetByIdAsync(sourceKiosk.Id, It.IsAny<CancellationToken>())).ReturnsAsync(sourceKiosk);
        var devices = new Mock<IRepository<Device>>();
        devices.Setup(repo => repo.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => inventory.Single(item => item.Id == id));
        devices.Setup(repo => repo.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Device, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<Device, bool>> filter, CancellationToken _) => inventory.Where(filter.Compile()).ToArray());
        var commands = new Mock<IRepository<EdgeCommand>>();
        commands.Setup(repo => repo.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<EdgeCommand, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<EdgeCommand, bool>> filter, CancellationToken _) => new[] { history }.Where(filter.Compile()).ToArray());
        uow.Setup(unit => unit.FarmKiosks).Returns(kiosks.Object);
        uow.Setup(unit => unit.Devices).Returns(devices.Object);
        uow.Setup(unit => unit.EdgeCommands).Returns(commands.Object);
        var rails = new Mock<IRepository<CameraRail>>();
        rails.Setup(repo => repo.AnyAsync(It.IsAny<System.Linq.Expressions.Expression<Func<CameraRail, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<CameraRail, bool>> predicate, CancellationToken _) => predicate.Compile()(sourceRail));
        uow.Setup(unit => unit.CameraRails).Returns(rails.Object);
        uow.Setup(unit => unit.ExecuteSerializableAsync(It.IsAny<Func<CancellationToken, Task<ApiResponse<EdgeControllerDto>>>>(), It.IsAny<CancellationToken>()))
            .Returns((Func<CancellationToken, Task<ApiResponse<EdgeControllerDto>>> operation, CancellationToken token) => operation(token));

        var service = new KioskProvisioningService(uow.Object, current.Object);
        var standardScope = await service.GetRailBindingScopeAsync(target.Id);
        var scope = standardScope with { AllowCrossAreaReuse = crossesArea };
        var blocked = await Assert.ThrowsAsync<RailBoardInUseException>(() => service.BindPreparedRailAsync(scope, mac, reuseOwnerId: original.Id));
        Assert.False(blocked.CanReuse);
        Assert.Contains(original.Name, blocked.Message);
        Assert.Equal(boardCode, original.DeviceCode);

        await service.RejectControllerAsync(original.Id);
        if (crossesArea)
            await Assert.ThrowsAsync<AppException>(() => service.BindPreparedRailAsync(standardScope, mac, reuseOwnerId: original.Id));
        var pending = await Assert.ThrowsAsync<RailBoardInUseException>(() => service.BindPreparedRailAsync(scope, mac));
        Assert.True(pending.CanReuse);
        Assert.Equal(original.Id, pending.OwnerId);

        if (crossesArea)
        {
            sourceRail.CurrentKind = "capture";
            var active = await Assert.ThrowsAsync<RailBoardInUseException>(() => service.BindPreparedRailAsync(scope, mac, reuseOwnerId: original.Id));
            Assert.False(active.CanReuse);
            Assert.Equal(mac, original.MacAddress);
            sourceRail.CurrentKind = null;
        }
        await service.BindPreparedRailAsync(scope, mac, reuseOwnerId: original.Id);
        Assert.Equal(scope.ProfileCode, target.DeviceCode);
        Assert.Equal(mac, target.MacAddress);
        Assert.Equal("Unprovisioned", target.EdgeState);
        Assert.Null(original.MacAddress);
        Assert.Equal(boardCode, original.DeviceCode);
        Assert.Equal(original.DeviceCode, history.DeviceCode);
        Assert.Equal("Revoked", original.EdgeState);
        Assert.Equal(sourceKiosk.Id, original.KioskId);
        Assert.Equal(sourceKiosk.FarmingAreaId, original.FarmingAreaId);
        Assert.Equal(original.Id, sourceRail.ControllerDeviceId);
        await Assert.ThrowsAsync<AppException>(() => service.ApproveControllerAsync(original.Id));

        var restore = (await service.GetRailBindingScopeAsync(original.Id)) with { AllowCrossAreaReuse = crossesArea };
        await Assert.ThrowsAsync<RailBoardInUseException>(() => service.BindPreparedRailAsync(restore, mac, reuseOwnerId: target.Id));
        await service.RejectControllerAsync(target.Id);
        await service.BindPreparedRailAsync(restore, mac, reuseOwnerId: target.Id);
        Assert.Equal(boardCode, original.DeviceCode);
        Assert.Equal(mac, original.MacAddress);
        Assert.Equal(boardCode, history.DeviceCode);
        Assert.Equal("Revoked", target.EdgeState);
        Assert.Null(target.MacAddress);
    }

    [Fact]
    public async Task Automatic_rail_binding_appends_a_suffix_only_for_a_different_mac()
    {
        var (uow, current) = Fixture(Guid.NewGuid(), UserRole.SystemAdministrator, null);
        var kiosk = new FarmKiosk { Code = "KIOSK-011", FarmingAreaId = Guid.NewGuid() };
        var inventory = new List<Device>();
        var kiosks = new Mock<IRepository<FarmKiosk>>();
        kiosks.Setup(repo => repo.GetByIdAsync(kiosk.Id, It.IsAny<CancellationToken>())).ReturnsAsync(kiosk);
        var devices = new Mock<IRepository<Device>>();
        devices.Setup(repo => repo.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Device, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<Device, bool>> filter, CancellationToken _) =>
                inventory.Where(filter.Compile()).ToArray());
        devices.Setup(repo => repo.AddAsync(It.IsAny<Device>(), It.IsAny<CancellationToken>()))
            .Callback<Device, CancellationToken>((device, _) => inventory.Add(device)).Returns(Task.CompletedTask);
        uow.Setup(unit => unit.FarmKiosks).Returns(kiosks.Object);
        uow.Setup(unit => unit.Devices).Returns(devices.Object);
        uow.Setup(unit => unit.ExecuteSerializableAsync(It.IsAny<Func<CancellationToken, Task<ApiResponse<EdgeControllerDto>>>>(), It.IsAny<CancellationToken>()))
            .Returns((Func<CancellationToken, Task<ApiResponse<EdgeControllerDto>>> operation, CancellationToken token) => operation(token));
        var service = new KioskProvisioningService(uow.Object, current.Object);
        var scope = await service.GetAutomaticRailBindingScopeAsync(kiosk.Id);

        await Assert.ThrowsAsync<AppException>(() => service.BindPreparedRailAsync(scope, "80:F1:B2:D6:85:46", statusOnly: true));
        Assert.Empty(inventory);
        var first = await service.BindPreparedRailAsync(scope, "80:F1:B2:D6:85:46");
        var second = await service.BindPreparedRailAsync(scope, "82:F1:B2:D6:85:46");
        var third = await service.BindPreparedRailAsync(scope, "84:F1:B2:D6:85:46");
        var repeat = await service.BindPreparedRailAsync(scope, "82-f1-b2-d6-85-46");
        Assert.Equal("RailCam-8546", first.Data!.DeviceCode);
        Assert.Equal("RailCam-8546-2", second.Data!.DeviceCode);
        Assert.Equal("RailCam-8546-3", third.Data!.DeviceCode);
        Assert.Equal(second.Data.Id, repeat.Data!.Id);
        Assert.Equal(3, inventory.Count);
    }

    [Fact]
    public async Task Original_RailCam_Firmware_Registers_Its_Assigned_Profile_By_Mac()
    {
        const string key = "kiosk-test-key";
        var kiosk = new FarmKiosk { FarmingAreaId = Guid.NewGuid(), Code = "KIOSK-TEST" };
        var profile = new Device
        {
            DeviceCode = $"CTRL-{Guid.NewGuid():D}".ToUpperInvariant(), DeviceType = "esp32-rail",
            MacAddress = "80:F1:B2:D6:85:46", FarmingAreaId = kiosk.FarmingAreaId,
            KioskId = kiosk.Id, EdgeState = "Unprovisioned"
        };
        var credentials = new Mock<IRepository<KioskCredential>>();
        credentials.Setup(r => r.FirstOrDefaultAsync(It.IsAny<System.Linq.Expressions.Expression<Func<KioskCredential, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new KioskCredential { KioskId = kiosk.Id, SecretHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))) });
        var kiosks = new Mock<IRepository<FarmKiosk>>();
        kiosks.Setup(r => r.GetByIdAsync(kiosk.Id, It.IsAny<CancellationToken>())).ReturnsAsync(kiosk);
        var devices = new Mock<IRepository<Device>>();
        devices.Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Device, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<Device, bool>> predicate, CancellationToken _) => new[] { profile }.Where(predicate.Compile()).ToArray());
        var uow = new Mock<IUnitOfWork>();
        uow.Setup(x => x.KioskCredentials).Returns(credentials.Object);
        uow.Setup(x => x.FarmKiosks).Returns(kiosks.Object);
        uow.Setup(x => x.Devices).Returns(devices.Object);
        var service = new KioskProvisioningService(uow.Object, Mock.Of<ICurrentUserService>());
        var request = new RegisterControllerRequest("RailCam-8546", profile.MacAddress, null, null, null, ResolveRailProfile: true);

        var registered = await service.RegisterControllerAsync(key, request);
        Assert.Equal(profile.Id, registered.Data!.DeviceId);
        Assert.Equal(profile.DeviceCode, registered.Data.DeviceCode);
        Assert.Equal("Pending", registered.Data.EdgeState);

        var differentBoard = await service.RegisterControllerAsync(key, request with { Mac = "82:F1:B2:D6:85:46" });
        Assert.Equal(Guid.Empty, differentBoard.Data!.DeviceId);
        Assert.Equal("Unprovisioned", differentBoard.Data.EdgeState);
        uow.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Delete_kiosk_reports_which_rail_must_be_reassigned_before_deletion()
    {
        var (uow, current) = Fixture(Guid.NewGuid(), UserRole.SystemAdministrator, null);
        var kiosk = new FarmKiosk { FarmingAreaId = Guid.NewGuid(), Code = "KIOSK-007", Status = "Revoked" };
        var kiosks = new Mock<IRepository<FarmKiosk>>();
        kiosks.Setup(repo => repo.GetByIdAsync(kiosk.Id, It.IsAny<CancellationToken>())).ReturnsAsync(kiosk);
        var rails = new Mock<IRepository<CameraRail>>();
        rails.Setup(repo => repo.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<CameraRail, bool>>>(),
            It.IsAny<CancellationToken>())).ReturnsAsync(new[] { new CameraRail { KioskId = kiosk.Id, Code = "RAIL-001" } });
        uow.Setup(unit => unit.FarmKiosks).Returns(kiosks.Object);
        uow.Setup(unit => unit.CameraRails).Returns(rails.Object);
        var service = new KioskProvisioningService(uow.Object, current.Object);

        var act = () => service.DeleteAsync(kiosk.Id);
        var error = await act.Should().ThrowAsync<AppException>();
        error.Which.StatusCode.Should().Be(409);
        error.Which.Message.Should().Contain("RAIL-001");
        uow.Verify(unit => unit.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("Revoked", false, false, false)]
    [InlineData("Online", false, false, false)]
    [InlineData("Online", true, false, false)]
    [InlineData("Online", false, true, false)]
    [InlineData("Online", false, false, true)]
    public async Task Moving_controller_keeps_the_device_and_moves_only_its_idle_rail(
        string edgeState, bool staleOwner, bool pendingCommand, bool activeRail)
    {
        var areaId = Guid.NewGuid();
        var (uow, current) = Fixture(Guid.NewGuid(), UserRole.SystemAdministrator, null);
        var source = new FarmKiosk { Code = "KIOSK-007", FarmingAreaId = areaId, Status = edgeState == "Revoked" ? "Revoked" : "Online" };
        var target = new FarmKiosk { Code = "KIOSK-009", FarmingAreaId = areaId, Status = "Online" };
        var device = new Device
        {
            DeviceCode = "RailCam-8546", KioskId = source.Id, FarmingAreaId = areaId, EdgeState = edgeState,
            Name = "Rail camera", MacAddress = "AA:BB:CC:DD:85:46",
            CredentialHash = "old", PendingSecret = "old", IpAddress = "192.168.1.10", LastSeenAt = DateTime.UtcNow
        };
        var rail = new CameraRail
        {
            FarmingAreaId = areaId, ControllerDeviceId = device.Id, KioskId = source.Id, Code = "RAIL-001",
            IsEnabled = true, CurrentKind = activeRail ? "capture" : null
        };
        var devices = new Mock<IRepository<Device>>();
        devices.Setup(repo => repo.GetByIdAsync(device.Id, It.IsAny<CancellationToken>())).ReturnsAsync(device);
        var kiosks = new Mock<IRepository<FarmKiosk>>();
        kiosks.Setup(repo => repo.GetByIdAsync(source.Id, It.IsAny<CancellationToken>())).ReturnsAsync(source);
        kiosks.Setup(repo => repo.GetByIdAsync(target.Id, It.IsAny<CancellationToken>())).ReturnsAsync(target);
        var rails = new Mock<IRepository<CameraRail>>();
        rails.Setup(repo => repo.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<CameraRail, bool>>>(),
            It.IsAny<CancellationToken>())).ReturnsAsync(new[] { rail });
        uow.Setup(unit => unit.Devices).Returns(devices.Object);
        uow.Setup(unit => unit.FarmKiosks).Returns(kiosks.Object);
        uow.Setup(unit => unit.CameraRails).Returns(rails.Object);
        var commands = new Mock<IRepository<EdgeCommand>>();
        commands.Setup(repo => repo.AnyAsync(It.IsAny<System.Linq.Expressions.Expression<Func<EdgeCommand, bool>>>(),
            It.IsAny<CancellationToken>())).ReturnsAsync(pendingCommand);
        uow.Setup(unit => unit.EdgeCommands).Returns(commands.Object);
        uow.Setup(unit => unit.ExecuteSerializableAsync(It.IsAny<Func<CancellationToken, Task<ApiResponse<EdgeControllerDto>>>>(), It.IsAny<CancellationToken>()))
            .Returns((Func<CancellationToken, Task<ApiResponse<EdgeControllerDto>>> operation, CancellationToken token) => operation(token));
        var service = new KioskProvisioningService(uow.Object, current.Object);
        var request = new ChangeControllerKioskRequest(target.Id, staleOwner ? null : source.Id);

        if (staleOwner || pendingCommand || activeRail)
        {
            var act = () => service.ChangeControllerKioskAsync(device.Id, request);
            var error = await act.Should().ThrowAsync<AppException>();
            error.Which.StatusCode.Should().Be(409);
            device.KioskId.Should().Be(source.Id);
            rail.KioskId.Should().Be(source.Id);
            device.CredentialHash.Should().Be("old");
            uow.Verify(unit => unit.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
            return;
        }

        var result = await service.ChangeControllerKioskAsync(device.Id, request);
        result.Data!.Id.Should().Be(device.Id);
        device.DeviceCode.Should().Be("RailCam-8546");
        device.Name.Should().Be("Rail camera");
        device.MacAddress.Should().Be("AA:BB:CC:DD:85:46");
        device.KioskId.Should().Be(target.Id);
        device.EdgeState.Should().Be("Unprovisioned");
        device.CredentialHash.Should().BeNull();
        device.PendingSecret.Should().BeNull();
        device.LastSeenAt.Should().BeNull();
        rail.KioskId.Should().Be(target.Id);
        rail.ControllerDeviceId.Should().Be(device.Id);
        rail.Code.Should().Be("RAIL-001");
        rail.IsEnabled.Should().BeTrue();

        device.EdgeState = "Approved";
        device.CredentialHash = "new";
        var replay = await service.ChangeControllerKioskAsync(device.Id, request);
        replay.Data!.EdgeState.Should().Be("Approved");
        device.CredentialHash.Should().Be("new");
        uow.Verify(unit => unit.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Farm_user_cannot_list_kiosks_from_another_area()
    {
        var userId = Guid.NewGuid();
        var areaA = Guid.NewGuid();
        var areaB = Guid.NewGuid();
        var (uow, current) = Fixture(userId, UserRole.FarmStaff, areaA);
        var service = new KioskProvisioningService(uow.Object, current.Object);

        var act = () => service.ListAsync(areaB);

        var error = await act.Should().ThrowAsync<AppException>();
        error.Which.StatusCode.Should().Be(403);
        uow.Verify(
            unit => unit.FarmKiosks,
            Times.Never);
    }

    [Fact]
    public async Task System_administrator_can_read_technical_kiosk_data()
    {
        var userId = Guid.NewGuid();
        var area = Guid.NewGuid();
        var (uow, current) = Fixture(
            userId, UserRole.SystemAdministrator, assignedArea: null);
        var kiosks = new Mock<IRepository<FarmKiosk>>();
        kiosks.Setup(repo => repo.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<FarmKiosk, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FarmKiosk>());
        var codes = new Mock<IRepository<KioskProvisioningCode>>();
        codes.Setup(repo => repo.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<KioskProvisioningCode>());
        uow.Setup(unit => unit.FarmKiosks).Returns(kiosks.Object);
        uow.Setup(unit => unit.KioskProvisioningCodes).Returns(codes.Object);
        var service = new KioskProvisioningService(uow.Object, current.Object);

        var result = await service.ListAsync(area);

        result.Success.Should().BeTrue();
        result.Data.Should().BeEmpty();
    }

    [Fact]
    public async Task GetSession_is_read_only_and_does_not_touch_last_seen()
    {
        const string secret = "kiosk-secret";
        var areaId = Guid.NewGuid();
        var kiosk = new FarmKiosk
        {
            Id = Guid.NewGuid(),
            Code = "KIOSK-001",
            FarmingAreaId = areaId,
            Status = "Offline",
            LastSeenAt = DateTime.UtcNow.AddHours(-1)
        };
        var originalLastSeen = kiosk.LastSeenAt;
        var credentials = new Mock<IRepository<KioskCredential>>();
        credentials.Setup(repo => repo.FirstOrDefaultAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<KioskCredential, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new KioskCredential
            {
                KioskId = kiosk.Id,
                SecretHash = Convert.ToHexString(
                    SHA256.HashData(Encoding.UTF8.GetBytes(secret)))
            });
        var kiosks = new Mock<IRepository<FarmKiosk>>();
        kiosks.Setup(repo => repo.GetByIdAsync(kiosk.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(kiosk);
        var areas = new Mock<IRepository<FarmingArea>>();
        areas.Setup(repo => repo.GetByIdAsync(areaId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FarmingArea { Id = areaId, Code = "AREA-A", Name = "Khu A" });
        var uow = new Mock<IUnitOfWork>();
        uow.Setup(unit => unit.KioskCredentials).Returns(credentials.Object);
        uow.Setup(unit => unit.FarmKiosks).Returns(kiosks.Object);
        uow.Setup(unit => unit.FarmingAreas).Returns(areas.Object);
        var service = new KioskProvisioningService(
            uow.Object, Mock.Of<ICurrentUserService>());

        var result = await service.GetSessionAsync(secret);

        result.Data!.Status.Should().Be("Offline");
        kiosk.LastSeenAt.Should().Be(originalLastSeen);
        uow.Verify(unit => unit.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Approve_IsIdempotent_AndDoesNotMarkPendingControllerOnline()
    {
        var areaId = Guid.NewGuid();
        var (uow, current) = Fixture(Guid.NewGuid(), UserRole.SystemAdministrator, null);
        var kiosk = new FarmKiosk { FarmingAreaId = areaId, Code = "KIOSK-TEST" };
        var device = new Device { DeviceCode = "ESP-TEST", KioskId = kiosk.Id, FarmingAreaId = areaId, EdgeState = "Pending" };
        var devices = new Mock<IRepository<Device>>();
        devices.Setup(r => r.GetByIdAsync(device.Id, It.IsAny<CancellationToken>())).ReturnsAsync(device);
        var kiosks = new Mock<IRepository<FarmKiosk>>();
        kiosks.Setup(r => r.GetByIdAsync(kiosk.Id, It.IsAny<CancellationToken>())).ReturnsAsync(kiosk);
        uow.Setup(x => x.Devices).Returns(devices.Object);
        uow.Setup(x => x.FarmKiosks).Returns(kiosks.Object);
        var service = new KioskProvisioningService(uow.Object, current.Object);
        var first = await service.ApproveControllerAsync(device.Id);
        first.Data!.EdgeState.Should().Be("Approved");
        device.Status.Should().Be(DeviceStatus.Offline);
        var hash = device.CredentialHash;
        var secret = device.PendingSecret;
        hash.Should().NotBeNullOrWhiteSpace();
        await service.ApproveControllerAsync(device.Id);
        device.CredentialHash.Should().Be(hash);
        device.PendingSecret.Should().Be(secret);
        uow.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RevokeKiosk_RevokesAssociatedDeviceCredentials()
    {
        var (uow, current) = Fixture(Guid.NewGuid(), UserRole.SystemAdministrator, null);
        var kiosk = new FarmKiosk { FarmingAreaId = Guid.NewGuid(), Code = "KIOSK-TEST" };
        var device = new Device { DeviceCode = "ESP-TEST", KioskId = kiosk.Id, EdgeState = "Online",
            CredentialHash = "test-hash", PendingSecret = "test-pending", Status = DeviceStatus.Online };
        var devices = new Mock<IRepository<Device>>();
        devices.Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Device,bool>>>(), It.IsAny<CancellationToken>())).ReturnsAsync(new[] {device});
        var kiosks = new Mock<IRepository<FarmKiosk>>();
        kiosks.Setup(r => r.GetByIdAsync(kiosk.Id, It.IsAny<CancellationToken>())).ReturnsAsync(kiosk);
        var codes = new Mock<IRepository<KioskProvisioningCode>>();
        codes.Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<KioskProvisioningCode,bool>>>(), It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<KioskProvisioningCode>());
        var credentials = new Mock<IRepository<KioskCredential>>();
        credentials.Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<KioskCredential,bool>>>(), It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<KioskCredential>());
        uow.Setup(x => x.Devices).Returns(devices.Object);
        uow.Setup(x => x.FarmKiosks).Returns(kiosks.Object);
        uow.Setup(x => x.KioskProvisioningCodes).Returns(codes.Object);
        uow.Setup(x => x.KioskCredentials).Returns(credentials.Object);
        var service = new KioskProvisioningService(uow.Object, current.Object);
        await service.RevokeAsync(kiosk.Id);
        kiosk.Status.Should().Be("Revoked");
        device.EdgeState.Should().Be("Revoked");
        device.CredentialHash.Should().BeNull();
        device.PendingSecret.Should().BeNull();
        device.Status.Should().Be(DeviceStatus.Offline);
    }

    [Theory]
    [InlineData("Rejected")]
    [InlineData("Revoked")]
    [InlineData("Approved")]
    public async Task Registration_DoesNotRestoreBlockedStateOrClaimOnline(string state)
    {
        const string key = "kiosk-test-key";
        var kiosk = new FarmKiosk { FarmingAreaId = Guid.NewGuid(), Code = "KIOSK-TEST" };
        var device = new Device { DeviceCode = "ESP-TEST", KioskId = kiosk.Id,
            FarmingAreaId = kiosk.FarmingAreaId, EdgeState = state, Status = DeviceStatus.Offline };
        var uow = new Mock<IUnitOfWork>();
        var credentials = new Mock<IRepository<KioskCredential>>();
        credentials.Setup(r => r.FirstOrDefaultAsync(It.IsAny<System.Linq.Expressions.Expression<Func<KioskCredential,bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new KioskCredential { KioskId = kiosk.Id, SecretHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))) });
        var kiosks = new Mock<IRepository<FarmKiosk>>();
        kiosks.Setup(r => r.GetByIdAsync(kiosk.Id, It.IsAny<CancellationToken>())).ReturnsAsync(kiosk);
        var devices = new Mock<IRepository<Device>>();
        devices.Setup(r => r.FirstOrDefaultAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Device,bool>>>(), It.IsAny<CancellationToken>())).ReturnsAsync(device);
        uow.Setup(x => x.KioskCredentials).Returns(credentials.Object);
        uow.Setup(x => x.FarmKiosks).Returns(kiosks.Object);
        uow.Setup(x => x.Devices).Returns(devices.Object);
        var service = new KioskProvisioningService(uow.Object, Mock.Of<ICurrentUserService>());
        var result = await service.RegisterControllerAsync(key, new CrabSenseBE.Application.DTOs.Kiosk.RegisterControllerRequest(device.DeviceCode,null,null,null,null));
        result.Data!.EdgeState.Should().Be(state);
        device.Status.Should().Be(DeviceStatus.Offline);
        device.LastSeenAt.Should().BeNull();
        if (state != "Approved") uow.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("esp32", "AA:BB:CC:DD:EE:FF", "aa-bb-cc-dd-ee-ff", false)]
    [InlineData("camera", null, null, true)]
    [InlineData("esp32", "AA:BB:CC:DD:EE:FF", "11:22:33:44:55:66", true)]
    public async Task Registration_UsesCaseInsensitiveIdentityAndProtectsExistingDevice(string type,string? storedMac,string? reportedMac,bool rejected)
    {
        const string key="kiosk-test-key";
        var kiosk=new FarmKiosk{FarmingAreaId=Guid.NewGuid(),Code="KIOSK-TEST"};
        var device=new Device{DeviceCode="ESP-TEST",DeviceType=type,MacAddress=storedMac,FarmingAreaId=kiosk.FarmingAreaId,EdgeState="Unprovisioned"};
        var uow=new Mock<IUnitOfWork>();
        var credentials=new Mock<IRepository<KioskCredential>>();
        credentials.Setup(r=>r.FirstOrDefaultAsync(It.IsAny<System.Linq.Expressions.Expression<Func<KioskCredential,bool>>>(),It.IsAny<CancellationToken>()))
            .ReturnsAsync(new KioskCredential{KioskId=kiosk.Id,SecretHash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))});
        var kiosks=new Mock<IRepository<FarmKiosk>>();
        kiosks.Setup(r=>r.GetByIdAsync(kiosk.Id,It.IsAny<CancellationToken>())).ReturnsAsync(kiosk);
        var devices=new Mock<IRepository<Device>>();
        devices.Setup(r=>r.FirstOrDefaultAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Device,bool>>>(),It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<Device,bool>> predicate,CancellationToken _) => predicate.Compile()(device)?device:null);
        uow.Setup(x=>x.KioskCredentials).Returns(credentials.Object);
        uow.Setup(x=>x.FarmKiosks).Returns(kiosks.Object);
        uow.Setup(x=>x.Devices).Returns(devices.Object);
        var service=new KioskProvisioningService(uow.Object,Mock.Of<ICurrentUserService>());
        var request=new CrabSenseBE.Application.DTOs.Kiosk.RegisterControllerRequest("esp-test",reportedMac,null,null,null);
        if(rejected)
        {
            var error=await Assert.ThrowsAsync<AppException>(()=>service.RegisterControllerAsync(key,request));
            Assert.Equal(409,error.StatusCode);
            Assert.Null(device.KioskId);
            uow.Verify(x=>x.SaveChangesAsync(It.IsAny<CancellationToken>()),Times.Never);
        }
        else
        {
            var result=await service.RegisterControllerAsync(key,request);
            Assert.Equal(device.Id,result.Data!.DeviceId);
            Assert.Equal("esp-test",device.DeviceCode);
            Assert.Equal("esp-test",result.Data.DeviceCode);
            Assert.Equal("Pending",device.EdgeState);
            Assert.Equal(kiosk.Id,device.KioskId);
            Assert.Equal(DeviceStatus.Offline,device.Status);
            Assert.Null(device.CredentialHash);
        }
    }

    [Theory]
    [InlineData(true,false)]
    [InlineData(false,true)]
    [InlineData(true,true)]
    [InlineData(false,false)]
    public async Task WaterBenchHeartbeat_RefreshesOnlyReportedEligiblePeer(bool masterOnline,bool slaveOnline)
    {
        const string key="kiosk-test-key";
        var kiosk=new FarmKiosk{Id=Guid.NewGuid(),FarmingAreaId=Guid.NewGuid(),Code="KIOSK-TEST"};
        var old=DateTime.UtcNow.AddMinutes(-5);
        Device Peer(string code,Guid owner,string state="Approved") => new()
        {
            DeviceCode=code,KioskId=owner,FarmingAreaId=kiosk.FarmingAreaId,
            EdgeState=state,FirmwareVersion="waterbench-wifi-onboarding",
            Status=DeviceStatus.Online,LastSeenAt=old,IpAddress="192.168.1.91"
        };
        var master=Peer("waterbench-master-111111111111",kiosk.Id);
        var slave=Peer("waterbench-slave-222222222222",kiosk.Id);
        var foreign=Peer(master.DeviceCode,Guid.NewGuid());
        var rejected=Peer(slave.DeviceCode,kiosk.Id,"Rejected");
        var otherArea=Peer(master.DeviceCode,kiosk.Id);
        otherArea.FarmingAreaId=Guid.NewGuid();
        var maintenance=Peer(slave.DeviceCode,kiosk.Id);
        maintenance.Status=DeviceStatus.Maintenance;
        var otherBoard=Peer("waterbench-slave-333333333333",kiosk.Id);
        var excluded=new[]{foreign,rejected,otherArea,maintenance,otherBoard};
        var all=new[]{master,slave}.Concat(excluded);
        var credentials=new Mock<IRepository<KioskCredential>>();
        credentials.Setup(r=>r.FirstOrDefaultAsync(It.IsAny<System.Linq.Expressions.Expression<Func<KioskCredential,bool>>>(),It.IsAny<CancellationToken>()))
            .ReturnsAsync(new KioskCredential{KioskId=kiosk.Id,SecretHash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))});
        var kiosks=new Mock<IRepository<FarmKiosk>>();
        kiosks.Setup(r=>r.GetByIdAsync(kiosk.Id,It.IsAny<CancellationToken>())).ReturnsAsync(kiosk);
        var areas=new Mock<IRepository<FarmingArea>>();
        areas.Setup(r=>r.GetByIdAsync(kiosk.FarmingAreaId,It.IsAny<CancellationToken>())).ReturnsAsync(new FarmingArea{Id=kiosk.FarmingAreaId,Code="AREA-A",Name="A"});
        var devices=new Mock<IRepository<Device>>();
        devices.Setup(r=>r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Device,bool>>>(),It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<Device,bool>> predicate,CancellationToken _)=>all.Where(predicate.Compile()).ToArray());
        var uow=new Mock<IUnitOfWork>();
        uow.Setup(x=>x.KioskCredentials).Returns(credentials.Object);
        uow.Setup(x=>x.FarmKiosks).Returns(kiosks.Object);
        uow.Setup(x=>x.FarmingAreas).Returns(areas.Object);
        uow.Setup(x=>x.Devices).Returns(devices.Object);
        var service=new KioskProvisioningService(uow.Object,Mock.Of<ICurrentUserService>());
        var history = new List<ControllerEvent>();
        var events = new Mock<IRepository<ControllerEvent>>();
        events.Setup(x => x.AnyAsync(It.IsAny<System.Linq.Expressions.Expression<Func<ControllerEvent,bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<ControllerEvent,bool>> match, CancellationToken _) => history.Any(match.Compile()));
        events.Setup(x => x.AddAsync(It.IsAny<ControllerEvent>(), It.IsAny<CancellationToken>()))
            .Callback<ControllerEvent,CancellationToken>((entry, _) => history.Add(entry)).Returns(Task.CompletedTask);
        uow.Setup(x => x.ControllerEvents).Returns(events.Object);
        for (var n = 0; n < 2; n++)
            await service.TouchAsync(key,"10.0.0.1",waterBench:new("111111111111","222222222222",
                masterOnline,slaveOnline,"10.0.0.11","10.0.0.12"));
        Assert.Equal((masterOnline ? 0 : 1) + (slaveOnline ? 0 : 1), history.Count);
        Assert.All(history, entry => Assert.Equal(DeviceConnectionPolicy.PeerLoss, entry.Kind));
        Assert.Equal(!masterOnline, history.Any(x => x.DeviceId == master.Id));
        Assert.Equal(!slaveOnline, history.Any(x => x.DeviceId == slave.Id));
        Assert.Equal(masterOnline?DeviceStatus.Online:DeviceStatus.Offline,master.Status);
        Assert.Equal(slaveOnline?DeviceStatus.Online:DeviceStatus.Offline,slave.Status);
        Assert.Equal(masterOnline,master.LastSeenAt>old);
        Assert.Equal(slaveOnline,slave.LastSeenAt>old);
        Assert.Equal("10.0.0.1",kiosk.LanIp);
        Assert.Equal(masterOnline ? "10.0.0.11" : "192.168.1.91",master.IpAddress);
        Assert.Equal(slaveOnline ? "10.0.0.12" : "192.168.1.91",slave.IpAddress);
        Assert.All(excluded,peer => {
            Assert.Equal(old,peer.LastSeenAt);
            Assert.Equal("192.168.1.91",peer.IpAddress);
        });

        // An older Kiosk or a missing/invalid IP must not erase the last known address.
        await service.TouchAsync(key,null,waterBench:new("111111111111","222222222222",true,true));
        foreach (var invalid in new[] { "", "invalid", "10.1", "10.0.0.3:8096", "127.0.0.1", "8.8.8.8", "::1" })
            await service.TouchAsync(key,null,waterBench:new("111111111111","222222222222",true,true,invalid,"172.16.1.22"));
        Assert.Equal(masterOnline ? "10.0.0.11" : "192.168.1.91",master.IpAddress);
        Assert.Equal("172.16.1.22",slave.IpAddress);
        await service.TouchAsync(key,null,waterBench:new("111111111111","222222222222"));
        Assert.Equal("172.16.1.22",slave.IpAddress);
    }

    [Theory]
    [InlineData("RailCam-AABB", "Approved", false, false, false, 2, true)]
    [InlineData("CTRL-21CE30E1-5C44-4F10-BA82-9C99187F9565", "Approved", false, false, false, 2, true)]
    [InlineData("RailCam-AABB-2", "Approved", false, false, false, 2, true)]
    [InlineData("RailCam-AABB", "Pending", false, false, false, 2, false)]
    [InlineData("RailCam-AABB", "Revoked", false, false, false, 2, false)]
    [InlineData("RailCam-AABB", "Approved", true, false, false, 2, false)]
    [InlineData("RailCam-AABB", "Approved", false, true, false, 2, false)]
    [InlineData("CTRL-21CE30E1-5C44-4F10-BA82-9C99187F9565", "Approved", false, false, true, 2, false)]
    [InlineData("RailCam-AABB", "Approved", false, false, false, 45, false)]
    [InlineData("RailCam-AABB", "Approved", false, false, false, -45, false)]
    public async Task RailCamHeartbeat_UsesOnlyFreshEvidenceForItsApprovedKioskAndMac(
        string code, string edgeState, bool foreignKiosk, bool foreignArea, bool wrongMac, int secondsOld, bool online)
    {
        const string key = "kiosk-test-key";
        var kiosk = new FarmKiosk { Id = Guid.NewGuid(), FarmingAreaId = Guid.NewGuid(), Code = "KIOSK-TEST" };
        var received = DateTimeOffset.UtcNow.AddSeconds(-secondsOld);
        var device = new Device
        {
            DeviceCode = code, DeviceType = "esp32-rail", MacAddress = "01:23:45:67:AA:BB",
            KioskId = foreignKiosk ? Guid.NewGuid() : kiosk.Id, FarmingAreaId = foreignArea ? Guid.NewGuid() : kiosk.FarmingAreaId,
            EdgeState = edgeState, Status = DeviceStatus.Offline
        };
        var credentials = new Mock<IRepository<KioskCredential>>();
        credentials.Setup(r => r.FirstOrDefaultAsync(It.IsAny<System.Linq.Expressions.Expression<Func<KioskCredential, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new KioskCredential { KioskId = kiosk.Id, SecretHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))) });
        var kiosks = new Mock<IRepository<FarmKiosk>>();
        kiosks.Setup(r => r.GetByIdAsync(kiosk.Id, It.IsAny<CancellationToken>())).ReturnsAsync(kiosk);
        var areas = new Mock<IRepository<FarmingArea>>();
        areas.Setup(r => r.GetByIdAsync(kiosk.FarmingAreaId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FarmingArea { Id = kiosk.FarmingAreaId, Code = "AREA-A", Name = "A" });
        var devices = new Mock<IRepository<Device>>();
        devices.Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Device, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<Device, bool>> predicate, CancellationToken _) => new[] { device }.Where(predicate.Compile()).ToArray());
        var uow = new Mock<IUnitOfWork>();
        uow.SetupGet(u => u.KioskCredentials).Returns(credentials.Object);
        uow.SetupGet(u => u.FarmKiosks).Returns(kiosks.Object);
        uow.SetupGet(u => u.FarmingAreas).Returns(areas.Object);
        uow.SetupGet(u => u.Devices).Returns(devices.Object);
        var service = new KioskProvisioningService(uow.Object, Mock.Of<ICurrentUserService>());
        var report = new KioskRailPeer(code.ToLowerInvariant(), wrongMac ? "01-23-45-67-CC-DD" : "01-23-45-67-aa-bb", received);

        await service.TouchAsync(key, null, railPeers: new[] { report });

        Assert.Equal(edgeState, device.EdgeState);
        Assert.Equal(online ? DeviceStatus.Online : DeviceStatus.Offline, device.Status);
        Assert.Equal(online ? received.UtcDateTime : (DateTime?)null, device.LastSeenAt);
        if (online)
        {
            await service.TouchAsync(key, null, railPeers: new[] { report with { ReceivedAt = received.AddSeconds(-1) } });
            Assert.Equal(received.UtcDateTime, device.LastSeenAt);
        }
    }

    private static (
        Mock<IUnitOfWork> Uow,
        Mock<ICurrentUserService> Current) Fixture(
        Guid userId,
        UserRole role,
        Guid? assignedArea)
    {
        var current = new Mock<ICurrentUserService>();
        current.SetupGet(service => service.IsAuthenticated).Returns(true);
        current.SetupGet(service => service.UserId).Returns(userId);
        var users = new Mock<IRepository<AppUser>>();
        users.Setup(repo => repo.GetByIdAsync(
                userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AppUser
            {
                Id = userId,
                Username = "scope-user",
                Role = role,
                IsActive = true
            });
        var staffAssignments = new Mock<IRepository<FarmStaffAssignment>>();
        staffAssignments.Setup(repo => repo.FirstOrDefaultAsync(
                It.IsAny<System.Linq.Expressions.Expression<
                    Func<FarmStaffAssignment, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(assignedArea is Guid area
                ? new FarmStaffAssignment
                {
                    StaffUserId = userId,
                    ManagerUserId = Guid.NewGuid(),
                    FarmingAreaId = area
                }
                : null);
        var uow = new Mock<IUnitOfWork>();
        uow.Setup(unit => unit.Users).Returns(users.Object);
        uow.Setup(unit => unit.FarmStaffAssignments)
            .Returns(staffAssignments.Object);
        return (uow, current);
    }

    // 2026-12-03 14:05 (+07): trạng thái kết nối phải theo heartbeat, không cố định "Online"/"Approved".
    [Theory]
    [InlineData("Online", 10, "Online")]
    [InlineData("Online", 120, "Warning")]
    [InlineData("Online", 3600 * 24 * 40, "Offline")]
    [InlineData("Revoked", 10, "Revoked")]
    [InlineData("Created", 10, "Created")]
    public void Kiosk_status_follows_heartbeat(string stored, int ageSeconds, string expected)
    {
        var now = DateTime.UtcNow;
        var kiosk = new FarmKiosk { Status = stored, LastSeenAt = now.AddSeconds(-ageSeconds) };

        KioskProvisioningService.KioskLinkStatus(kiosk, now).Should().Be(expected);
    }

    [Fact]
    public void Kiosk_never_seen_is_offline()
        => KioskProvisioningService.KioskLinkStatus(new FarmKiosk { Status = "Online" }, DateTime.UtcNow)
            .Should().Be("Offline");

    [Theory]
    [InlineData("Approved", 10, "Online")]
    [InlineData("Approved", 60, "Warning")]
    [InlineData("Approved", 7200, "Offline")]
    [InlineData("Pending", 10, "Pending")]
    [InlineData("Rejected", 10, "Rejected")]
    public void Controller_link_follows_heartbeat_once_approved(string edge, int ageSeconds, string expected)
    {
        var now = DateTime.UtcNow;
        var device = new Device
        {
            Status = DeviceStatus.Online, EdgeState = edge, LastSeenAt = now.AddSeconds(-ageSeconds)
        };

        KioskProvisioningService.LinkStatus(device, now).Should().Be(expected);
    }
}
