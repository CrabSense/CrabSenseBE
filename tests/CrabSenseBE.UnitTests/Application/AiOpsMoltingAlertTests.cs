using System.Linq.Expressions;
using System.Text.Json;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Ops;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Moq;

namespace CrabSenseBE.UnitTests.Application;

public sealed class AiOpsMoltingAlertTests
{
    [Fact]
    public async Task Analyze_molt_raises_alert_for_box()
    {
        var areaId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var row = new FarmingRow { FarmingAreaId = areaId, Code = "R1" };
        var box = new Box { FarmingRowId = row.Id, Code = "BOX-0084" };
        var crab = new Crab { BoxId = box.Id, Status = CrabStatus.Alive };
        var media = new MediaAsset
        {
            Category = "image",
            FileName = "rail.jpg",
            ContentType = "image/jpeg",
            StorageKey = "k1",
            IsShared = true,
            BoxId = box.Id,
            CrabId = crab.Id,
            SizeBytes = 8
        };
        var uow = new Mock<IUnitOfWork>();
        uow.SetupSingleAreaManager(userId, areaId);
        uow.Setup(x => x.MediaAssets).Returns(Repo(media));
        uow.Setup(x => x.Boxes).Returns(Repo(box));
        uow.Setup(x => x.FarmingRows).Returns(Repo(row));
        uow.Setup(x => x.AiDetections).Returns(Repo<AiDetection>());
        uow.Setup(x => x.Devices).Returns(Repo<Device>());
        uow.Setup(x => x.Crabs).Returns(Repo(crab));
        var allocation = new CrabBoxAllocation
            { BoxId = box.Id, CrabId = crab.Id, StartTime = media.CreatedAt.AddMinutes(-1) };
        uow.Setup(x => x.CrabBoxAllocations).Returns(Repo(allocation));
        uow.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        var detector = new Mock<ICrabMoltingDetectionClient>();
        detector.Setup(x => x.DetectAsync(It.IsAny<Stream>(), "rail.jpg", "image/jpeg", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CrabMoltingDetectionResult("molt", "molt", 0.9m, "v1", "/ann/1"));
        var files = new Mock<IMediaStorageService>();
        files.Setup(x => x.DownloadAsync("k1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new MemoryStream([1, 2, 3]));
        var alerts = new Mock<IAlertService>();
        alerts.Setup(x => x.RaiseOnceAsync(
            AiOpsService.MoltingIncident, "Box", box.Id.ToString("D"),
            "AI nghi cua lột tại hộp BOX-0084. Chờ quản lý xác nhận.",
            NotificationTypeCodes.CrabMolting, areaId, It.IsAny<IReadOnlyDictionary<string, string?>>(),
            It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var current = new Mock<ICurrentUserService>();
        current.SetupGet(x => x.IsAuthenticated).Returns(true);
        current.SetupGet(x => x.UserId).Returns(userId);

        var result = await new AiOpsService(uow.Object, current.Object, files.Object, detector.Object, alerts.Object)
            .AnalyzeAsync(new AiAnalyzeRequest(media.Id, null, box.Id));

        Assert.Equal("molt", result.Data!.DetectionType);
        alerts.VerifyAll();

        media.CrabId = null;
        var untagged = await Assert.ThrowsAsync<AppException>(() =>
            new AiOpsService(uow.Object, current.Object, files.Object, detector.Object, alerts.Object)
                .AnalyzeAsync(new AiAnalyzeRequest(media.Id, null, box.Id)));
        Assert.Equal(409, untagged.StatusCode);

        media.CrabId = crab.Id;
        allocation.CrabId = Guid.NewGuid();
        var wrongCrab = await Assert.ThrowsAsync<AppException>(() =>
            new AiOpsService(uow.Object, current.Object, files.Object, detector.Object, alerts.Object)
                .AnalyzeAsync(new AiAnalyzeRequest(media.Id, null, box.Id)));
        Assert.Equal(409, wrongCrab.StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Analyze_rejects_empty_box_and_normal_does_not_raise_alert(bool occupied)
    {
        var areaId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var row = new FarmingRow { FarmingAreaId = areaId, Code = "R1" };
        var box = new Box { FarmingRowId = row.Id, Code = "BOX-0087" };
        var crab = new Crab { BoxId = box.Id, Status = occupied ? CrabStatus.Alive : CrabStatus.Dead };
        var media = new MediaAsset
        {
            Category = "image",
            FileName = "rail.jpg",
            ContentType = "image/jpeg",
            StorageKey = "k1",
            IsShared = true,
            BoxId = box.Id,
            CrabId = crab.Id,
            SizeBytes = 8
        };
        var uow = new Mock<IUnitOfWork>();
        uow.SetupSingleAreaManager(userId, areaId);
        uow.Setup(x => x.MediaAssets).Returns(Repo(media));
        uow.Setup(x => x.Boxes).Returns(Repo(box));
        uow.Setup(x => x.FarmingRows).Returns(Repo(row));
        uow.Setup(x => x.AiDetections).Returns(Repo<AiDetection>());
        uow.Setup(x => x.Devices).Returns(Repo<Device>());
        uow.Setup(x => x.Crabs).Returns(Repo(crab));
        uow.Setup(x => x.CrabBoxAllocations).Returns(Repo(new CrabBoxAllocation
            { BoxId = box.Id, CrabId = crab.Id, StartTime = media.CreatedAt.AddMinutes(-1) }));
        uow.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        var detector = new Mock<ICrabMoltingDetectionClient>();
        detector.Setup(x => x.DetectAsync(It.IsAny<Stream>(), "rail.jpg", "image/jpeg", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CrabMoltingDetectionResult("normal", "normal", 0.7m, "v1", "/ann/1"));
        var files = new Mock<IMediaStorageService>();
        files.Setup(x => x.DownloadAsync("k1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new MemoryStream([1, 2, 3]));
        var alerts = new Mock<IAlertService>();
        var current = new Mock<ICurrentUserService>();
        current.SetupGet(x => x.IsAuthenticated).Returns(true);
        current.SetupGet(x => x.UserId).Returns(userId);

        var service = new AiOpsService(uow.Object, current.Object, files.Object, detector.Object, alerts.Object);
        var request = new AiAnalyzeRequest(media.Id, null, box.Id);
        if (occupied)
        {
            var result = await service.AnalyzeAsync(request);
            Assert.Equal("normal", result.Data!.DetectionType);
        }
        else
        {
            var error = await Assert.ThrowsAsync<AppException>(() => service.AnalyzeAsync(request));
            Assert.Equal(409, error.StatusCode);
        }

        detector.Verify(x => x.DetectAsync(It.IsAny<Stream>(), "rail.jpg", "image/jpeg", It.IsAny<CancellationToken>()),
            occupied ? Times.Once() : Times.Never());
        files.Verify(x => x.DownloadAsync("k1", It.IsAny<CancellationToken>()),
            occupied ? Times.Once() : Times.Never());
        alerts.Verify(
            x => x.RaiseOnceAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<string?>(), It.IsAny<Guid?>(), It.IsAny<IReadOnlyDictionary<string, string?>?>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Theory]
    [InlineData("drive-annotation", false, false, "image/jpeg")]
    [InlineData("drive-annotation", true, false, "image/jpeg")]
    [InlineData(null, false, true, "image/png")]
    public async Task Detection_image_uses_archive_or_original_if_ai_file_is_missing(
        string? annotationStorageKey, bool annotationIsShared, bool isOriginal, string contentType)
    {
        var areaId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var row = new FarmingRow { FarmingAreaId = areaId };
        var box = new Box { FarmingRowId = row.Id };
        var media = new MediaAsset
        {
            BoxId = box.Id, Category = "image", ContentType = "image/png", StorageKey = "original"
        };
        const string annotationUrl = "/api/v1/annotations/1";
        var detection = new AiDetection
        {
            FarmingAreaId = areaId,
            MediaId = media.Id,
            ResultJson = JsonSerializer.Serialize(new { annotatedImageUrl = annotationUrl, annotationStorageKey, annotationIsShared })
        };
        var uow = new Mock<IUnitOfWork>();
        uow.SetupSingleAreaManager(userId, areaId);
        uow.Setup(x => x.MediaAssets).Returns(Repo(media));
        uow.Setup(x => x.Boxes).Returns(Repo(box));
        uow.Setup(x => x.FarmingRows).Returns(Repo(row));
        uow.Setup(x => x.AiDetections).Returns(Repo(detection));
        var current = new Mock<ICurrentUserService>();
        current.SetupGet(x => x.IsAuthenticated).Returns(true);
        current.SetupGet(x => x.UserId).Returns(userId);
        var detector = new Mock<ICrabMoltingDetectionClient>();
        detector.Setup(x => x.GetAnnotationAsync(annotationUrl, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AppException("Dịch vụ ảnh annotate trả về HTTP 404.", 502));
        var files = new Mock<IMediaStorageService>();
        var expectedKey = annotationStorageKey ?? media.StorageKey;
        files.Setup(x => x.DownloadAsync(expectedKey, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new MemoryStream([1]));

        var image = await new AiOpsService(uow.Object, current.Object, files.Object, detector.Object)
            .GetDetectionImageAsync(detection.Id);
        await using var content = image.Content;

        Assert.Equal(isOriginal, image.IsOriginal);
        Assert.Equal(contentType, image.ContentType);
        Assert.Equal(1, content.ReadByte());
        files.Verify(x => x.EnsurePrivateAccessAsync(expectedKey, It.IsAny<CancellationToken>()),
            annotationIsShared ? Times.Never() : Times.Once());
        detector.Verify(x => x.GetAnnotationAsync(annotationUrl, It.IsAny<CancellationToken>()),
            isOriginal ? Times.Once() : Times.Never());
    }

    private static IRepository<T> Repo<T>(params T[] rows) where T : class
    {
        var data = rows.ToList();
        var repo = new Mock<IRepository<T>>();
        repo.Setup(x => x.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) =>
                data.FirstOrDefault(item => (Guid?)item.GetType().GetProperty("Id")?.GetValue(item) == id));
        repo.Setup(x => x.AddAsync(It.IsAny<T>(), It.IsAny<CancellationToken>()))
            .Returns((T entity, CancellationToken _) =>
            {
                data.Add(entity);
                return Task.CompletedTask;
            });
        repo.Setup(x => x.FindAsync(It.IsAny<Expression<Func<T, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Expression<Func<T, bool>> predicate, CancellationToken _) =>
                data.AsQueryable().Where(predicate).ToList());
        repo.Setup(x => x.AnyAsync(It.IsAny<Expression<Func<T, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Expression<Func<T, bool>> predicate, CancellationToken _) =>
                data.AsQueryable().Any(predicate));
        return repo.Object;
    }
}
