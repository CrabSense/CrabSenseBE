using CrabSenseBE.Api.Services;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace CrabSenseBE.UnitTests.Api;

public sealed class RailAiQueueMoltingTests
{
    [Fact]
    public async Task Failed_rail_image_escalates_to_its_area_without_changing_crab()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var areaId = Guid.NewGuid();
        var rowId = Guid.NewGuid();
        var boxId = Guid.NewGuid();
        var mediaId = Guid.NewGuid();
        await using var db = new AppDbContext(options);
        db.FarmingAreas.Add(new FarmingArea { Id = areaId, Code = "A", Name = "A" });
        db.FarmingRows.Add(new FarmingRow { Id = rowId, FarmingAreaId = areaId, Code = "R", Name = "R" });
        db.Boxes.Add(new Box { Id = boxId, FarmingRowId = rowId, Code = "BOX-1" });
        db.MediaAssets.Add(new MediaAsset { Id = mediaId, BoxId = boxId, Notes = "rail-run:1" });
        await db.SaveChangesAsync();
        var alerts = new Mock<IAlertService>();
        var queue = new RailAiQueue(db, NullLogger<RailAiQueue>.Instance, alerts: alerts.Object);

        await queue.EscalateFailureAsync(mediaId, default);

        alerts.Verify(x => x.RaiseOnceAsync(RailAiQueue.AiFailedIncident,
            "MediaAsset", mediaId.ToString("D"), It.Is<string>(m => m.Contains("BOX-1")),
            NotificationTypeCodes.RailAiFailed, areaId,
            It.Is<IReadOnlyDictionary<string, string?>>(v => v["targetId"] == boxId.ToString("D")),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Molt_label_raises_alert_for_manager_desktop_and_preserves_crab_condition(bool failFirst)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var areaId = Guid.NewGuid();
        var rowId = Guid.NewGuid();
        var boxId = Guid.NewGuid();
        var crabId = Guid.NewGuid();
        var mediaId = Guid.NewGuid();
        var capturedAt = DateTime.UtcNow;
        await using (var db = new AppDbContext(options))
        {
            db.FarmingAreas.Add(new FarmingArea { Id = areaId, Code = "A15", Name = "A15" });
            db.FarmingRows.Add(new FarmingRow { Id = rowId, FarmingAreaId = areaId, Code = "R1", Name = "R1" });
            db.Boxes.Add(new Box { Id = boxId, FarmingRowId = rowId, Code = "A15-01" });
            db.Crabs.Add(new Crab { Id = crabId, BoxId = boxId, Code = "CRAB-1", Status = CrabStatus.Alive, Condition = CrabCondition.Normal, MoltingStage = "hard-shell" });
            db.CrabBoxAllocations.Add(new CrabBoxAllocation { BoxId = boxId, CrabId = crabId, StartTime = capturedAt.AddMinutes(-1) });
            db.MediaAssets.Add(new MediaAsset
            {
                Id = mediaId, Category = "image", FileName = "rail.jpg", ContentType = "image/jpeg",
                StorageKey = "k1", IsShared = true, BoxId = boxId, CrabId = crabId, SizeBytes = 8,
                CreatedAt = capturedAt, CapturedAtUtc = capturedAt
            });
            await db.SaveChangesAsync();
        }

        var detector = new Mock<ICrabMoltingDetectionClient>();
        detector.Setup(x => x.DetectAsync(It.IsAny<Stream>(), "rail.jpg", "image/jpeg", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CrabMoltingDetectionResult("molt", "molt", 0.9m, "v1", "/api/v1/annotations/1"));
        detector.Setup(x => x.GetAnnotationAsync("/api/v1/annotations/1", It.IsAny<CancellationToken>()))
            .ReturnsAsync([0xff, 0xd8, 0xff, 0xd9]);
        var files = new Mock<IMediaStorageService>();
        files.Setup(x => x.DownloadAsync("k1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new MemoryStream([1, 2, 3]));
        files.Setup(x => x.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), "image/jpeg",
                $"09_AI/NhanDienCuaLot/A15/R1/A15-01/{capturedAt:yyyy/MM/dd}", It.IsAny<CancellationToken>(), true))
            .ReturnsAsync(new MediaUploadResult("drive-annotation", null, null, null, 4));
        var alerts = new Mock<IAlertService>();
        var calls = 0;
        alerts.Setup(x => x.RaiseOnceAsync(
            RailAiQueue.MoltingIncident, "Box", boxId.ToString("D"),
            It.Is<string>(m => m.Contains("A15-01")),
            NotificationTypeCodes.CrabMolting, areaId, It.Is<IReadOnlyDictionary<string, string?>>(v => v["crabId"] == crabId.ToString()),
            It.IsAny<CancellationToken>())).Returns(() =>
            ++calls == 1 && failFirst ? Task.FromException(new IOException("offline")) : Task.CompletedTask);

        await using (var db = new AppDbContext(options))
        {
            var queue = new RailAiQueue(db, NullLogger<RailAiQueue>.Instance, detector.Object, files.Object, alerts.Object);
            Assert.False(await queue.TryQueueAsync(mediaId));
        }

        await using (var restarted = new AppDbContext(options))
        {
            var saved = await restarted.AiDetections.SingleAsync();
            Assert.Equal(failFirst, saved.RailAlertPending);
            var queue = new RailAiQueue(restarted, NullLogger<RailAiQueue>.Instance, detector.Object, files.Object, alerts.Object);
            await queue.DispatchPendingAsync(saved.Id, default);
            await queue.DispatchPendingAsync(saved.Id, default);
            Assert.False(saved.RailAlertPending);
            Assert.Equal(failFirst ? 2 : 1, calls);
        }
        alerts.VerifyAll();
        await using var check = new AppDbContext(options);
        var crab = await check.Crabs.SingleAsync();
        Assert.Equal(CrabStatus.Alive, crab.Status);
        Assert.Equal(CrabCondition.Normal, crab.Condition);
        Assert.Null(crab.MoltingStartedAt);
        var detection = await check.AiDetections.SingleAsync();
        Assert.Equal("molt", detection.DetectionType);
        using var result = System.Text.Json.JsonDocument.Parse(detection.ResultJson!);
        Assert.Equal("drive-annotation", result.RootElement.GetProperty("annotationStorageKey").GetString());
        Assert.True(result.RootElement.GetProperty("annotationIsShared").GetBoolean());
    }

    [Fact]
    public async Task Molt_label_without_crab_id_does_not_mark_an_arbitrary_crab()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var areaId = Guid.NewGuid();
        var rowId = Guid.NewGuid();
        var boxId = Guid.NewGuid();
        var crabId = Guid.NewGuid();
        var mediaId = Guid.NewGuid();
        await using (var db = new AppDbContext(options))
        {
            db.FarmingAreas.Add(new FarmingArea { Id = areaId, Code = "A15", Name = "A15" });
            db.FarmingRows.Add(new FarmingRow { Id = rowId, FarmingAreaId = areaId, Code = "R1", Name = "R1" });
            db.Boxes.Add(new Box { Id = boxId, FarmingRowId = rowId, Code = "A15-01" });
            db.Crabs.Add(new Crab
            {
                Id = crabId,
                BoxId = boxId,
                Code = "CRAB-1",
                Status = CrabStatus.Alive,
                Condition = CrabCondition.Normal,
                MoltingStage = "hard-shell"
            });
            db.MediaAssets.Add(new MediaAsset
            {
                Id = mediaId,
                Category = "image",
                FileName = "rail.jpg",
                ContentType = "image/jpeg",
                StorageKey = "k1",
                IsShared = true,
                BoxId = boxId,
                SizeBytes = 8
            });
            await db.SaveChangesAsync();
        }

        var detector = new Mock<ICrabMoltingDetectionClient>();
        detector.Setup(x => x.DetectAsync(
                It.IsAny<Stream>(),
                "rail.jpg",
                "image/jpeg",
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CrabMoltingDetectionResult(
                "molt",
                "molt",
                0.9m,
                "v1",
                "/api/v1/annotations/1"));
        var files = new Mock<IMediaStorageService>();
        files.Setup(x => x.DownloadAsync("k1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new MemoryStream([1, 2, 3]));
        var alerts = new Mock<IAlertService>();
        alerts.Setup(x => x.RaiseOnceAsync(
            RailAiQueue.MoltingIncident,
            "Box",
            boxId.ToString("D"),
            It.Is<string>(message => message.Contains("A15-01")),
            NotificationTypeCodes.CrabMolting,
            areaId,
            It.IsAny<IReadOnlyDictionary<string, string?>>(),
            It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        await using (var db = new AppDbContext(options))
        {
            var queue = new RailAiQueue(
                db,
                NullLogger<RailAiQueue>.Instance,
                detector.Object,
                files.Object,
                alerts.Object);
            Assert.False(await queue.TryQueueAsync(mediaId));
        }

        alerts.VerifyNoOtherCalls();
        await using var check = new AppDbContext(options);
        var crab = await check.Crabs.SingleAsync();
        Assert.Equal(CrabStatus.Alive, crab.Status);
        Assert.Equal(CrabCondition.Normal, crab.Condition);
        var failed = await check.AiDetections.SingleAsync();
        Assert.Equal("failed", failed.Status);
        using var failure = System.Text.Json.JsonDocument.Parse(failed.ResultJson!);
        Assert.Contains("Không xác định", failure.RootElement.GetProperty("error").GetString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Empty_box_skips_detector_and_normal_label_does_not_raise_alert(bool occupied)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var areaId = Guid.NewGuid();
        var rowId = Guid.NewGuid();
        var boxId = Guid.NewGuid();
        var mediaId = Guid.NewGuid();
        await using (var db = new AppDbContext(options))
        {
            db.FarmingAreas.Add(new FarmingArea { Id = areaId, Code = "A", Name = "A" });
            db.FarmingRows.Add(new FarmingRow { Id = rowId, FarmingAreaId = areaId, Code = "R", Name = "R" });
            db.Boxes.Add(new Box { Id = boxId, FarmingRowId = rowId, Code = "B-1" });
            Guid? crabId = null;
            if (occupied)
            {
                crabId = Guid.NewGuid();
                db.Crabs.Add(new Crab { Id = crabId.Value, BoxId = boxId, Code = "CRAB-1", Status = CrabStatus.Alive });
                db.CrabBoxAllocations.Add(new CrabBoxAllocation { CrabId = crabId.Value, BoxId = boxId, StartTime = DateTime.UtcNow.AddMinutes(-1) });
            }
            db.MediaAssets.Add(new MediaAsset
            {
                Id = mediaId, Category = "image", FileName = "a.jpg", ContentType = "image/jpeg",
                StorageKey = "k", IsShared = true, BoxId = boxId, CrabId = crabId,
                CapturedAtUtc = DateTime.UtcNow, SizeBytes = 4
            });
            await db.SaveChangesAsync();
        }
        var detector = new Mock<ICrabMoltingDetectionClient>();
        detector.Setup(x => x.DetectAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CrabMoltingDetectionResult("normal", "normal", 0.8m, "v1", "/api/v1/annotations/2"));
        var files = new Mock<IMediaStorageService>();
        files.Setup(x => x.DownloadAsync("k", It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new MemoryStream([1]));
        var alerts = new Mock<IAlertService>(MockBehavior.Strict);

        await using var live = new AppDbContext(options);
        await new RailAiQueue(live, NullLogger<RailAiQueue>.Instance, detector.Object, files.Object, alerts.Object)
            .TryQueueAsync(mediaId);

        detector.Verify(x => x.DetectAsync(It.IsAny<Stream>(), "a.jpg", "image/jpeg", It.IsAny<CancellationToken>()),
            occupied ? Times.Once() : Times.Never());
        files.Verify(x => x.DownloadAsync("k", It.IsAny<CancellationToken>()),
            occupied ? Times.Once() : Times.Never());
        Assert.Equal(1, await live.AiDetections.CountAsync());
        Assert.Equal(occupied ? "completed" : "failed", (await live.AiDetections.SingleAsync()).Status);
        Assert.True(await live.MediaAssets.AnyAsync(media => media.Id == mediaId));
        alerts.Verify(x => x.RaiseOnceAsync(
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
            It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<IReadOnlyDictionary<string, string?>>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }
}
