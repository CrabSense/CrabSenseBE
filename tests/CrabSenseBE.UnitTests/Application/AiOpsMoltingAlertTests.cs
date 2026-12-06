using System.Linq.Expressions;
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
        var media = new MediaAsset
        {
            Category = "image",
            FileName = "rail.jpg",
            ContentType = "image/jpeg",
            StorageKey = "k1",
            IsShared = true,
            BoxId = box.Id,
            SizeBytes = 8
        };
        var uow = new Mock<IUnitOfWork>();
        uow.SetupSingleAreaManager(userId, areaId);
        uow.Setup(x => x.MediaAssets).Returns(Repo(media));
        uow.Setup(x => x.Boxes).Returns(Repo(box));
        uow.Setup(x => x.FarmingRows).Returns(Repo(row));
        uow.Setup(x => x.AiDetections).Returns(Repo<AiDetection>());
        uow.Setup(x => x.Devices).Returns(Repo<Device>());
        uow.Setup(x => x.Crabs).Returns(Repo<Crab>());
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
            "AI nhận diện cua lột tại hộp BOX-0084.",
            NotificationTypeCodes.CrabMolting, areaId, It.IsAny<IReadOnlyDictionary<string, string?>>(),
            It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var current = new Mock<ICurrentUserService>();
        current.SetupGet(x => x.IsAuthenticated).Returns(true);
        current.SetupGet(x => x.UserId).Returns(userId);

        var result = await new AiOpsService(uow.Object, current.Object, files.Object, detector.Object, alerts.Object)
            .AnalyzeAsync(new AiAnalyzeRequest(media.Id, null, box.Id));

        Assert.Equal("molt", result.Data!.DetectionType);
        alerts.VerifyAll();
    }

    [Fact]
    public async Task Analyze_normal_does_not_raise_alert()
    {
        var areaId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var row = new FarmingRow { FarmingAreaId = areaId, Code = "R1" };
        var box = new Box { FarmingRowId = row.Id, Code = "BOX-0087" };
        var media = new MediaAsset
        {
            Category = "image",
            FileName = "rail.jpg",
            ContentType = "image/jpeg",
            StorageKey = "k1",
            IsShared = true,
            BoxId = box.Id,
            SizeBytes = 8
        };
        var uow = new Mock<IUnitOfWork>();
        uow.SetupSingleAreaManager(userId, areaId);
        uow.Setup(x => x.MediaAssets).Returns(Repo(media));
        uow.Setup(x => x.Boxes).Returns(Repo(box));
        uow.Setup(x => x.FarmingRows).Returns(Repo(row));
        uow.Setup(x => x.AiDetections).Returns(Repo<AiDetection>());
        uow.Setup(x => x.Devices).Returns(Repo<Device>());
        uow.Setup(x => x.Crabs).Returns(Repo<Crab>());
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

        await new AiOpsService(uow.Object, current.Object, files.Object, detector.Object, alerts.Object)
            .AnalyzeAsync(new AiAnalyzeRequest(media.Id, null, box.Id));

        alerts.Verify(
            x => x.RaiseOnceAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<string?>(), It.IsAny<Guid?>(), It.IsAny<IReadOnlyDictionary<string, string?>?>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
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
        return repo.Object;
    }
}
