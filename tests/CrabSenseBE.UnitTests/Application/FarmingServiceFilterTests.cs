using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using CrabSenseBE.UnitTests;

namespace CrabSenseBE.UnitTests.Application;

/// <summary>Unit test: filter khu/dãy/box + CRUD guards.</summary>
public class FarmingServiceFilterTests
{
    private readonly Mock<IUnitOfWork> _uow = new();
    private readonly Mock<CrabSenseBE.Application.Interfaces.IBoxQrService> _qr = new();
    private readonly Mock<IPublicImageStorage> _images = new();

    [Fact]
    public async Task BoxesShowOnlyCurrentMoltForLiveOccupantAndClearAfterHarvest()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var now = DateTime.UtcNow;
        var area = new FarmingArea { Code = "A", Name = "Area" };
        var row = new FarmingRow { FarmingAreaId = area.Id, Code = "D", Name = "Row" };
        var box = new Box { FarmingRowId = row.Id, Code = "01", TierNumber = 2, ColumnNumber = 3 };
        var crab = new Crab { BoxId = box.Id, StockedAt = now.AddDays(-1), Status = CrabStatus.Alive };
        var alert = new Alert { SourceType = "Box", SourceId = box.Id.ToString(), FarmingAreaId = area.Id,
            ReviewCrabId = crab.Id, IncidentType = "crab_molting", CreatedAt = now.AddMinutes(-20) };
        var admin = new AppUser { Role = UserRole.FarmAdministrator, IsActive = true };
        area.Administrators.Add(admin);
        db.AddRange(area, row, box, crab, alert);
        await db.SaveChangesAsync();
        var current = Mock.Of<CrabSenseBE.Application.Interfaces.ICurrentUserService>(
            u => u.UserId == admin.Id && u.IsAuthenticated);
        var preview = new RailPreviewStore();
        var service = new FarmingService(new UnitOfWork(db), _qr.Object, _images.Object, current, railPreviews: preview);
        async Task<BoxDto> Read()
        {
            await db.SaveChangesAsync();
            return (await service.GetBoxesAsync(new BoxFilter())).Data!.Items.Single();
        }

        Assert.True((await Read()).HasMoltAlert);
        alert.Status = AlertStatus.Acknowledged;
        Assert.True((await Read()).HasMoltAlert);
        alert.ReviewCrabId = Guid.NewGuid();
        Assert.False((await Read()).HasMoltAlert);
        alert.ReviewCrabId = crab.Id;
        alert.CreatedAt = now.AddHours(-4);
        Assert.False((await Read()).HasMoltAlert);
        alert.CreatedAt = now.AddMinutes(-5);
        alert.IncidentType = "tank_overflow";
        Assert.False((await Read()).HasMoltAlert);

        var rail = Guid.NewGuid();
        var target = new RailPreviewTarget(box.Id, 1, 2, 400, 600, now.AddHours(-2), 15);
        var pair = new RailPreviewPair(box.Id, Guid.NewGuid(), Guid.NewGuid(), target.LastHomedAt, [1], [2]);
        preview.MarkDelivered(rail, admin.Id, pair.PreviousRunId, target, pair.Previous, crab.Id, now.AddMinutes(-10));
        preview.MarkDelivered(rail, admin.Id, pair.CurrentRunId, target, pair.Current, crab.Id, now.AddMinutes(-5));
        preview.RecordComparison(rail, admin.Id, pair, new("newMolt", new("normal", .99m, 1), new("molt", .99m, 2), "test"));
        Assert.True((await Read()).HasMoltAlert);
        box.ColumnNumber = 4;
        Assert.False((await Read()).HasMoltAlert);
        box.ColumnNumber = 3;
        alert.IncidentType = "crab_molting";
        alert.Status = AlertStatus.Resolved;
        alert.ResolvedAt = now;
        alert.ResolutionReason = "AI false positive";
        Assert.False((await Read()).HasMoltAlert);
        alert.ResolutionReason = "Molt confirmed";
        Assert.True((await Read()).HasMoltAlert);
        crab.BoxId = null;
        crab.Status = CrabStatus.Harvested;
        var empty = await Read();
        Assert.False(empty.HasMoltAlert);
        Assert.Equal(0, empty.CrabCount);
        db.Add(new Crab { BoxId = box.Id, StockedAt = now, Status = CrabStatus.Alive });
        Assert.False((await Read()).HasMoltAlert);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public async Task CrabLifecycle_DistinguishesVerifiedMoltTimeAndHistoricalWeight(
        bool aiConfirmed, bool hasWeightHistory, bool hasMatchingChecker)
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var detectedAt = new DateTime(2026, 12, 19, 7, 9, 0, DateTimeKind.Utc);
        var recordedAt = detectedAt.AddMinutes(3);
        var aiMediaId = Guid.NewGuid();
        var boxId = Guid.NewGuid();
        var crab = new Crab { Code = "CRAB-TEST", StockedAt = detectedAt.AddDays(-2),
            InitialWeightGram = 90, WeightGram = 123 };
        var manager = new AppUser { Username = "manager-test", FullName = "Manager kiểm thử" };
        var staff = new AppUser { Username = "staff-test", FullName = "Staff kiểm thử" };
        var assignment = new HarvestAssignment { DisplayName = "Thu hoạch cua – nhiệm vụ test", AssignmentCode = "HA-TEST", AssignedToUserId = manager.Id };
        assignment.Lines.Add(new HarvestAssignmentLine
        {
            CrabId = crab.Id, BoxId = boxId, CheckedByUserId = staff.Id, PendingMoltConfirmed = true,
            CheckedAt = hasMatchingChecker ? detectedAt : recordedAt
        });
        db.AddRange(staff, assignment);
        db.AddRange(crab, manager, new MoltingRecord
        {
            CrabId = crab.Id, Source = "harvest-assignment", MoltTime = detectedAt,
            CompletedAt = aiConfirmed ? recordedAt : null, WeightAfterGram = 123, BoxId = boxId,
            PhotoUrlsJson = "[\"/staff-harvest.png\"]"
        }, new Alert
        {
            ReviewCrabId = crab.Id, IncidentType = "crab_molting", CreatedAt = detectedAt, SourceId = boxId.ToString("D"),
            Status = AlertStatus.Resolved, ResolvedBy = manager.Id, ResolvedAt = recordedAt,
            ResolutionReason = aiConfirmed ? "Molt confirmed" : "AI false positive"
        }, new CrabWeightHistory
        {
            CrabId = crab.Id, MeasuredAt = detectedAt.AddMinutes(1), WeightGram = 123
        });
        db.Add(new AiDetection
        {
            CrabId = crab.Id, BoxId = boxId, Status = "completed", DetectionType = "molt",
            DetectedAt = detectedAt, MediaId = aiMediaId
        });
        if (hasWeightHistory)
            db.Add(new CrabWeightHistory
            {
                CrabId = crab.Id, MeasuredAt = detectedAt.AddDays(-1), WeightGram = 100
            });
        await db.SaveChangesAsync();

        var service = new FarmingService(new UnitOfWork(db), _qr.Object, _images.Object);
        var timeline = (await service.GetCrabLifecycleEventsAsync(crab.Id, eventType: "MOLT_COMPLETE")).Data!;
        var molt = Assert.Single(timeline.Items);
        Assert.Equal(detectedAt, molt.OccurredAt);
        Assert.Equal(aiConfirmed ? "Hoàn tất lột xác" : "Xác nhận cua đã lột", molt.Title);
        var metadata = molt.Metadata!;
        Assert.Equal(aiConfirmed ? "ai_confirmed" : "unknown", metadata["shellExitStatus"]);
        Assert.Equal(hasWeightHistory ? 100m : 90m, metadata["weightBefore"]);
        Assert.Equal(hasWeightHistory ? "history" : "stocking", metadata["weightBeforeSource"]);
        Assert.Equal(aiConfirmed ? new[] { $"/api/media/{aiMediaId:D}/content" } : Array.Empty<string>(), molt.MediaUrls);
        Assert.Equal(aiConfirmed ? manager.Id : hasMatchingChecker ? staff.Id : (Guid?)null, molt.Actor.Id);
        Assert.Equal(aiConfirmed ? manager.FullName : hasMatchingChecker ? staff.FullName : "", molt.Actor.Name);
    }

    [Fact]
    public async Task CrabLifecycle_MergesHarvestStatusAndReturnsOnlyTheCrabsPhotos()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var harvestedAt = DateTime.UtcNow.AddMinutes(-1);
        var crab = new Crab { Code = "CRAB-TEST", Status = CrabStatus.Harvested };
        var staff = new AppUser { Username = "staff-test", FullName = "Staff kiểm thử" };
        var voucher = new HarvestVoucher
        {
            VoucherCode = "HAR-TEST",
            TotalQuantity = 2,
            Status = HarvestStatus.Completed,
            PerformedByUserId = staff.Id
        };
        var photo = $"/api/media/{Guid.NewGuid():D}/content";
        var otherPhoto = $"/api/media/{Guid.NewGuid():D}/content";
        const string intakePhoto = "https://example.test/intake.jpg";
        crab.ImageUrlsJson = JsonStringList.Serialize([photo, intakePhoto]);
        var line = new HarvestLine
        {
            CrabId = crab.Id,
            HarvestVoucherId = voucher.Id,
            WeightGram = 123,
            Grade = "L",
            PhotoUrlsJson = JsonStringList.Serialize([photo])
        };
        var otherLine = new HarvestLine
        {
            CrabId = Guid.NewGuid(),
            HarvestVoucherId = voucher.Id,
            PhotoUrlsJson = JsonStringList.Serialize([otherPhoto])
        };
        db.AddRange(crab, staff, voucher, line, otherLine, new CrabHarvestHistory
        {
            CrabId = crab.Id,
            HarvestLineId = line.Id,
            HarvestedAt = harvestedAt,
            WeightGram = 123,
            Grade = "L"
        }, new CrabStatusHistory
        {
            CrabId = crab.Id,
            OldStatus = CrabStatus.Alive,
            NewStatus = CrabStatus.Harvested,
            ChangedAt = harvestedAt.AddMinutes(1),
            ChangedByUserId = staff.Id,
            Source = "harvest",
            Reason = voucher.VoucherCode
        });
        await db.SaveChangesAsync();

        var service = new FarmingService(new UnitOfWork(db), _qr.Object, _images.Object);
        var timeline = (await service.GetCrabLifecycleEventsAsync(crab.Id, eventType: "HARVESTED")).Data!;
        var harvest = Assert.Single(timeline.Items);
        Assert.Equal(1, timeline.Summary.Harvest);
        Assert.Equal("L • 123 g", harvest.Summary);
        Assert.Equal(staff.Id, harvest.Actor.Id);
        Assert.Equal("Staff kiểm thử", harvest.Actor.Name);
        Assert.Equal("HAR-TEST", harvest.Note);
        Assert.Equal(photo, Assert.Single(harvest.MediaUrls));

        var profile = (await service.GetCrabProfileAsync(crab.Id)).Data!;
        Assert.Equal(1, profile.IntakePhotoIndex);
        Assert.Equal(intakePhoto, profile.IntakePhotoUrl);
        crab.ImageUrlsJson = JsonStringList.Serialize([photo]);
        await db.SaveChangesAsync();
        profile = (await service.GetCrabProfileAsync(crab.Id)).Data!;
        Assert.Null(profile.IntakePhotoIndex);
        Assert.Null(profile.IntakePhotoUrl);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CrabProfile_PreservesFiveStockingPhotosAndUsesLaterPhotoAsAvatar(bool tagged)
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var created = DateTime.UtcNow.AddHours(-1);
        var crab = new Crab
        {
            Code = "CRAB-PHOTOS",
            CreatedAt = created,
            StockedAt = created,
            InitialStockingAssignmentId = Guid.NewGuid()
        };
        var photos = Enumerable.Range(1, 5).Select(i => new MediaAsset
        {
            CrabId = crab.Id,
            RelatedEntityType = "crab",
            RelatedEntityId = crab.Id,
            Notes = tagged ? "stocking-photo" : "crab-image",
            CreatedAt = created.AddMinutes(-i)
        }).ToArray();
        var later = new MediaAsset
        {
            CrabId = crab.Id,
            RelatedEntityType = "crab",
            RelatedEntityId = crab.Id,
            Notes = "crab-image",
            CreatedAt = created.AddMinutes(1)
        };
        var intakeUrls = photos.Select(photo => $"/api/media/{photo.Id:D}/content").ToArray();
        var laterUrl = $"/api/media/{later.Id:D}/content";
        crab.ImageUrlsJson = JsonStringList.Serialize(intakeUrls);
        db.Add(crab);
        db.AddRange(photos);
        db.Add(later);
        await db.SaveChangesAsync();
        var service = new FarmingService(new UnitOfWork(db), _qr.Object, _images.Object);

        var initial = (await service.GetCrabProfileAsync(crab.Id)).Data!;
        Assert.Equal(intakeUrls, initial.IntakePhotoUrls);
        Assert.Null(initial.ManagementPhotoIndex);

        crab.ImageUrlsJson = JsonStringList.Serialize([.. intakeUrls, laterUrl]);
        await db.SaveChangesAsync();
        var withLater = (await service.GetCrabProfileAsync(crab.Id)).Data!;
        Assert.Equal(intakeUrls, withLater.IntakePhotoUrls);
        Assert.Equal(5, withLater.ManagementPhotoIndex);

        crab.ImageUrlsJson = JsonStringList.Serialize([laterUrl]);
        await db.SaveChangesAsync();
        var replaced = (await service.GetCrabProfileAsync(crab.Id)).Data!;
        Assert.Equal(5, replaced.IntakePhotoUrls!.Count);
        Assert.All(intakeUrls, url => Assert.Contains(url, replaced.IntakePhotoUrls));
        Assert.Equal(0, replaced.ManagementPhotoIndex);
    }

    private FarmingService Create()
    {
        _uow.SetupSerializableExecution<
            ApiResponse<FarmingAreaDto>>();

        _uow.SetupSerializableExecution<ApiResponse>();
        _uow.SetupSerializableExecution<ApiResponse<BoxDto>>();
        _uow.SetupSerializableExecution<ApiResponse<FarmingRowDto>>();
        _uow.SetupSerializableExecution<ApiResponse<IReadOnlyList<BoxDto>>>();

        return new FarmingService(
            _uow.Object,
            _qr.Object,
            _images.Object);
    }


    [Fact]
    public async Task AvailabilitySeparatesMaintenanceClosedAndOccupiedBoxes()
    {
        var area = new FarmingArea { Id = Guid.NewGuid(), Name = "A", IsActive = true };
        var row = new FarmingRow { Id = Guid.NewGuid(), FarmingAreaId = area.Id, Name = "R", IsActive = true };
        var closed = new FarmingRow { Id = Guid.NewGuid(), FarmingAreaId = area.Id, Name = "S", IsActive = false };
        var boxes = new[] {
            new Box { Id = Guid.NewGuid(), Code = "B1", FarmingRowId = row.Id, Status = "empty" },
            new Box { Id = Guid.NewGuid(), Code = "B2", FarmingRowId = row.Id, Status = "maintenance" },
            new Box { Id = Guid.NewGuid(), Code = "B3", FarmingRowId = row.Id, Status = "active", IsOccupied = true },
            new Box { Id = Guid.NewGuid(), Code = "B4", FarmingRowId = closed.Id, Status = "empty" }
        };
        _uow.Setup(u => u.FarmingAreas).Returns(AuthorizationFixtureExtensions.AuthorizationRepository(() => new[] { area }).Object);
        _uow.Setup(u => u.FarmingRows).Returns(AuthorizationFixtureExtensions.AuthorizationRepository(() => new[] { row, closed }).Object);
        _uow.Setup(u => u.Boxes).Returns(AuthorizationFixtureExtensions.AuthorizationRepository(() => boxes).Object);
        _uow.Setup(u => u.Crabs).Returns(AuthorizationFixtureExtensions.AuthorizationRepository(() => Array.Empty<Crab>()).Object);
        _uow.Setup(u => u.CrabBoxAllocations).Returns(AuthorizationFixtureExtensions.AuthorizationRepository(() =>
            new[] { new CrabBoxAllocation { BoxId = boxes[2].Id } }).Object);
        var snapshot = (await Create().GetAvailabilityAsync(null, null)).Data!;
        snapshot.EmptyBoxCount.Should().Be(1);
        snapshot.OccupiedBoxCount.Should().Be(1);
        snapshot.UnavailableBoxCount.Should().Be(2);
        snapshot.SuggestedNextEmptyBox!.Code.Should().Be("B1");
        var closeArea = () => Create().UpdateAreaAsync(area.Id, new UpdateFarmingAreaRequest("A", Status: "Closed"));
        var closeRow = () => Create().UpdateRowAsync(row.Id, new UpdateFarmingRowRequest("R", Status: "Closed"));
        (await closeArea.Should().ThrowAsync<AppException>()).Which.StatusCode.Should().Be(409);
        (await closeRow.Should().ThrowAsync<AppException>()).Which.StatusCode.Should().Be(409);
        area.IsActive.Should().BeTrue();
        row.IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task GetAreas_FiltersBySearchAndActive()
    {
        var areas = new[]
        {
            new FarmingArea { Id = Guid.NewGuid(), Name = "Khu A", IsActive = true },
            new FarmingArea { Id = Guid.NewGuid(), Name = "Khu B", IsActive = false },
            new FarmingArea { Id = Guid.NewGuid(), Name = "Zone C", IsActive = true }
        };
        var repo = new Mock<IRepository<FarmingArea>>();
        repo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(areas);
        _uow.Setup(u => u.FarmingAreas).Returns(repo.Object);
        var userRepo = new Mock<IRepository<AppUser>>();
        userRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<AppUser>());
        _uow.Setup(u => u.Users).Returns(userRepo.Object);
        StubEmptyAreaStatsDeps();

        var result = await Create().GetAreasAsync(new FarmingAreaFilter("Khu", true, null, 1, 50));
        result.Data!.TotalCount.Should().Be(1);
        result.Data.Items.First().Name.Should().Be("Khu A");
    }

    [Fact]
    public async Task GetBoxes_FiltersByStatusAndCode()
    {
        var areaId = Guid.NewGuid();
        var rowId = Guid.NewGuid();
        var boxes = new[]
        {
            new Box { Id = Guid.NewGuid(), FarmingRowId = rowId, Code = "A01", Status = "active", IsOccupied = true },
            new Box { Id = Guid.NewGuid(), FarmingRowId = rowId, Code = "A02", Status = "empty", IsOccupied = false },
            new Box { Id = Guid.NewGuid(), FarmingRowId = rowId, Code = "B01", Status = "active", IsOccupied = true }
        };
        var boxRepo = AuthorizationFixtureExtensions.AuthorizationRepository(() => boxes);
        var rowRepo = AuthorizationFixtureExtensions.AuthorizationRepository(() =>
            new[] { new FarmingRow { Id = rowId, FarmingAreaId = areaId, Name = "R1" } });
        var areaRepo = AuthorizationFixtureExtensions.AuthorizationRepository(() =>
            new[] { new FarmingArea { Id = areaId, Name = "A1" } });

        _uow.Setup(u => u.Boxes).Returns(boxRepo.Object);
        _uow.Setup(u => u.FarmingRows).Returns(rowRepo.Object);
        _uow.Setup(u => u.FarmingAreas).Returns(areaRepo.Object);
        StubEmptyCrabsAndAlerts();

        var result = await Create().GetBoxesAsync(new BoxFilter(null, rowId, "A01", "active", true, 1, 50));
        result.Data!.TotalCount.Should().Be(1);
        result.Data.Items.First().Code.Should().Be("A01");
        result.Data.Items.First().FarmingAreaId.Should().Be(areaId);
    }

    [Fact]
    public async Task GetBoxes_MatchesCrabTagAndBuildsDisplayName()
    {
        var areaId = Guid.NewGuid();
        var rowId = Guid.NewGuid();
        var boxId = Guid.NewGuid();
        var boxes = new[]
        {
            new Box { Id = boxId, FarmingRowId = rowId, Code = "BOX-0001", Status = "active", IsOccupied = true }
        };
        var boxRepo = new Mock<IRepository<Box>>();
        boxRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(boxes);
        var rowRepo = new Mock<IRepository<FarmingRow>>();
        rowRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new FarmingRow { Id = rowId, FarmingAreaId = areaId, Name = "Dãy 01", Code = "DAY-A01" }
            });
        var areaRepo = new Mock<IRepository<FarmingArea>>();
        areaRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new FarmingArea { Id = areaId, Name = "Khu A", Code = "AREA-A01" }
            });
        var crabRepo = new Mock<IRepository<Crab>>();
        crabRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new Crab
                {
                    Id = Guid.NewGuid(),
                    BoxId = boxId,
                    Tag = "CRAB-001",
                    Status = CrabSenseBE.Domain.Enums.CrabStatus.Alive,
                    MoltingStage = "pre-molt",
                    Condition = CrabSenseBE.Domain.Enums.CrabCondition.Premolt
                }
            });
        var alertRepo = new Mock<IRepository<Alert>>();
        alertRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Alert>());

        _uow.Setup(u => u.Boxes).Returns(boxRepo.Object);
        _uow.Setup(u => u.FarmingRows).Returns(rowRepo.Object);
        _uow.Setup(u => u.FarmingAreas).Returns(areaRepo.Object);
        _uow.Setup(u => u.Crabs).Returns(crabRepo.Object);
        _uow.Setup(u => u.Alerts).Returns(alertRepo.Object);

        var result = await Create().GetBoxesAsync(new BoxFilter(Code: "CRAB-001"));
        result.Data!.TotalCount.Should().Be(1);
        var dto = result.Data.Items.First();
        dto.DisplayName.Should().Be("Hộp A-001");
        dto.CrabTag.Should().Be("CRAB-001");
        dto.CrabCondition.Should().Be("premolt");
        dto.AiSummary.Should().Be("Sắp lột — tăng theo dõi");
    }

    [Fact]
    public async Task GetBoxes_DoesNotTreatDeadCrabAsOccupied()
    {
        var areaId = Guid.NewGuid();
        var rowId = Guid.NewGuid();
        var boxId = Guid.NewGuid();
        var boxes = new[]
        {
            new Box { Id = boxId, FarmingRowId = rowId, Code = "BOX-0002", Status = "active", IsOccupied = true }
        };
        var boxRepo = new Mock<IRepository<Box>>();
        boxRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(boxes);
        var rowRepo = new Mock<IRepository<FarmingRow>>();
        rowRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new FarmingRow { Id = rowId, FarmingAreaId = areaId, Name = "Dãy 01", Code = "DAY-A01" }
            });
        var areaRepo = new Mock<IRepository<FarmingArea>>();
        areaRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new FarmingArea { Id = areaId, Name = "Khu A", Code = "AREA-A01" }
            });
        var crabRepo = new Mock<IRepository<Crab>>();
        crabRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new Crab
                {
                    Id = Guid.NewGuid(),
                    BoxId = boxId,
                    Tag = "CRAB-DEAD",
                    Status = CrabSenseBE.Domain.Enums.CrabStatus.Dead,
                    Condition = CrabSenseBE.Domain.Enums.CrabCondition.Dead
                }
            });
        var alertRepo = new Mock<IRepository<Alert>>();
        alertRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Alert>());

        _uow.Setup(u => u.Boxes).Returns(boxRepo.Object);
        _uow.Setup(u => u.FarmingRows).Returns(rowRepo.Object);
        _uow.Setup(u => u.FarmingAreas).Returns(areaRepo.Object);
        _uow.Setup(u => u.Crabs).Returns(crabRepo.Object);
        _uow.Setup(u => u.Alerts).Returns(alertRepo.Object);

        var result = await Create().GetBoxesAsync(new BoxFilter());
        var dto = result.Data!.Items.Should().ContainSingle().Subject;
        dto.IsOccupied.Should().BeFalse();
        dto.Status.Should().Be("empty");
        dto.CrabId.Should().BeNull();
        dto.CrabTag.Should().BeNull();
    }

    [Fact]
    public async Task GetBoxes_TreatsPendingDeathCrabAsOccupied()
    {
        var areaId = Guid.NewGuid();
        var rowId = Guid.NewGuid();
        var boxId = Guid.NewGuid();
        var crabId = Guid.NewGuid();
        var boxes = new[]
        {
            new Box { Id = boxId, FarmingRowId = rowId, Code = "BOX-0002", Status = "active", IsOccupied = true }
        };
        var boxRepo = new Mock<IRepository<Box>>();
        boxRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(boxes);
        var rowRepo = new Mock<IRepository<FarmingRow>>();
        rowRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new FarmingRow { Id = rowId, FarmingAreaId = areaId, Name = "Dãy 01", Code = "DAY-A01" }
            });
        var areaRepo = new Mock<IRepository<FarmingArea>>();
        areaRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new FarmingArea { Id = areaId, Name = "Khu A", Code = "AREA-A01" }
            });
        var crabRepo = new Mock<IRepository<Crab>>();
        crabRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new Crab
                {
                    Id = crabId,
                    BoxId = boxId,
                    Tag = "CRAB-PENDING",
                    Status = CrabSenseBE.Domain.Enums.CrabStatus.PendingDeath,
                    Condition = CrabSenseBE.Domain.Enums.CrabCondition.Problem
                }
            });
        var alertRepo = new Mock<IRepository<Alert>>();
        alertRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Alert>());

        _uow.Setup(u => u.Boxes).Returns(boxRepo.Object);
        _uow.Setup(u => u.FarmingRows).Returns(rowRepo.Object);
        _uow.Setup(u => u.FarmingAreas).Returns(areaRepo.Object);
        _uow.Setup(u => u.Crabs).Returns(crabRepo.Object);
        _uow.Setup(u => u.Alerts).Returns(alertRepo.Object);

        var result = await Create().GetBoxesAsync(new BoxFilter());
        var dto = result.Data!.Items.Should().ContainSingle().Subject;
        dto.IsOccupied.Should().BeTrue();
        dto.CrabId.Should().Be(crabId);
        dto.CrabTag.Should().Be("CRAB-PENDING");
    }

    [Fact]
    public async Task BoxStatus_cannot_mark_allocated_box_empty()
    {
        var box = new Box { Id = Guid.NewGuid(), FarmingRowId = Guid.NewGuid(), Code = "A01", Status = "active", IsOccupied = true };
        var boxes = new Mock<IRepository<Box>>();
        boxes.Setup(r => r.GetByIdAsync(box.Id, It.IsAny<CancellationToken>())).ReturnsAsync(box);
        var rows = new Mock<IRepository<FarmingRow>>();
        rows.Setup(r => r.GetByIdAsync(box.FarmingRowId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FarmingRow { Id = box.FarmingRowId, FarmingAreaId = Guid.NewGuid() });
        var allocations = new Mock<IRepository<CrabBoxAllocation>>();
        allocations.Setup(r => r.AnyAsync(It.IsAny<System.Linq.Expressions.Expression<Func<CrabBoxAllocation, bool>>>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _uow.Setup(x => x.Boxes).Returns(boxes.Object);
        _uow.Setup(x => x.FarmingRows).Returns(rows.Object);
        _uow.Setup(x => x.CrabBoxAllocations).Returns(allocations.Object);
        var ex = await Assert.ThrowsAsync<AppException>(() => Create().UpdateBoxStatusAsync(box.Id, new UpdateBoxStatusRequest("empty", false)));
        ex.StatusCode.Should().Be(409);
        box.IsOccupied.Should().BeTrue();
        box.Status.Should().Be("active");
        _uow.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    public async Task CrabProfile_rejects_nonpositive_weight(int weight)
    {
        var crab = new Crab { Id = Guid.NewGuid(), WeightGram = 200 };
        var crabs = new Mock<IRepository<Crab>>();
        crabs.Setup(r => r.GetByIdAsync(crab.Id, It.IsAny<CancellationToken>())).ReturnsAsync(crab);
        _uow.Setup(x => x.Crabs).Returns(crabs.Object);
        var ex = await Assert.ThrowsAsync<AppException>(() => Create().UpdateCrabAsync(crab.Id, new UpdateCrabRequest(null, weight)));
        ex.StatusCode.Should().Be(400);
        crab.WeightGram.Should().Be(200);
        _uow.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CrabProfile_cannot_clear_quarantine_with_normal_condition()
    {
        var crab = new Crab { Id = Guid.NewGuid(), Status = CrabSenseBE.Domain.Enums.CrabStatus.Quarantined, Condition = CrabSenseBE.Domain.Enums.CrabCondition.Problem };
        var crabs = new Mock<IRepository<Crab>>();
        crabs.Setup(r => r.GetByIdAsync(crab.Id, It.IsAny<CancellationToken>())).ReturnsAsync(crab);
        _uow.Setup(x => x.Crabs).Returns(crabs.Object);
        var ex = await Assert.ThrowsAsync<AppException>(() => Create().UpdateCrabAsync(crab.Id, new UpdateCrabRequest(null, null, Condition: "normal")));
        ex.StatusCode.Should().Be(409);
        crab.Status.Should().Be(CrabSenseBE.Domain.Enums.CrabStatus.Quarantined);
        _uow.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Profile_cannot_forge_or_overwrite_last_successful_molt(bool hasPrevious)
    {
        var previous = hasPrevious ? (DateTime?)DateTime.UtcNow.AddDays(-2) : null;
        var crab = new Crab { Id = Guid.NewGuid(), StockedAt = DateTime.UtcNow.AddDays(-5),
            Status = CrabSenseBE.Domain.Enums.CrabStatus.Alive, MoltedAt = previous };
        var crabs = new Mock<IRepository<Crab>>();
        crabs.Setup(r => r.GetByIdAsync(crab.Id, It.IsAny<CancellationToken>())).ReturnsAsync(crab);
        _uow.Setup(x => x.Crabs).Returns(crabs.Object);
        var error = await Assert.ThrowsAsync<AppException>(() => Create().UpdateCrabAsync(
            crab.Id, new UpdateCrabRequest(null, null, MoltedAt: DateTime.UtcNow.AddHours(-1))));
        error.StatusCode.Should().Be(400);
        crab.MoltedAt.Should().Be(previous);
        _uow.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Historical_weight_is_recorded_without_overwriting_latest_snapshot()
    {
        var now = DateTime.UtcNow;
        var crab = new Crab { Id = Guid.NewGuid(), WeightGram = 250, StockedAt = now.AddDays(-10),
            CarapaceWidthMm = 80, CarapaceLengthMm = 60 };
        var crabs = new Mock<IRepository<Crab>>();
        crabs.Setup(r => r.GetByIdAsync(crab.Id, It.IsAny<CancellationToken>())).ReturnsAsync(crab);
        var weights = new Mock<IRepository<CrabWeightHistory>>();
        weights.Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<CrabWeightHistory, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { new CrabWeightHistory { CrabId = crab.Id, WeightGram = 250, MeasuredAt = now.AddDays(-1) } });
        CrabWeightHistory? saved = null;
        weights.Setup(r => r.AddAsync(It.IsAny<CrabWeightHistory>(), It.IsAny<CancellationToken>()))
            .Callback<CrabWeightHistory, CancellationToken>((x, _) => saved = x).Returns(Task.CompletedTask);
        _uow.Setup(x => x.Crabs).Returns(crabs.Object);
        _uow.Setup(x => x.CrabWeightHistories).Returns(weights.Object);

        await Create().RecordCrabWeightAsync(crab.Id,
            new RecordCrabWeightRequest(now.AddDays(-2), 200, 70, 50, Source: "ai", RecordedByName: "fake"));
        saved.Should().NotBeNull();
        saved!.WeightGram.Should().Be(200);
        saved.Source.Should().Be("manual");
        saved.RecordedByName.Should().BeNull();
        crab.WeightGram.Should().Be(250);
        crab.CarapaceWidthMm.Should().Be(80);
        crab.CarapaceLengthMm.Should().Be(60);
        crabs.Verify(r => r.Update(It.IsAny<Crab>()), Times.Never);
    }

    [Fact]
    public async Task Weight_measurement_before_stocking_is_rejected()
    {
        var crab = new Crab { Id = Guid.NewGuid(), WeightGram = 200, StockedAt = DateTime.UtcNow.AddDays(-1) };
        var crabs = new Mock<IRepository<Crab>>();
        crabs.Setup(r => r.GetByIdAsync(crab.Id, It.IsAny<CancellationToken>())).ReturnsAsync(crab);
        _uow.Setup(x => x.Crabs).Returns(crabs.Object);
        var ex = await Assert.ThrowsAsync<AppException>(() => Create().RecordCrabWeightAsync(crab.Id,
            new RecordCrabWeightRequest(DateTime.UtcNow.AddDays(-2), 150)));
        ex.StatusCode.Should().Be(400);
        _uow.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    private void StubEmptyCrabsAndAlerts()
    {
        var crabRepo = new Mock<IRepository<Crab>>();
        crabRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Crab>());
        var alertRepo = new Mock<IRepository<Alert>>();
        alertRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Alert>());
        alertRepo.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<Alert, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Alert>());
        _uow.Setup(u => u.Crabs).Returns(crabRepo.Object);
        _uow.Setup(u => u.Alerts).Returns(alertRepo.Object);
        var allocRepo = new Mock<IRepository<CrabBoxAllocation>>();
        allocRepo.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<CrabBoxAllocation, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<CrabBoxAllocation>());
        _uow.Setup(u => u.CrabBoxAllocations).Returns(allocRepo.Object);
    }

    private void StubEmptyAreaStatsDeps()
    {
        var rowRepo = new Mock<IRepository<FarmingRow>>();
        rowRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FarmingRow>());
        var boxRepo = new Mock<IRepository<Box>>();
        boxRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Box>());
        var wsRepo = new Mock<IRepository<WaterSystem>>();
        wsRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<WaterSystem>());
        var sensorRepo = new Mock<IRepository<Sensor>>();
        sensorRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Sensor>());

        _uow.Setup(u => u.FarmingRows).Returns(rowRepo.Object);
        _uow.Setup(u => u.Boxes).Returns(boxRepo.Object);
        _uow.Setup(u => u.WaterSystems).Returns(wsRepo.Object);
        _uow.Setup(u => u.Sensors).Returns(sensorRepo.Object);
        StubEmptyCrabsAndAlerts();
    }


[Fact]
public async Task DeleteArea_WhenHasRows_ThrowsConflict()
{
    var id = Guid.NewGuid();

    var areaRepo = new Mock<IRepository<FarmingArea>>();

    areaRepo.Setup(r => r.GetByIdAsync(
            id,
            It.IsAny<CancellationToken>()))
        .ReturnsAsync(new FarmingArea
        {
            Id = id,
            Name = "A"
        });

    var rowRepo = new Mock<IRepository<FarmingRow>>();

    rowRepo.Setup(r => r.AnyAsync(
            It.IsAny<System.Linq.Expressions.Expression<
                Func<FarmingRow, bool>>>(),
            It.IsAny<CancellationToken>()))
        .ReturnsAsync(true);

    var managerRepo =
        new Mock<IRepository<FarmManagerAssignment>>();

    managerRepo.Setup(r => r.AnyAsync(
            It.IsAny<System.Linq.Expressions.Expression<
                Func<FarmManagerAssignment, bool>>>(),
            It.IsAny<CancellationToken>()))
        .ReturnsAsync(false);

    var staffRepo =
        new Mock<IRepository<FarmStaffAssignment>>();

    staffRepo.Setup(r => r.AnyAsync(
            It.IsAny<System.Linq.Expressions.Expression<
                Func<FarmStaffAssignment, bool>>>(),
            It.IsAny<CancellationToken>()))
        .ReturnsAsync(false);

    _uow.Setup(u => u.FarmingAreas)
        .Returns(areaRepo.Object);

    _uow.Setup(u => u.FarmingRows)
        .Returns(rowRepo.Object);

    _uow.Setup(u => u.FarmManagerAssignments)
        .Returns(managerRepo.Object);

    _uow.Setup(u => u.FarmStaffAssignments)
        .Returns(staffRepo.Object);

    // Return an empty repository for Crab Lot area links.
    // This scenario isolates the existing-row restriction.
    var crabLotAreaRepo = new Mock<IRepository<CrabLotArea>>();

    crabLotAreaRepo.Setup(r => r.AnyAsync(
            It.IsAny<System.Linq.Expressions.Expression<
                Func<CrabLotArea, bool>>>(),
            It.IsAny<CancellationToken>()))
        .ReturnsAsync(false);

    _uow.Setup(u => u.CrabLotAreas)
        .Returns(crabLotAreaRepo.Object);

    var ex = await Assert.ThrowsAsync<AppException>(
        () => Create().DeleteAreaAsync(id));

    ex.StatusCode.Should().Be(409);

    ex.Message.Should().Contain(
        "Cannot delete area that still has rows");

    areaRepo.Verify(
        r => r.Remove(It.IsAny<FarmingArea>()),
        Times.Never);

    _uow.Verify(
        u => u.SaveChangesAsync(
            It.IsAny<CancellationToken>()),
        Times.Never);
}

}
