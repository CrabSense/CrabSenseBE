using CrabSenseBE.Api.Controllers;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.UnitTests.Api;

public sealed class WaterBenchCameraTests
{
    private readonly DateTime now = DateTime.UtcNow;
    private readonly FarmKiosk kiosk = new() { Id = Guid.NewGuid(), FarmingAreaId = Guid.NewGuid() };
    private readonly Guid station = Guid.NewGuid();
    private Device Camera() => new()
    {
        DeviceCode = "CAM_WATER_BEND", DeviceType = "usb-camera", FarmingAreaId = kiosk.FarmingAreaId,
        EdgeState = "Approved"
    };
    private WaterBenchCameraReport Report(string result, int offset = 0) =>
        new(station, "012345abcdef", "123456abcdef", now.AddSeconds(offset), result);

    [Fact]
    public void AFailedProbeDoesNotRefreshTheLastVerifiedFrame()
    {
        var d = Camera();
        Assert.Equal("Unknown", DeviceConnectionPolicy.Status(d,now,180));
        WaterBenchCameraController.Apply(d,kiosk,Report("verified",-10),now);
        Assert.Equal("Online", DeviceConnectionPolicy.Status(d,now,180));
        var frame = d.LastSeenAt;
        Assert.Equal(now.AddSeconds(-10),frame);
        WaterBenchCameraController.Apply(d,kiosk,Report("failed",-5),now);
        Assert.Equal(frame,d.LastSeenAt);
        Assert.Equal("Error", DeviceConnectionPolicy.Status(d,now,180));
        Assert.Equal("waterbench_camera_failed", DeviceConnectionPolicy.Reason("Error","Online",d,null,now));
        Assert.Throws<AppException>(() => WaterBenchCameraController.Apply(d,kiosk,Report("verified",-6),now));
        Assert.Equal("Offline", DeviceConnectionPolicy.Status(d,now.AddSeconds(181),180));
        WaterBenchCameraController.Apply(d,kiosk,Report("verified"),now);
        Assert.Equal(now,d.LastSeenAt);
        Assert.Equal("Online", DeviceConnectionPolicy.Status(d,now,180));
        Assert.Equal("Offline", DeviceConnectionPolicy.Status(d,now.AddSeconds(181),180));
    }

    [Fact]
    public void ABoardHeartbeatAndFirstFailureAreNeverVerifiedFrames()
    {
        var d = Camera();
        d.LastSeenAt = now.AddSeconds(-20);
        Assert.Equal("Unknown", DeviceConnectionPolicy.Status(d,now,180));
        d.LastSeenAt = null;
        WaterBenchCameraController.Apply(d,kiosk,Report("failed"),now);
        Assert.Null(d.LastSeenAt);
        Assert.Equal("Error", DeviceConnectionPolicy.Status(d,now,180));
        Assert.Equal("Error", CameraConfiguration.Status(d,now));
        Assert.Throws<AppException>(() => WaterBenchCameraController.Apply(d,kiosk,Report("verified"),now));
    }

    [Fact]
    public void ScopeAndStationMustMatchTheAuthenticatedKiosk()
    {
        var r = Report("verified");
        var pair = new WaterBenchStation { Id=station, KioskId=kiosk.Id,
            MasterHardwareId=r.MasterHardwareId, SlaveHardwareId=r.SlaveHardwareId };
        Assert.True(WaterBenchCameraController.Matches(pair,kiosk.Id,r));
        Assert.False(WaterBenchCameraController.Matches(pair,Guid.NewGuid(),r));
        Assert.False(WaterBenchCameraController.Matches(pair,kiosk.Id,r with { SlaveHardwareId="abcdef012345" }));
        Assert.False(WaterBenchCameraController.Matches(pair,kiosk.Id,r with { StationId=Guid.NewGuid() }));
        pair.RevokedAt = now;
        Assert.False(WaterBenchCameraController.Matches(pair,kiosk.Id,r));
        foreach (var wrong in new Action<Device>[] {
            d => d.DeviceCode="CAM_OTHER", d => d.DeviceType="camera", d => d.EdgeState="Revoked",
            d => d.FarmingAreaId=Guid.NewGuid(), d => d.WaterBenchCameraStationId=Guid.NewGuid(),
            d => d.KioskId=Guid.NewGuid(), d => d.Status=DeviceStatus.Maintenance })
        {
            var d = Camera();
            wrong(d);
            Assert.Throws<AppException>(() => WaterBenchCameraController.Apply(d,kiosk,r,now));
            Assert.Null(d.CameraProbedAt);
        }
    }

    [Theory]
    [InlineData("online",0)]
    [InlineData("verified",6)]
    [InlineData("failed",-31)]
    public void InvalidReportsAreRejected(string result, int offset)
    {
        var d = Camera();
        Assert.Throws<AppException>(() => WaterBenchCameraController.Apply(d,kiosk,Report(result,offset),now));
        Assert.Null(d.LastSeenAt);
    }
}
