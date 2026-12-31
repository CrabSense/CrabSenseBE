using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using FluentAssertions;
using Moq;
using CrabSenseBE.UnitTests;

namespace CrabSenseBE.UnitTests.Application;

public class CrabImageServiceTests
{
    private readonly Mock<IUnitOfWork> _uow = new();
    private readonly Mock<IPublicImageStorage> _legacyStorage = new();
    private readonly Mock<IMediaStorageService> _storage = new();
    private readonly Mock<IRepository<Crab>> _crabs = new();
    private readonly Mock<IRepository<MediaAsset>> _media = new();
    private readonly Mock<ICurrentUserService> _currentUser = new();
    private readonly Guid _areaId = Guid.NewGuid();

    public CrabImageServiceTests()
    {
        var allocations = new Mock<IRepository<CrabBoxAllocation>>();
        allocations.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<CrabBoxAllocation, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<CrabBoxAllocation>());
        _uow.Setup(u => u.CrabBoxAllocations).Returns(allocations.Object);
        _uow.Setup(u => u.Crabs).Returns(_crabs.Object);
        _uow.Setup(u => u.MediaAssets).Returns(_media.Object);
        _uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);
        _media.Setup(r => r.AddAsync(It.IsAny<MediaAsset>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _storage.SetupGet(s => s.ProviderName).Returns("S3");
        var userId = Guid.NewGuid();
        _currentUser.SetupGet(service => service.IsAuthenticated).Returns(true);
        _currentUser.SetupGet(service => service.UserId).Returns(userId);

        var lotAreas = new Mock<IRepository<CrabLotArea>>();
        lotAreas.Setup(repo => repo.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<CrabLotArea, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new CrabLotArea { CrabLotId = Guid.Empty, FarmingAreaId = _areaId }
            });
        _uow.SetupSingleAreaStaff(userId, _areaId);

        _uow.Setup(unit => unit.CrabLotAreas)
            .Returns(lotAreas.Object);
    }

    private CrabImageService Create() =>
        new(_uow.Object, _legacyStorage.Object, _currentUser.Object, _storage.Object);

    [Fact]
    public async Task Upload_StockingPhotos_SendsAllFiveToInboundStorage()
    {
        _storage.SetupGet(s => s.ProviderName).Returns("GoogleDrive");
        var inbound = new Mock<IInboundMediaStorage>(MockBehavior.Strict);
        inbound.SetupGet(s => s.ProviderName).Returns("Local");
        inbound.Setup(s => s.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), "image/jpeg",
                "01_NhapHang/_pending", It.IsAny<CancellationToken>(), false))
            .ReturnsAsync((Stream _, string name, string _, string _, CancellationToken _, bool _) =>
                new MediaUploadResult(name, null, null, null, 3));
        var service = new CrabImageService(_uow.Object, _legacyStorage.Object,
            _currentUser.Object, _storage.Object, inbound.Object);
        var files = Enumerable.Range(1, 5).Select(index => new CrabImageFile(
            new MemoryStream(new byte[] { 0xFF, 0xD8, 0xFF }), $"crab-{index}.jpg", "image/jpeg")).ToArray();
        try
        {
            var result = await service.UploadAsync(files, null, null, null);

            result.Data!.Select(image => image.Url).Should().OnlyHaveUniqueItems()
                .And.HaveCount(5).And.OnlyContain(url => url.StartsWith("/api/media/") && url.EndsWith("/content"));
            _media.Verify(r => r.AddAsync(It.Is<MediaAsset>(a => a.Provider == "Local" &&
                !a.IsShared && a.RelatedEntityType == "crab-pending"), It.IsAny<CancellationToken>()),
                Times.Exactly(5));
            _storage.Verify(s => s.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(),
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>(), It.IsAny<bool>()),
                Times.Never);
        }
        finally
        {
            foreach (var file in files) await file.Data.DisposeAsync();
        }
    }

    [Fact]
    public async Task Upload_PendingInbound_UsesPrivateLocalStorage()
    {
        var inbound = new Mock<IInboundMediaStorage>();
        inbound.SetupGet(s => s.ProviderName).Returns("Local");
        inbound.Setup(s => s.UploadAsync(It.IsAny<Stream>(), "a.jpg", "image/jpeg",
                "01_NhapHang/_pending", It.IsAny<CancellationToken>(), false))
            .ReturnsAsync(new MediaUploadResult("CrabSense/NhapHang/_pending/a.jpg", null, null, null, 3));
        var service = new CrabImageService(_uow.Object, _legacyStorage.Object,
            _currentUser.Object, _storage.Object, inbound.Object);
        await using var stream = new MemoryStream(new byte[] { 0xFF, 0xD8, 0xFF });
        var result = await service.UploadAsync(new[] { new CrabImageFile(stream, "a.jpg", "image/jpeg") },
            null, null, null);

        result.Data![0].Url.Should().StartWith("/api/media/").And.EndWith("/content");
        _media.Verify(r => r.AddAsync(It.Is<MediaAsset>(a => a.Provider == "Local" && !a.IsShared
            && a.RelatedEntityType == "crab-pending"), It.IsAny<CancellationToken>()), Times.Once);
        _storage.Verify(s => s.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(),
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>(), It.IsAny<bool>()), Times.Never);
    }

    [Fact]
    public async Task Upload_WithoutCrab_ReturnsPrivateContentUrl()
    {
        _storage.Setup(s => s.UploadAsync(
                It.IsAny<Stream>(), "a.jpg", "image/jpeg", "NhapHang/_pending", It.IsAny<CancellationToken>(), false))
            .ReturnsAsync(new MediaUploadResult("media/crabs/a.jpg",
                "https://bucket.s3.amazonaws.com/a.jpg",
                "https://bucket.s3.amazonaws.com/a.jpg",
                "https://bucket.s3.amazonaws.com/a.jpg", 12));

        await using var stream = new MemoryStream(new byte[] { 0xFF, 0xD8, 0xFF });
        var result = await Create().UploadAsync(
            new[] { new CrabImageFile(stream, "a.jpg", "image/jpeg") },
            crabId: null, harvestVoucherId: null, uploadedBy: Guid.NewGuid());

        result.Success.Should().BeTrue();
        result.Data.Should().NotBeNull().And.HaveCount(1);
        result.Data![0].Url.Should().StartWith("/api/media/").And.EndWith("/content");
        result.Data[0].Provider.Should().Be("S3");
        _crabs.Verify(r => r.Update(It.IsAny<Crab>()), Times.Never);
        _media.Verify(r => r.AddAsync(It.Is<MediaAsset>(a => !a.IsShared && a.RelatedEntityType == "crab-pending" && a.UploadedBy == _currentUser.Object.UserId), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Upload_WithCrabId_AppendsOnlyNonHarvestPhotos(bool forHarvest)
    {
        var crabId = Guid.NewGuid();
        var crab = new Crab { Id = crabId, ImageUrlsJson = """["https://old.jpg"]""" };
        _crabs.Setup(r => r.GetByIdAsync(crabId, It.IsAny<CancellationToken>())).ReturnsAsync(crab);
        var lots = new Mock<IRepository<CrabLot>>();
        _uow.Setup(u => u.CrabLots).Returns(lots.Object);
        var folder = $"NhapHang/_pending/{crabId:D}";
        _storage.Setup(s => s.UploadAsync(
                It.IsAny<Stream>(), "b.png", "image/png", folder, It.IsAny<CancellationToken>(), false))
            .ReturnsAsync(new MediaUploadResult("k", "https://new.png", "https://new.png", "https://new.png", 4));

        await using var stream = new MemoryStream(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        var result = await Create().UploadAsync(
            new[] { new CrabImageFile(stream, "b.png", "image/png") },
            crabId, null, Guid.NewGuid(), forHarvest: forHarvest);

        result.Success.Should().BeTrue();
        var expected = forHarvest ? new[] { "https://old.jpg" } : new[] { "https://old.jpg", result.Data![0].Url };
        JsonStringList.Parse(crab.ImageUrlsJson).Should().Equal(expected);
        _crabs.Verify(r => r.Update(crab), forHarvest ? Times.Never() : Times.Once());
    }

    [Fact]
    public async Task Upload_EmptyFiles_Throws()
    {
        await Assert.ThrowsAsync<AppException>(() =>
            Create().UploadAsync(Array.Empty<CrabImageFile>(), null, null, null));
    }

    [Fact]
    public async Task Upload_UnsupportedType_Throws()
    {
        await using var stream = new MemoryStream(new byte[] { 1 });
        await Assert.ThrowsAsync<AppException>(() =>
            Create().UploadAsync(
                new[] { new CrabImageFile(stream, "note.pdf", "application/pdf") },
                null, null, null));
    }

    [Fact]
    public async Task Upload_WithHarvestVoucher_SavesUnderThuHoachWithoutChangingCrabAlbum()
    {
        var voucherId = Guid.NewGuid();
        var crabId = Guid.NewGuid();
        var voucher = new HarvestVoucher
        {
            Id = voucherId, VoucherCode = "HAR-009", FarmingAreaId = _areaId
        };
        var crab = new Crab { Id = crabId };

        var vouchers = new Mock<IRepository<HarvestVoucher>>();
        var lines = new Mock<IRepository<HarvestLine>>();
        vouchers.Setup(r => r.GetByIdAsync(voucherId, It.IsAny<CancellationToken>())).ReturnsAsync(voucher);
        lines.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<HarvestLine, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { new HarvestLine { HarvestVoucherId = voucherId, CrabId = crabId } });
        _crabs.Setup(r => r.GetByIdAsync(crabId, It.IsAny<CancellationToken>())).ReturnsAsync(crab);
        _uow.Setup(u => u.HarvestVouchers).Returns(vouchers.Object);
        _uow.Setup(u => u.HarvestLines).Returns(lines.Object);


        var expectedFolder =
            $"AREA-{_areaId:N}/ThuHoach/HAR-009";

        _storage.Setup(s => s.UploadAsync(
                It.IsAny<Stream>(),
                "h.jpg",
                "image/jpeg",
                expectedFolder,
                It.IsAny<CancellationToken>(),
                false))
            .ReturnsAsync(new MediaUploadResult(
                "k1",
                "https://v.jpg",
                "https://v.jpg",
                "https://v.jpg",
                5));


        await using var stream = new MemoryStream(new byte[] { 0xFF, 0xD8, 0xFF });
        var result = await Create().UploadAsync(
            new[] { new CrabImageFile(stream, "h.jpg", "image/jpeg") },
            crabId: null, harvestVoucherId: voucherId, uploadedBy: null);

        result.Success.Should().BeTrue();
        JsonStringList.Parse(voucher.PhotoUrlsJson).Should().Equal(result.Data![0].Url);
        JsonStringList.Parse(crab.ImageUrlsJson).Should().BeEmpty();
        vouchers.Verify(r => r.Update(voucher), Times.Once);
        _crabs.Verify(r => r.Update(crab), Times.Never);
    }

    [Fact]
    public async Task GetPhoto_DownloadsByStorageKey()
    {
        var crabId = Guid.NewGuid();
        var url = "https://bucket.s3.ap-southeast-1.amazonaws.com/media/crabs/a.jpg";
        var crab = new Crab { Id = crabId, ImageUrlsJson = $"""["{url}"]""" };
        _crabs.Setup(r => r.GetByIdAsync(crabId, It.IsAny<CancellationToken>())).ReturnsAsync(crab);
        _media.Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<MediaAsset, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new MediaAsset
                {
                    CrabId = crabId,
                    ShareLink = url,
                    StorageKey = "media/crabs/a.jpg",
                    ContentType = "image/jpeg",
                    Provider = "S3",
                    FileName = "a.jpg"
                }
            });
        _storage.Setup(s => s.DownloadAsync("media/crabs/a.jpg", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MemoryStream(new byte[] { 7, 7, 7 }));

        var photo = await Create().GetPhotoAsync(crabId, 0);

        photo.Should().NotBeNull();
        photo!.ContentType.Should().Be("image/jpeg");
        photo.FileName.Should().Be("a.jpg");
        photo.Data.Length.Should().Be(3);
    }
}
