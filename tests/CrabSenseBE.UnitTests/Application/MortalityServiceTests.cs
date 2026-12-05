using System.Text.Json;
using CrabSenseBE.Application.DTOs.Mortality;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using FluentAssertions;
using Moq;

namespace CrabSenseBE.UnitTests.Application;

/// <summary>
/// Cua chết phải lưu snapshot lúc chết (cân, kích thước mai, hộp),
/// vì sau đó cua bị gỡ khỏi hộp và dữ liệu cân có thể bị sửa.
/// </summary>
public class MortalityServiceTests
{
    private readonly Mock<IUnitOfWork> _uow = new();
    private readonly Mock<IRepository<Crab>> _crabs = new();
    private readonly Mock<IRepository<CrabMortalityRecord>> _records = new();
    private readonly Mock<IRepository<CrabBoxAllocation>> _allocs = new();
    private readonly Mock<IRepository<CrabStatusHistory>> _statusHistories = new();
    private readonly Mock<IRepository<Box>> _boxes = new();
    private readonly Mock<IRepository<BoxStatusHistory>> _boxHistories = new();
    private readonly Mock<IRepository<FarmingRow>> _rows = new();
    private readonly Mock<IRepository<FarmingArea>> _areas = new();
    private readonly Mock<INotificationService> _notify = new();

    private CrabMortalityRecord? _saved;

    public MortalityServiceTests()
    {
        _records.Setup(r => r.AddAsync(It.IsAny<CrabMortalityRecord>(), It.IsAny<CancellationToken>()))
            .Callback<CrabMortalityRecord, CancellationToken>((r, _) => _saved = r)
            .Returns(Task.CompletedTask);
        _allocs.Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<CrabBoxAllocation, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<CrabBoxAllocation>());
        _crabs.Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Crab, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Crab>());
        _statusHistories.Setup(r => r.AddAsync(It.IsAny<CrabStatusHistory>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _boxHistories.Setup(r => r.AddAsync(It.IsAny<BoxStatusHistory>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _rows.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, CancellationToken _) => null);
        _areas.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, CancellationToken _) => null);
        _uow.Setup(u => u.HarvestAssignmentLines).Returns(Mock.Of<IRepository<HarvestAssignmentLine>>());
        _uow.Setup(u => u.Crabs).Returns(_crabs.Object);
        _uow.Setup(u => u.CrabMortalityRecords).Returns(_records.Object);
        _uow.Setup(u => u.CrabBoxAllocations).Returns(_allocs.Object);
        _uow.Setup(u => u.CrabStatusHistories).Returns(_statusHistories.Object);
        _uow.Setup(u => u.Boxes).Returns(_boxes.Object);
        _uow.Setup(u => u.BoxStatusHistories).Returns(_boxHistories.Object);
        _uow.Setup(u => u.FarmingRows).Returns(_rows.Object);
        _uow.Setup(u => u.FarmingAreas).Returns(_areas.Object);
        _uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);
        _notify.Setup(n => n.NotifyAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<Guid?>(),
                It.IsAny<string?>(), It.IsAny<IReadOnlyDictionary<string, string?>?>(),
                It.IsAny<CancellationToken>(), It.IsAny<IReadOnlyCollection<Guid>?>()))
            .Returns(Task.CompletedTask);
    }

    private MortalityService Create() => new(_uow.Object, currentUser: null, _notify.Object);

    private Crab GivenCrab(decimal? weight = 85m, decimal? width = 62m, decimal? length = 55m)
    {
        var boxId = Guid.NewGuid();
        var crab = new Crab
        {
            Id = Guid.NewGuid(),
            Code = "CRAB-0001",
            Tag = "A1",
            Status = CrabStatus.Alive,
            Condition = CrabCondition.Normal,
            BoxId = boxId,
            WeightGram = weight,
            CarapaceWidthMm = width,
            CarapaceLengthMm = length,
            BoxAllocations = new List<CrabBoxAllocation>()
        };
        _uow.Setup(u => u.GetCrabWithDetailsAsync(crab.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(crab);
        _boxes.Setup(r => r.GetByIdAsync(boxId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Box { Id = boxId, Code = "BOX-0001", FarmingRowId = Guid.NewGuid() });
        return crab;
    }

    [Fact]
    public async Task RecordsWeightAtDeath_FromRequest()
    {
        var crab = GivenCrab();

        var dto = await Create().RecordMortalityAsync(
            Guid.NewGuid(),
            new RecordMortalityRequest(crab.Id, null, MortalityCause.WaterQuality, "nước đục", 70.5m));

        dto.WeightGram.Should().Be(70.5m);
        _saved!.WeightGram.Should().Be(70.5m);
        _saved.CarapaceWidthMm.Should().Be(62m, "không gửi thì lấy số đo hiện tại của cua");
        _saved.ConfirmationStatus.Should().Be("Pending");
        crab.Status.Should().Be(CrabStatus.PendingDeath);
        crab.BoxId.Should().NotBeNull();
        crab.WeightGram.Should().Be(85m, "chưa xác nhận thì chưa ghi cân lúc chết lên cua");
        _notify.Verify(n => n.NotifyAsync(
            NotificationTypeCodes.MortalityPending, It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<Guid?>(),
            It.IsAny<string?>(), It.IsAny<IReadOnlyDictionary<string, string?>?>(),
            It.IsAny<CancellationToken>(), It.IsAny<IReadOnlyCollection<Guid>?>()), Times.Once);
    }

    [Fact]
    public async Task FallsBackToCurrentCrabMeasurements_WhenClientOmitsThem()
    {
        var crab = GivenCrab(weight: 92.25m, width: 64m, length: 58m);

        var dto = await Create().RecordMortalityAsync(
            Guid.NewGuid(),
            new RecordMortalityRequest(crab.Id, null, MortalityCause.Unknown, null));

        dto.WeightGram.Should().Be(92.25m);
        dto.CarapaceWidthMm.Should().Be(64m);
        dto.CarapaceLengthMm.Should().Be(58m);
    }

    [Fact]
    public async Task SnapshotsBox_BeforeReleasingIt()
    {
        var crab = GivenCrab();

        var dto = await Create().RecordMortalityAsync(
            Guid.NewGuid(),
            new RecordMortalityRequest(crab.Id, null, MortalityCause.Disease, null));

        _saved!.BoxId.Should().NotBeNull();
        dto.BoxId.Should().Be(_saved.BoxId!.Value);
        dto.BoxCode.Should().Be("BOX-0001");
        dto.ConfirmationStatus.Should().Be("Pending");
        crab.Status.Should().Be(CrabStatus.PendingDeath);
        crab.BoxId.Should().NotBeNull("chờ xác nhận thì cua còn trong hộp");
    }

    [Fact]
    public async Task RejectsCrabThatIsAlreadyDead()
    {
        var crab = GivenCrab();
        crab.Status = CrabStatus.Dead;

        var act = () => Create().RecordMortalityAsync(
            Guid.NewGuid(),
            new RecordMortalityRequest(crab.Id, null, MortalityCause.Unknown, null));

        await act.Should().ThrowAsync<CrabSenseBE.Application.Common.AppException>();
    }

    [Theory]
    [InlineData(CrabStatus.Sold)]
    [InlineData(CrabStatus.Harvested)]
    [InlineData(CrabStatus.Missing)]
    public async Task Terminal_crab_cannot_be_recorded_as_mortality(CrabStatus status)
    {
        var crab = GivenCrab();
        crab.Status = status;
        var act = () => Create().RecordMortalityAsync(Guid.NewGuid(),
            new RecordMortalityRequest(crab.Id, null, MortalityCause.Unknown, null));
        (await act.Should().ThrowAsync<CrabSenseBE.Application.Common.AppException>()).Which.StatusCode.Should().Be(409);
        crab.Status.Should().Be(status);
        _uow.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Mortality_rejects_future_and_negative_measurement()
    {
        var crab = GivenCrab();
        var act = () => Create().RecordMortalityAsync(Guid.NewGuid(),
            new RecordMortalityRequest(crab.Id, DateTime.UtcNow.AddDays(1), MortalityCause.Unknown, null, -1));
        (await act.Should().ThrowAsync<CrabSenseBE.Application.Common.AppException>()).Which.StatusCode.Should().Be(400);
        crab.Status.Should().Be(CrabStatus.Alive);
        _uow.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Mortality_preserves_pending_harvest_evidence(bool evidence)
    {
        var crab = GivenCrab();
        var repo = new Mock<IRepository<HarvestAssignmentLine>>();
        repo.Setup(r => r.AnyAsync(It.IsAny<System.Linq.Expressions.Expression<Func<HarvestAssignmentLine, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<HarvestAssignmentLine, bool>> predicate, CancellationToken _) =>
                predicate.Compile()(new HarvestAssignmentLine
                {
                    CrabId = crab.Id, Status = HarvestAssignmentLineStatus.InProgress, PendingMoltConfirmed = evidence
                }));
        _uow.Setup(u => u.HarvestAssignmentLines).Returns(repo.Object);
        var request = new RecordMortalityRequest(crab.Id, null, MortalityCause.Unknown, null);
        if (evidence)
        {
            var action = () => Create().RecordMortalityAsync(Guid.NewGuid(), request);
            (await action.Should().ThrowAsync<CrabSenseBE.Application.Common.AppException>()).Which.StatusCode.Should().Be(409);
            crab.Status.Should().Be(CrabStatus.Alive);
            crab.BoxId.Should().NotBeNull();
            _saved.Should().BeNull();
            _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }
        else
        {
            await Create().RecordMortalityAsync(Guid.NewGuid(), request);
            crab.Status.Should().Be(CrabStatus.Dead);
            _saved!.ConfirmationStatus.Should().Be("Confirmed");
        }
    }

    [Fact]
    public async Task Mortality_allowsConfirmedMoltPendingForContinueRaisingAssignment()
    {
        var crab = GivenCrab();
        var line = new HarvestAssignmentLine
        {
            CrabId = crab.Id,
            Status = HarvestAssignmentLineStatus.InProgress,
            Outcome = HarvestAssignmentOutcome.ContinueRaising,
            PendingMoltConfirmed = true
        };
        var repo = new Mock<IRepository<HarvestAssignmentLine>>();
        repo.Setup(r => r.AnyAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<HarvestAssignmentLine, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((
                System.Linq.Expressions.Expression<Func<HarvestAssignmentLine, bool>> predicate,
                CancellationToken _) => predicate.Compile()(line));
        _uow.Setup(u => u.HarvestAssignmentLines).Returns(repo.Object);

        await Create().RecordMortalityAsync(
            Guid.NewGuid(),
            new RecordMortalityRequest(
                crab.Id,
                null,
                MortalityCause.Unknown,
                "Phát hiện chết sau khi xác nhận lột"));

        crab.Status.Should().Be(CrabStatus.Dead);
        _saved.Should().NotBeNull();
    }

    [Fact]
    public async Task Mortality_stillRejectsHarvestedOutcomePendingInAssignment()
    {
        var crab = GivenCrab();
        var line = new HarvestAssignmentLine
        {
            CrabId = crab.Id,
            Status = HarvestAssignmentLineStatus.InProgress,
            Outcome = HarvestAssignmentOutcome.Harvested
        };
        var repo = new Mock<IRepository<HarvestAssignmentLine>>();
        repo.Setup(r => r.AnyAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<HarvestAssignmentLine, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((
                System.Linq.Expressions.Expression<Func<HarvestAssignmentLine, bool>> predicate,
                CancellationToken _) => predicate.Compile()(line));
        _uow.Setup(u => u.HarvestAssignmentLines).Returns(repo.Object);

        var action = () => Create().RecordMortalityAsync(
            Guid.NewGuid(),
            new RecordMortalityRequest(crab.Id, null, MortalityCause.Unknown, null));

        (await action.Should().ThrowAsync<CrabSenseBE.Application.Common.AppException>())
            .Which.StatusCode.Should().Be(409);
        crab.Status.Should().Be(CrabStatus.Alive);
        _saved.Should().BeNull();
    }

    [Fact]
    public async Task Manager_confirm_yes_marks_dead_and_frees_box()
    {
        var crab = GivenCrab();
        var staff = Guid.NewGuid();
        var dto = await Create().RecordMortalityAsync(
            staff, new RecordMortalityRequest(crab.Id, null, MortalityCause.Unknown, null));
        crab.Status.Should().Be(CrabStatus.PendingDeath);
        _records.Setup(r => r.GetByIdAsync(dto.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(_saved);
        _statusHistories.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<CrabStatusHistory, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<CrabStatusHistory>());

        var confirmed = await Create().ConfirmMortalityAsync(
            dto.Id, Guid.NewGuid(), new ConfirmMortalityRequest(true));

        confirmed.ConfirmationStatus.Should().Be("Confirmed");
        crab.Status.Should().Be(CrabStatus.Dead);
        crab.BoxId.Should().BeNull();
    }

    [Fact]
    public async Task Manager_confirm_by_crab_finds_pending_record()
    {
        var crab = GivenCrab();
        var dto = await Create().RecordMortalityAsync(
            Guid.NewGuid(), new RecordMortalityRequest(crab.Id, null, MortalityCause.Unknown, null));
        _records.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<CrabMortalityRecord, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new[] { _saved! });
        _records.Setup(r => r.GetByIdAsync(dto.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(_saved);

        var confirmed = await Create().ConfirmPendingByCrabAsync(
            crab.Id, Guid.NewGuid(), new ConfirmMortalityRequest(true));

        confirmed.ConfirmationStatus.Should().Be("Confirmed");
        crab.Status.Should().Be(CrabStatus.Dead);
    }

    [Fact]
    public async Task Manager_confirm_by_crab_when_column_defaulted_confirmed()
    {
        var crab = GivenCrab();
        var dto = await Create().RecordMortalityAsync(
            Guid.NewGuid(), new RecordMortalityRequest(crab.Id, null, MortalityCause.Unknown, null));
        _saved!.ConfirmationStatus = "Confirmed";
        crab.Status.Should().Be(CrabStatus.PendingDeath);
        _records.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<CrabMortalityRecord, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new[] { _saved! });
        _records.Setup(r => r.GetByIdAsync(dto.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(_saved);

        var confirmed = await Create().ConfirmPendingByCrabAsync(
            crab.Id, Guid.NewGuid(), new ConfirmMortalityRequest(true));

        confirmed.ConfirmationStatus.Should().Be("Confirmed");
        crab.Status.Should().Be(CrabStatus.Dead);
        crab.BoxId.Should().BeNull();
    }

    [Fact]
    public async Task Manager_confirm_no_keeps_crab_in_box()
    {
        var crab = GivenCrab();
        var dto = await Create().RecordMortalityAsync(
            Guid.NewGuid(), new RecordMortalityRequest(crab.Id, null, MortalityCause.Unknown, null));
        var previous = CrabStatus.Alive;
        crab.Status.Should().Be(CrabStatus.PendingDeath);
        _records.Setup(r => r.GetByIdAsync(dto.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(_saved);
        _statusHistories.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<CrabStatusHistory, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new CrabStatusHistory
                {
                    CrabId = crab.Id,
                    OldStatus = previous,
                    NewStatus = CrabStatus.PendingDeath,
                    OldCondition = CrabCondition.Normal,
                    NewCondition = CrabCondition.Problem,
                    Source = "mortality",
                    ChangedAt = DateTime.UtcNow
                }
            });

        await Create().ConfirmMortalityAsync(dto.Id, Guid.NewGuid(), new ConfirmMortalityRequest(false));

        _saved!.ConfirmationStatus.Should().Be("Rejected");
        crab.Status.Should().Be(previous);
        crab.BoxId.Should().NotBeNull();
    }

    [Fact]
    public void CauseAcceptsStringAndNumber()
    {
        // Cấu hình giống Program.cs: camelCase.
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        var crabId = Guid.NewGuid();

        var fromString = JsonSerializer.Deserialize<RecordMortalityRequest>(
            $$"""{"crabId":"{{crabId}}","cause":"WaterQuality"}""", options);
        var fromNumber = JsonSerializer.Deserialize<RecordMortalityRequest>(
            $$"""{"crabId":"{{crabId}}","cause":2}""", options);

        fromString!.Cause.Should().Be(MortalityCause.WaterQuality);
        fromNumber!.Cause.Should().Be(MortalityCause.WaterQuality);
    }

    [Fact]
    public async Task ListReturnsBoxRowAreaNames()
    {
        var areaId = Guid.NewGuid();
        var rowId = Guid.NewGuid();
        var boxId = Guid.NewGuid();
        var crabId = Guid.NewGuid();

        _uow.Setup(u => u.GetMortalityRecordsWithDetailsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CrabMortalityRecord>
            {
                new()
                {
                    Id = Guid.NewGuid(),
                    CrabId = crabId,
                    Crab = new Crab { Id = crabId, Tag = "A1" },
                    BoxId = boxId,
                    Box = new Box
                    {
                        Id = boxId,
                        Code = "BOX-0001",
                        FarmingRowId = rowId,
                        FarmingRow = new FarmingRow
                        {
                            Id = rowId,
                            Name = "Dãy A",
                            FarmingAreaId = areaId,
                            FarmingArea = new FarmingArea { Id = areaId, Name = "Khu 1" }
                        }
                    },
                    MortalityDate = DateTime.UtcNow,
                    Cause = MortalityCause.Feeding,
                    WeightGram = 80m,
                    RecordedBy = Guid.NewGuid()
                }
            });

        var list = await Create().GetMortalityRecordsAsync();

        var row = list.Should().ContainSingle().Subject;
        row.BoxCode.Should().Be("BOX-0001");
        row.RowName.Should().Be("Dãy A");
        row.AreaName.Should().Be("Khu 1");
        row.WeightGram.Should().Be(80m);
    }
}
