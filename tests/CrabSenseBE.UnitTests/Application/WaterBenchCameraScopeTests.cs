using CrabSenseBE.Api.Controllers;
using CrabSenseBE.Domain.Entities;
using Xunit;

namespace CrabSenseBE.UnitTests.Application;

public class WaterBenchCameraScopeTests
{
    [Fact]
    public void CalibrationImagesRespectAreaCameraAndPrivateMediaOwnership()
    {
        var area = Guid.NewGuid();
        var usb = new Device { Id = Guid.NewGuid(), DeviceType = "usb-camera", FarmingAreaId = area };
        var other = new Device { Id = Guid.NewGuid(), DeviceType = "camera", FarmingAreaId = area };
        var outside = new Device { Id = Guid.NewGuid(), DeviceType = "usb-camera", FarmingAreaId = Guid.NewGuid() };
        var cameras = WaterBenchAdminMediaController.EligibleCameras(new[] { usb, other, outside }.AsQueryable(), area);
        static MediaAsset Image(Device device) => new()
        {
            DeviceId = device.Id, RelatedEntityId = device.Id, RelatedEntityType = "device",
            ContentType = "image/jpeg", SizeBytes = 512
        };
        var valid = Image(usb);
        var shared = Image(usb);
        shared.IsShared = true;
        var box = Image(usb);
        box.BoxId = Guid.NewGuid();
        var wrongOwner = Image(usb);
        wrongOwner.RelatedEntityId = other.Id;
        var evidence = Image(usb);
        evidence.Notes = "water-bench:sample";
        var media = new[] { valid, shared, box, wrongOwner, evidence, Image(other), Image(outside) }.AsQueryable();

        IQueryable<MediaAsset> Query(Guid? id) => WaterBenchAdminMediaController.CalibrationImages(media, cameras, id);
        Assert.Same(valid, Assert.Single(Query(usb.Id)));
        Assert.Empty(Query(outside.Id));
        Assert.Equal(2, Query(null).Count());
    }

    [Theory]
    [InlineData("camera")]
    [InlineData("usb-camera")]
    public void MediaPickerOnlyIncludesCamerasAssignedToRequestedArea(string type)
    {
        var area = Guid.NewGuid();
        var camera = new Device { DeviceType = type, FarmingAreaId = area };
        var devices = new[]
        {
            camera,
            new Device { DeviceType = type, FarmingAreaId = Guid.NewGuid() },
            new Device { DeviceType = type },
            new Device { DeviceType = "esp32", FarmingAreaId = area },
            new Device { DeviceType = "camera-controller", FarmingAreaId = area }
        };

        var eligible = WaterBenchAdminMediaController.EligibleCameras(devices.AsQueryable(), area);
        Assert.Same(camera, Assert.Single(eligible));
    }
}
