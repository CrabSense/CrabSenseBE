using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using FluentAssertions;
using Moq;

namespace CrabSenseBE.UnitTests.Application;

public class FarmLotServiceTests
{
    private readonly Mock<IUnitOfWork> _uow = new();
    private readonly Mock<IPublicImageStorage> _images = new();
    private FarmLotService Create() => new(_uow.Object, _images.Object, currentUser: null);


public FarmLotServiceTests()
{
    _uow.Setup(x => x.CrabLotAreaInspections)
            .Returns(AuthorizationFixtureExtensions.AuthorizationRepository(() => Array.Empty<CrabLotAreaInspection>()).Object);
    _uow.SetupSerializableExecution<
        ApiResponse<CrabLotDto>>();

    _uow.SetupSerializableExecution<
        ApiResponse<IEnumerable<CrabLotDto>>>();

    _uow.SetupSerializableExecution<
        ApiResponse>();

    var inspectionAssignments =
        AuthorizationFixtureExtensions.AuthorizationRepository(
            () => Array.Empty<CrabLotInspectionAssignment>());

    _uow.Setup(
            unit => unit.CrabLotInspectionAssignments)
        .Returns(inspectionAssignments.Object);

    var stockingAssignments =
        AuthorizationFixtureExtensions.AuthorizationRepository(
            () => Array.Empty<CrabLotStockingAssignment>());

    _uow.Setup(
            unit => unit.CrabLotStockingAssignments)
        .Returns(stockingAssignments.Object);
}



    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public async Task SoftDeleteLot_RequiresReason(string? reason)
    {
        var action = () => Create().SoftDeleteLotAsync(Guid.NewGuid(), reason!);
        (await action.Should().ThrowAsync<AppException>()).Which.StatusCode.Should().Be(400);
        _uow.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(-1, 400)]
    [InlineData(999999999999, 400)]
    public async Task UpdateRejectsNegativeCostOrCalculatedOverflow(long cost, int expected)
    {
        var lot = new CrabLot { Id = Guid.NewGuid(), Name = "A", LotCode = "L1", TotalWeightKg = 2, Quantity = 5 };
        _uow.Setup(x => x.CrabLots).Returns(AuthorizationFixtureExtensions.AuthorizationRepository(() => new[] { lot }).Object);
        _uow.Setup(x => x.CrabLotAreas).Returns(RepoWithAll<CrabLotArea>().Object);
        _uow.Setup(x => x.Crabs).Returns(RepoWithAll<Crab>().Object);
        var update = () => Create().UpdateLotAsync(lot.Id, new UpdateCrabLotRequest(UnitPriceVndPerKg: cost));
        (await update.Should().ThrowAsync<AppException>()).Which.StatusCode.Should().Be(expected);
        _uow.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("Không hợp lệ", null)]
    [InlineData("Khác", " ")]
    public async Task CreateLot_RejectsInvalidTransportation(string method, string? other)
    {
        var request = new CreateCrabLotRequest(Name: "Lô", SupplierName: "Nhà cung cấp",
            Quantity: 5, TotalWeightKg: 1m, TransportationMethod: method,
            OtherTransportationMethod: other);
        var action = () => Create().CreateLotAsync(request);
        (await action.Should().ThrowAsync<AppException>()).Which.StatusCode.Should().Be(400);
        _uow.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("5.001", null, null)]
    [InlineData("1", "1000.01", null)]
    [InlineData("1", null, "1000.01")]
    public async Task CreateLot_RejectsWeightAboveOneKilogramPerCrab(string total, string? min, string? max)
    {
        var request = new CreateCrabLotRequest(Name: "Lô kiểm tra", SupplierName: "Nhà cung cấp", Quantity: 5,
            TotalWeightKg: decimal.Parse(total, System.Globalization.CultureInfo.InvariantCulture),
            WeightMinGram: min is null ? null : decimal.Parse(min, System.Globalization.CultureInfo.InvariantCulture),
            WeightMaxGram: max is null ? null : decimal.Parse(max, System.Globalization.CultureInfo.InvariantCulture));
        var action = () => Create().CreateLotAsync(request);
        (await action.Should().ThrowAsync<AppException>()).Which.StatusCode.Should().Be(400);
        _uow.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("12.5004", null, null)]
    [InlineData("12.5", "150.123", null)]
    [InlineData("12.5", null, "200.001")]
    public async Task CreateLot_RejectsExcessWeightPrecision(string total, string? min, string? max)
    {
        var request = new CreateCrabLotRequest(
            Name: "Lô kiểm tra", SupplierName: "Nhà cung cấp", Quantity: 100,
            TotalWeightKg: decimal.Parse(total, System.Globalization.CultureInfo.InvariantCulture),
            WeightMinGram: min is null ? null : decimal.Parse(min, System.Globalization.CultureInfo.InvariantCulture),
            WeightMaxGram: max is null ? null : decimal.Parse(max, System.Globalization.CultureInfo.InvariantCulture));
        var action = () => Create().CreateLotAsync(request);
        (await action.Should().ThrowAsync<AppException>()).Which.StatusCode.Should().Be(400);
        _uow.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CreateLot_StoresDeclaredQuantity_AndComputesAvgAndCost()
    {
        var lotRepo = new Mock<IRepository<CrabLot>>();
        lotRepo.Setup(r => r.AnyAsync(It.IsAny<System.Linq.Expressions.Expression<Func<CrabLot, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        lotRepo.Setup(r => r.AddAsync(It.IsAny<CrabLot>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        lotRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<CrabLot>());

        var crabRepo = new Mock<IRepository<Crab>>();
        crabRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Crab>());

        _uow.Setup(u => u.CrabLots).Returns(lotRepo.Object);
        _uow.Setup(u => u.Crabs).Returns(crabRepo.Object);
        _uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        var result = await Create().CreateLotAsync(new CreateCrabLotRequest(
            Name: "Lô cua tháng 9",
            ImportDate: new DateTime(
                2026, 12, 1, 8, 30, 0,
                DateTimeKind.Unspecified),
            Quantity: 100,
            LotCode: "LOT-20260905-001",
            SupplierName: "Nhà cung cấp A",
            TotalWeightKg: 12.500m,
            TransportationMethod: "Khác",
            OtherTransportationMethod: "  Xe tải  ",
            Notes: "  Ghi chú  ",
            UnitPriceVndPerKg: 180000,
            ShippingCostVnd: 100000,
            Condition: "medium",
            DeadOnArrival: 5,
            OtherCostVnd: 0));

        result.Success.Should().BeTrue();
        result.Data!.LotCode.Should().Be($"LOT-{DateTime.UtcNow:yyyyMMdd}-001");
        result.Data.Name.Should().Be("Lô cua tháng 9");
        result.Data.Quantity.Should().Be(100);
        result.Data.PlacedCount.Should().Be(0);
        result.Data.Status.Should().Be(CrabLotStatuses.Pending);
        result.Data.WorkflowStatus.Should().Be(CrabLotStatuses.Pending);
        result.Data.StockedAt.Should().BeNull();
        result.Data.ClosedAt.Should().BeNull();

        lotRepo.Verify(
            repo => repo.AddAsync(
                It.Is<CrabLot>(lot =>
                    lot.Status == CrabLotStatuses.Pending
                    && lot.StockedAt == null
                    && lot.ClosedAt == null),
                It.IsAny<CancellationToken>()),
            Times.Once);
        result.Data.AverageWeightGram.Should().Be(125m);
        result.Data.CrabCostVnd.Should().Be(2_250_000m);
        result.Data.TotalCostVnd.Should().Be(2_350_000m);
        result.Data.TotalWeightKg.Should().Be(12.500m);

        result.Data.TransportationMethod.Should().Be("Khác");
        result.Data.OtherTransportationMethod.Should().Be("Xe tải");
        result.Data.Notes.Should().Be("Ghi chú");
        result.Data.Condition.Should().Be("Average");

        result.Data.DeadOnArrival.Should().Be(5);

        result.Data.ImportDate.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));

        result.Data.ImportDate.Kind.Should()
            .Be(DateTimeKind.Utc);

        result.Data.IsPartialScope.Should().BeFalse();

        result.Data.ImageUrls.Should().BeEmpty();

        crabRepo.Verify(
            repo => repo.GetAllAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);

        var invalidCreate = () => Create().CreateLotAsync(
            new CreateCrabLotRequest(
                Name: "Invalid stocking timestamp",
                Quantity: 10,
                SupplierName: "Supplier A",
                TotalWeightKg: 2m,
                LotCode: "LOT-INVALID-STOCKED-AT",
                StockedAt: DateTime.UtcNow));

        var error = await invalidCreate.Should()
            .ThrowAsync<AppException>();

        error.Which.StatusCode.Should().Be(400);

        lotRepo.Verify(
            repo => repo.AddAsync(
                It.IsAny<CrabLot>(),
                It.IsAny<CancellationToken>()),
            Times.Once);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task GetLots_KeepsDeclaredQuantity_AndCountsPlacedCrabs()
    {
        var lotId = Guid.NewGuid();
        var lotRepo = new Mock<IRepository<CrabLot>>();
        lotRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new CrabLot
                {
                    Id = lotId,
                    LotCode = "L1",
                    Name = "Lô 1",
                    ImportDate = DateTime.UtcNow,
                    Quantity = 100
                }
            });

        var registeredCrabs = new[]
{
    new Crab
    {
        CrabLotId = lotId,
        WeightGram = 100
    },
    new Crab
    {
        CrabLotId = lotId,
        WeightGram = 200
    },
    new Crab
    {
        CrabLotId = lotId,
        WeightGram = null
    }
};

var crabRepo = RepoWithAll(registeredCrabs);

        _uow.Setup(u => u.CrabLots).Returns(lotRepo.Object);
        _uow.Setup(u => u.Crabs).Returns(crabRepo.Object);

        var result = await Create().GetLotsAsync();
        var lot = result.Data!.Single();
        lot.Quantity.Should().Be(100);
        lot.PlacedCount.Should().Be(3);
        lot.Status.Should().Be(CrabLotStatuses.Pending);
        lot.WorkflowStatus.Should().Be(CrabLotStatuses.Pending);

        lotRepo.Setup(
                repo => repo.GetAllAsync(
                    It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new CrabLot
                {
                    Id = lotId,
                    LotCode = "L1",
                    Name = "Full registration",
                    ImportDate = DateTime.UtcNow,
                    Quantity = 3,
                    Status = CrabLotStatuses.Allocating
                }
            });

        var fullyRegistered = (await Create().GetLotsAsync())
            .Data!.Single();

        fullyRegistered.Quantity.Should().Be(3);
        fullyRegistered.PlacedCount.Should().Be(3);

        fullyRegistered.Status.Should()
            .Be(CrabLotStatuses.Allocating);

        fullyRegistered.WorkflowStatus.Should()
            .Be(CrabLotStatuses.Allocating);
    }

    [Fact]
    public async Task GetLots_CancelledStaysCancelled()
    {
        var lotId = Guid.NewGuid();
        var lotRepo = new Mock<IRepository<CrabLot>>();
        lotRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new CrabLot
                {
                    Id = lotId,
                    LotCode = "L2",
                    Name = "Lô hủy",
                    Quantity = 50,
                    Status = "Cancelled"
                }
            });
        var crabRepo = RepoWithAll<Crab>();
        _uow.Setup(u => u.CrabLots).Returns(lotRepo.Object);
        _uow.Setup(u => u.Crabs).Returns(crabRepo.Object);

        var lot = (await Create().GetLotsAsync()).Data!.Single();
        lot.Status.Should().Be("Cancelled");
    }

    [Fact]
public async Task CreateLot_DuplicateCode_ThrowsConflict()
{
    var lotRepo = new Mock<IRepository<CrabLot>>();

    lotRepo.Setup(repo => repo.AnyAsync(
            It.IsAny<
                System.Linq.Expressions.Expression<
                    Func<CrabLot, bool>>>(),
            It.IsAny<CancellationToken>()))
        .ReturnsAsync(true);

    _uow.Setup(unit => unit.CrabLots)
        .Returns(lotRepo.Object);

    var exception = await Assert.ThrowsAsync<AppException>(
        () => Create().CreateLotAsync(
            new CreateCrabLotRequest(
                Name: "Duplicate crab lot",
                Quantity: 10,
                SupplierName: "Supplier A",
                TotalWeightKg: 2m,
                LotCode: "LOT-001")));

    exception.StatusCode.Should().Be(409);

    lotRepo.Verify(
        repo => repo.AddAsync(
            It.IsAny<CrabLot>(),
            It.IsAny<CancellationToken>()),
        Times.Never);

    _uow.Verify(
        unit => unit.SaveChangesAsync(
            It.IsAny<CancellationToken>()),
        Times.Never);
}

    [Fact]
    public async Task UploadImages_StoresDriveUrlOnLot()
    {
        var lotId = Guid.NewGuid();
        var lot = new CrabLot { Id = lotId, LotCode = "L1", Name = "Lô", ImageUrlsJson = "[]" };
        var lots = new Mock<IRepository<CrabLot>>();
        lots.Setup(r => r.GetByIdAsync(lotId, It.IsAny<CancellationToken>())).ReturnsAsync(lot);
        lots.Setup(r => r.Update(It.IsAny<CrabLot>()));
        var media = new Mock<IRepository<MediaAsset>>();
        media.Setup(r => r.AddAsync(It.IsAny<MediaAsset>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var crabs = new Mock<IRepository<Crab>>();
        crabs.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<Crab>());
        _uow.Setup(u => u.CrabLots).Returns(lots.Object);
        _uow.Setup(u => u.MediaAssets).Returns(media.Object);
        _uow.Setup(u => u.Crabs).Returns(crabs.Object);
        _uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);
        _images.SetupGet(s => s.ProviderName).Returns("GoogleDrive");
        _images.Setup(s => s.UploadAsync(
                It.IsAny<Stream>(), "a.jpg", "image/jpeg", "NhapHang/L1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MediaUploadResult(
                "drive-file",
                "https://drive.google.com/file/d/drive-file/view",
                "https://drive.google.com/uc?export=view&id=drive-file",
                "https://drive.google.com/uc?export=view&id=drive-file",
                12));

        using var bitmap = new SkiaSharp.SKBitmap(1, 1);
        using var encoded = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 90);
        await using var stream = new MemoryStream(encoded.ToArray());
        var result = await Create().UploadImagesAsync(
            lotId,
            new[] { new CrabImageFile(stream, "a.jpg", "image/jpeg") },
            Guid.NewGuid());

        result.Success.Should().BeTrue();
        result.Data.Should().HaveCount(1);
        lot.ConcurrencyVersion.Should().Be(1u);

        _uow.Verify(
            unit => unit.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Once);
        JsonStringList.Parse(lot.ImageUrlsJson).Should().ContainSingle()
            .Which.Should().Contain("drive-file");
    }

    [Fact]
    public async Task UpdateLot_CannotRemoveAreaWithCrab_AndDoesNotMutateLot()
    {
        var lotId = Guid.NewGuid();
        var areaA = Guid.NewGuid();
        var areaB = Guid.NewGuid();
        var rowB = Guid.NewGuid();
        var boxB = Guid.NewGuid();
        var lot = new CrabLot
        {
            Id = lotId,
            LotCode = "LOT-AB",
            Name = "Tên cũ",
            Quantity = 10
        };
        var lotRepo = new Mock<IRepository<CrabLot>>();
        lotRepo.Setup(repo => repo.GetByIdAsync(lotId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(lot);
        var links = new List<CrabLotArea>
        {
            new() { CrabLotId = lotId, FarmingAreaId = areaA },
            new() { CrabLotId = lotId, FarmingAreaId = areaB }
        };
        var linkRepo = new Mock<IRepository<CrabLotArea>>();
        linkRepo.Setup(repo => repo.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => links.ToList());
        var crab = new Crab
        {
            Id = Guid.NewGuid(),
            CrabLotId = lotId,
            BoxId = boxB,
            Code = "CRAB-B"
        };
        var crabRepo = new Mock<IRepository<Crab>>();
        crabRepo.Setup(repo => repo.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<Crab, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { crab });
        _uow.Setup(unit => unit.CrabLots).Returns(lotRepo.Object);
        _uow.Setup(unit => unit.CrabLotAreas).Returns(linkRepo.Object);
        _uow.Setup(unit => unit.FarmingRows).Returns(RepoWithAll(
            new FarmingRow { Id = rowB, FarmingAreaId = areaB }).Object);
        _uow.Setup(unit => unit.Boxes).Returns(RepoWithAll(
            new Box { Id = boxB, FarmingRowId = rowB, Code = "BOX-B" }).Object);
        _uow.Setup(unit => unit.Crabs).Returns(crabRepo.Object);
        _uow.Setup(unit => unit.CrabBoxAllocations).Returns(RepoWithAll<CrabBoxAllocation>().Object);
        _uow.Setup(unit => unit.MoltingRecords).Returns(RepoWithAll<MoltingRecord>().Object);
        _uow.Setup(unit => unit.CrabMortalityRecords).Returns(RepoWithAll<CrabMortalityRecord>().Object);
        _uow.Setup(unit => unit.HarvestLines).Returns(RepoWithAll<HarvestLine>().Object);

        var act = () => Create().UpdateLotAsync(lotId, new UpdateCrabLotRequest(
            Name: "Tên không được lưu",
            FarmingAreaIds: new[] { areaA }));

        var error = await act.Should().ThrowAsync<AppException>();
        error.Which.StatusCode.Should().Be(409);
        lot.Name.Should().Be("Tên cũ");
        links.Should().HaveCount(2);
        _uow.Verify(unit => unit.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task UpdateLot_QuantityCannotBeLowerThanRegisteredPlusDeadOnArrival()
    {
        var lotId = Guid.NewGuid();
        var lot = new CrabLot
        {
            Id = lotId, LotCode = "LOT-Q", Name = "Lô", Quantity = 12, DeadOnArrival = 2
        };
        var lots = new Mock<IRepository<CrabLot>>();
        lots.Setup(repo => repo.GetByIdAsync(lotId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(lot);
        var crabs = new Mock<IRepository<Crab>>();
        crabs.Setup(repo => repo.CountAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<Crab, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(8);
        _uow.Setup(unit => unit.CrabLots).Returns(lots.Object);
        _uow.Setup(unit => unit.CrabLotAreas).Returns(RepoWithAll<CrabLotArea>().Object);
        _uow.Setup(unit => unit.Crabs).Returns(crabs.Object);

        var act = () => Create().UpdateLotAsync(
            lotId, new UpdateCrabLotRequest(Quantity: 9));

        var error = await act.Should().ThrowAsync<AppException>();
        error.Which.StatusCode.Should().Be(409);
        _uow.Verify(unit => unit.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetLots_ClosedAtReturnsClosedLifecycleStatus()
    {
        var lotId = Guid.NewGuid();
        _uow.Setup(unit => unit.CrabLots).Returns(RepoWithAll(new CrabLot
        {
            Id = lotId, LotCode = "LOT-CLOSED", Name = "Closed",
            Quantity = 10, ClosedAt = DateTime.UtcNow, Status = "Completed"
        }).Object);
        _uow.Setup(unit => unit.CrabLotAreas).Returns(RepoWithAll<CrabLotArea>().Object);
        _uow.Setup(unit => unit.Crabs).Returns(RepoWithAll<Crab>().Object);

        var lot = (await Create().GetLotsAsync()).Data!.Single();

        lot.Status.Should().Be("Closed");
        lot.WorkflowStatus.Should().Be(CrabLotStatuses.Completed);
        lot.ClosedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task UpdateLot_ImportDateCannotBeChanged()
    {
        var lot = new CrabLot
        {
            Id = Guid.NewGuid(), LotCode = "LOT-DATE", Name = "Lô",
            Quantity = 10, Status = CrabLotStatuses.Pending,
            ImportDate = new DateTime(2026, 12, 1, 8, 30, 0, DateTimeKind.Utc)
        };
        var lots = new Mock<IRepository<CrabLot>>();
        lots.Setup(repo => repo.GetByIdAsync(lot.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(lot);
        _uow.Setup(unit => unit.CrabLots).Returns(lots.Object);
        _uow.Setup(unit => unit.CrabLotAreas).Returns(RepoWithAll<CrabLotArea>().Object);
        _uow.Setup(unit => unit.CrabLotInspectionAssignments)
            .Returns(RepoWithAll<CrabLotInspectionAssignment>().Object);
        _uow.Setup(unit => unit.Crabs).Returns(RepoWithAll<Crab>().Object);

        var act = () => Create().UpdateLotAsync(lot.Id,
            new UpdateCrabLotRequest(ImportDate: lot.ImportDate.AddHours(1)));
        var error = await act.Should().ThrowAsync<AppException>();
        error.Which.StatusCode.Should().Be(409);
        lot.ImportDate.Should().Be(new DateTime(2026, 12, 1, 8, 30, 0, DateTimeKind.Utc));
        _uow.Verify(unit => unit.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
public async Task UpdateLot_WorkflowFieldsCannotBeChangedDirectly()
{
    var lot = new CrabLot
    {
        Id = Guid.NewGuid(),
        LotCode = "LOT-WORKFLOW",
        Name = "Original name",
        Quantity = 10,
        Status = CrabLotStatuses.Pending,
        StockedAt = null
    };

    var lots = new Mock<IRepository<CrabLot>>();

    lots.Setup(repo => repo.GetByIdAsync(
            lot.Id,
            It.IsAny<CancellationToken>()))
        .ReturnsAsync(lot);

    _uow.Setup(unit => unit.CrabLots)
        .Returns(lots.Object);

    _uow.Setup(unit => unit.CrabLotAreas)
        .Returns(RepoWithAll<CrabLotArea>().Object);

    var service = Create();

    var invalidStatus = () => service.UpdateLotAsync(
        lot.Id,
        new UpdateCrabLotRequest(
            Name: "Unauthorized change",
            Status: "InvalidStatus"));

    var invalidStatusError = await invalidStatus
        .Should().ThrowAsync<AppException>();

    invalidStatusError.Which.StatusCode.Should().Be(400);

    var statusBypass = () => service.UpdateLotAsync(
        lot.Id,
        new UpdateCrabLotRequest(
            Name: "Unauthorized change",
            Status: CrabLotStatuses.Allocating));

    var statusError = await statusBypass
        .Should().ThrowAsync<AppException>();

    statusError.Which.StatusCode.Should().Be(409);

    var timestampBypass = () => service.UpdateLotAsync(
        lot.Id,
        new UpdateCrabLotRequest(
            Name: "Unauthorized change",
            StockedAt: DateTime.UtcNow));

    var timestampError = await timestampBypass
        .Should().ThrowAsync<AppException>();

    timestampError.Which.StatusCode.Should().Be(409);

    lot.Name.Should().Be("Original name");
    lot.Status.Should().Be(CrabLotStatuses.Pending);
    lot.StockedAt.Should().BeNull();
    lot.ConcurrencyVersion.Should().Be(0u);

    lots.Verify(
        repo => repo.Update(It.IsAny<CrabLot>()),
        Times.Never);

    _uow.Verify(
        unit => unit.SaveChangesAsync(
            It.IsAny<CancellationToken>()),
        Times.Never);
}


private static Mock<IRepository<T>> RepoWithAll<T>(
    params T[] items)
    where T : BaseEntity
{
    var repository = new Mock<IRepository<T>>();

    repository
        .Setup(repo => repo.GetAllAsync(
            It.IsAny<CancellationToken>()))
        .ReturnsAsync(items);

    repository
        .Setup(repo => repo.CountAsync(
            It.IsAny<
                System.Linq.Expressions.Expression<Func<T, bool>>>(),
            It.IsAny<CancellationToken>()))
        .ReturnsAsync((
            System.Linq.Expressions.Expression<Func<T, bool>> predicate,
            CancellationToken _) =>
                items.Count(predicate.Compile()));

    return repository;
}


    [Fact]
public async Task CreateLot_InvalidInboundData_IsRejectedWithoutPersistence()
{
    var lotRepo = new Mock<IRepository<CrabLot>>();

    lotRepo.Setup(repo => repo.AnyAsync(
            It.IsAny<
                System.Linq.Expressions.Expression<
                    Func<CrabLot, bool>>>(),
            It.IsAny<CancellationToken>()))
        .ReturnsAsync(false);

    _uow.Setup(unit => unit.CrabLots)
        .Returns(lotRepo.Object);

    var service = Create();

    var validRequest = new CreateCrabLotRequest(
        Name: "Inbound validation lot",
        Quantity: 100,
        SupplierName: "Supplier A",
        TotalWeightKg: 20m,
        LotCode: "LOT-VALIDATION");

    var invalidRequests = new[]
    {
        validRequest with
        {
            Name = " "
        },

        validRequest with { Name = "Lô\nA" },
        validRequest with { SupplierName = "Nhà\tA" },
        validRequest with
        {
            Name = new string('A', 129)
        },

        validRequest with
        {
            Quantity = 0
        },

        validRequest with
        {
            DeadOnArrival = -1
        },

        validRequest with
        {
            DeadOnArrival = 101
        },

        validRequest with
        {
            TotalWeightKg = 1.2345m
        },

        validRequest with
        {
            TotalWeightKg = -1m
        },

        validRequest with
        {
            ShippingCostVnd = -100m
        },

        validRequest with
        {
            WeightMinGram = 200m,
            WeightMaxGram = 100m
        },

        validRequest with
        {
            Condition = "UnsupportedCondition"
        }
    };

    foreach (var request in invalidRequests)
    {
        var exception =
            await Assert.ThrowsAsync<AppException>(
                () => service.CreateLotAsync(request));

        Assert.Equal(400, exception.StatusCode);
    }

    lotRepo.Verify(
        repo => repo.AddAsync(
            It.IsAny<CrabLot>(),
            It.IsAny<CancellationToken>()),
        Times.Never);

    _uow.Verify(
        unit => unit.SaveChangesAsync(
            It.IsAny<CancellationToken>()),
        Times.Never);
}

[Fact]
public async Task CreateLot_DerivedCostExceedsPrecision_IsRejectedWithoutPersistence()
{
    var lotRepo = new Mock<IRepository<CrabLot>>();

    lotRepo.Setup(repo => repo.AnyAsync(
            It.IsAny<
                System.Linq.Expressions.Expression<
                    Func<CrabLot, bool>>>(),
            It.IsAny<CancellationToken>()))
        .ReturnsAsync(false);

    _uow.Setup(unit => unit.CrabLots)
        .Returns(lotRepo.Object);

    var request = new CreateCrabLotRequest(
        Name: "Derived cost overflow",
        Quantity: 2000,
        SupplierName: "Supplier A",
        LotCode: "LOT-COST-OVERFLOW",
        TotalWeightKg: 2000m,
        UnitPriceVndPerKg: 1_000_000_000m);

    var exception =
        await Assert.ThrowsAsync<AppException>(
            () => Create().CreateLotAsync(request));

    exception.StatusCode.Should().Be(400);

    lotRepo.Verify(
        repo => repo.AddAsync(
            It.IsAny<CrabLot>(),
            It.IsAny<CancellationToken>()),
        Times.Never);

    _uow.Verify(
        unit => unit.SaveChangesAsync(
            It.IsAny<CancellationToken>()),
        Times.Never);
}
}
