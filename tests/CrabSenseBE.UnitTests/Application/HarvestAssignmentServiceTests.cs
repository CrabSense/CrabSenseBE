using System.Linq.Expressions;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Harvest;
using CrabSenseBE.Application.DTOs.Mortality;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Moq;
using CrabSenseBE.UnitTests;
using static CrabSenseBE.UnitTests.AuthorizationFixtureExtensions;

namespace CrabSenseBE.UnitTests.Application;

public sealed class HarvestAssignmentServiceTests
{
    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task CreateAssignment_RequiresAiReviewButAllowsRearingLimit(bool rearingLimit, bool markAi)
    {
        var now = DateTimeOffset.UtcNow;
        var fixture = new Fixture(HarvestAssignmentStatus.Assigned, 1, timeProvider: new FixedClock(now));
        fixture.UseManager();
        var crab = Assert.Single(fixture.Crabs);
        fixture.Lines.Clear();
        var tasks = new List<HarvestAssignment>();
        fixture.UnitOfWork.Setup(x => x.HarvestAssignments).Returns(CreateRepository(tasks).Object);
        if (rearingLimit) crab.StockedAt = now.UtcDateTime.AddDays(-46);
        fixture.Alerts.Add(new Alert
        {
            IncidentType = "crab_molting", SourceType = "Box", SourceId = crab.BoxId!.Value.ToString("D"),
            ReviewCrabId = crab.Id, CreatedAt = now.UtcDateTime.AddMinutes(-20), Status = AlertStatus.Active
        });
        var request = new CreateHarvestAssignmentRequest(fixture.Assignment.FarmingAreaId,
            fixture.StaffAccount.Id, [crab.Id], MoltCrabIds: markAi ? [crab.Id] : null, RearingLimit: rearingLimit);

        if (rearingLimit)
        {
            await fixture.Service.CreateAssignmentAsync(request);
            Assert.Equal(now.UtcDateTime.AddHours(3), Assert.Single(Assert.Single(tasks).Lines).MoltDeadlineUtc);
            return;
        }

        var error = await Assert.ThrowsAsync<AppException>(() => fixture.Service.CreateAssignmentAsync(request));
        Assert.Equal(409, error.StatusCode);
        Assert.Contains("Manager xác nhận", error.Message);
        Assert.Empty(tasks);
    }

    [Theory]
    [InlineData("missing", false)]
    [InlineData("closed", false)]
    [InlineData("expired", false)]
    [InlineData("other-area", false)]
    [InlineData("missing", true)]
    public async Task CreateAssignment_RequiresOpenLotInSameArea(string condition, bool selfPerform)
    {
        var fixture = new Fixture(HarvestAssignmentStatus.Assigned, 1);
        fixture.UseManager();
        var lot = Assert.Single(fixture.FrozenLots);
        switch (condition)
        {
            case "missing": fixture.FrozenLots.Clear(); break;
            case "closed": lot.IsOpenForInbound = false; break;
            case "expired": lot.ExpiryDate = DateTime.UtcNow.AddDays(-2); break;
            case "other-area": lot.FarmingAreaId = Guid.NewGuid(); break;
        }

        var tasks = new List<HarvestAssignment>();
        fixture.UnitOfWork.Setup(x => x.HarvestAssignments).Returns(CreateRepository(tasks).Object);
        var request = new CreateHarvestAssignmentRequest(
            fixture.Assignment.FarmingAreaId, fixture.StaffAccount.Id,
            [fixture.Crabs[0].Id], SelfPerform: selfPerform);

        var error = await Assert.ThrowsAsync<AppException>(
            () => fixture.Service.CreateAssignmentAsync(request));

        Assert.Equal(409, error.StatusCode);
        Assert.Contains("lô cấp đông", error.Message);
        Assert.Empty(tasks);
    }

    [Fact]
    public async Task AssignmentNames_UseStoredNameWhenEarlierTaskIsAbsent()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.Assigned, 1);
        var task = fixture.Assignment;
        task.CreatedAt = new DateTime(2026, 12, 25, 17, 32, 30, DateTimeKind.Utc);
        task.DisplayName = "Thu hoạch cua – 26/12/2026 00:32 #02";
        fixture.UnitOfWork.Setup(x => x.HarvestAssignments)
            .Returns(CreateRepository(new List<HarvestAssignment> { task }).Object);

        var result = await fixture.Service.GetAssignmentsAsync();

        Assert.Equal("Thu hoạch cua – 26/12/2026 00:32 #02",
            Assert.Single(result.Data!).DisplayName);
    }

    [Theory]
    [InlineData("26/12/2026 00:32 #02")]
    [InlineData("ha-match")]
    public async Task AssignmentSearch_FiltersBeforePagination(string search)
    {
        var fixture = new Fixture(HarvestAssignmentStatus.Assigned, 1);
        var task = fixture.Assignment;
        task.AssignmentCode = "HA-MATCH";
        task.DisplayName = "Thu hoạch cua – 26/12/2026 00:32 #02";
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.HarvestAssignments.AddRange(task, new HarvestAssignment
        {
            AssignmentCode = "HA-NEWER",
            DisplayName = "Thu hoạch cua – 26/12/2026 00:33",
            FarmingAreaId = task.FarmingAreaId,
            AssignedToUserId = task.AssignedToUserId,
            CreatedAt = task.CreatedAt.AddMinutes(1)
        });
        await db.SaveChangesAsync();
        var repository = CreateRepository(new List<HarvestAssignment> { task });
        repository.Setup(x => x.Query()).Returns(db.HarvestAssignments);
        fixture.UnitOfWork.Setup(x => x.HarvestAssignments).Returns(repository.Object);

        var result = await fixture.Service.GetAssignmentsAsync(page: 1, pageSize: 1, search: search);

        Assert.Equal(task.Id, Assert.Single(result.Data!).Id);
    }

    [Theory]
    [InlineData(899, true, false)]   // 14:59 không thể giao, kể cả đã xác nhận.
    [InlineData(900, false, false)]
    [InlineData(900, true, true)]    // Đúng 15 phút vẫn được giao khẩn cấp.
    [InlineData(1800, false, false)]
    [InlineData(1800, true, true)]   // Đúng 30 phút vẫn phải xác nhận.
    [InlineData(1801, false, true)]
    public async Task Reassign_ExactDeadlineBoundariesKeepOriginalDeadline(int seconds, bool confirm, bool allowed)
    {
        var now = DateTimeOffset.UtcNow;
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, 1, timeProvider: new FixedClock(now));
        var line = Assert.Single(fixture.Lines);
        var original = now.UtcDateTime.AddSeconds(seconds);
        line.MoltDeadlineUtc = original;
        var previous = fixture.Assignment.AssignedToUserId;
        var replacement = fixture.AddReplacementStaff();
        fixture.UseManager();
        var request = new ReassignHarvestAssignmentRequest(replacement, "Đổi ca", ConfirmUrgent: confirm);
        if (allowed)
            await fixture.Service.ReassignAssignmentAsync(fixture.Assignment.Id, request);
        else
        {
            var error = await Assert.ThrowsAsync<AppException>(() =>
                fixture.Service.ReassignAssignmentAsync(fixture.Assignment.Id, request));
            Assert.Equal(409, error.StatusCode);
            Assert.Contains(seconds < 900 ? "Không đủ thời gian" : "xác nhận", error.Message);
        }
        Assert.Equal(allowed ? replacement : previous, fixture.Assignment.AssignedToUserId);
        Assert.Equal(original, line.MoltDeadlineUtc);
    }

    [Theory]
    [InlineData(19, false)]
    [InlineData(20, true)]
    public async Task CreateAssignment_ProtectsExistingWorkWhenNewDeadlinesDiffer(int oldMinutes, bool allowed)
    {
        var now = DateTimeOffset.UtcNow;
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, 4, timeProvider: new FixedClock(now));
        fixture.UseManager();
        // Giữ hai cua đang làm. Hai cua mới được chọn theo thứ tự ngược deadline.
        fixture.Lines.RemoveRange(2, 2);
        fixture.Lines[0].MoltDeadlineUtc = now.UtcDateTime.AddMinutes(16);
        fixture.Lines[1].MoltDeadlineUtc = now.UtcDateTime.AddMinutes(oldMinutes);
        fixture.Assignment.DisplayName = "Thu hoạch cua – " +
            now.UtcDateTime.AddHours(7).ToString("dd/MM/yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        var tasks = new List<HarvestAssignment> { fixture.Assignment };
        fixture.UnitOfWork.Setup(x => x.HarvestAssignments).Returns(CreateRepository(tasks).Object);
        var incoming = fixture.Crabs.Skip(2).ToArray();
        for (var i = 0; i < incoming.Length; i++)
            fixture.Alerts.Add(new Alert { IncidentType = "crab_molting", SourceType = "Box",
                SourceId = incoming[i].BoxId!.Value.ToString("D"), Status = AlertStatus.Resolved,
                CreatedAt = now.UtcDateTime.AddHours(-3).AddMinutes(i == 0 ? 45 : 15), ReviewCrabId = incoming[i].Id, ResolutionReason = "Molt confirmed", ResolvedBy = Guid.NewGuid(), ResolvedAt = now.UtcDateTime });
        var ids = incoming.Select(x => x.Id).ToArray();
        var request = new CreateHarvestAssignmentRequest(fixture.Assignment.FarmingAreaId,
            fixture.StaffAccount.Id, ids, ConfirmUrgent: true, MoltCrabIds: ids);
        // EDF hoàn thành ở phút 10, 15, 20, 25. Việc cũ hạn phút 19 sẽ bị trễ.
        if (allowed)
        {
            await fixture.Service.CreateAssignmentAsync(request);
            Assert.Equal(2, tasks.Count);
            Assert.Equal(2, tasks.Last().Lines.Count);
            Assert.Equal(fixture.Assignment.DisplayName + " #02", tasks.Last().DisplayName);
        }
        else
        {
            var error = await Assert.ThrowsAsync<AppException>(() => fixture.Service.CreateAssignmentAsync(request));
            Assert.Contains("BOX-4", error.Message);
            Assert.DoesNotContain("BOX-3", error.Message);
            Assert.Single(tasks); // Không tự ý giao một phần.
        }
        Assert.Equal(now.UtcDateTime.AddMinutes(oldMinutes), fixture.Lines[1].MoltDeadlineUtc);
    }

    [Fact]
    public async Task CompleteAssignment_HarvestedAndExpiredCreatesPartialVoucher()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, 2);
        var harvested = fixture.Lines[0];
        var expired = fixture.Lines[1];
        harvested.MoltDeadlineUtc = DateTime.UtcNow.AddMinutes(20);
        expired.MoltDeadlineUtc = DateTime.UtcNow.AddMinutes(-1);
        await fixture.Service.SubmitAssignmentResultsAsync(fixture.Assignment.Id, new([
            new HarvestAssignmentResultRequest(harvested.Id, HarvestAssignmentOutcome.Harvested,
                WeightGram: 200, CarapaceLengthMm: 75, CarapaceWidthMm: 72,
                HarvestedAt: DateTimeOffset.UtcNow, PhotoUrls: fixture.UploadedPhotosFor(harvested, 1))
        ]));
        // Staff chốt trực tiếp. Dòng hết hạn không được đưa vào phiếu thu hoạch.
        var result = await fixture.Service.CompleteAssignmentAsync(fixture.Assignment.Id, new());
        Assert.Equal("PartiallyCompleted", result.Data!.AssignmentStatus);
        Assert.Equal(HarvestAssignmentStatus.PartiallyCompleted, fixture.Assignment.Status);
        Assert.Equal(HarvestAssignmentLineStatus.Expired, expired.Status);
        Assert.Equal(HarvestAssignmentLineStatus.Harvested, harvested.Status);
        Assert.Equal(harvested.Id, Assert.Single(Assert.Single(fixture.Vouchers).Lines).HarvestAssignmentLineId);
    }

    [Theory]
    [InlineData(5, true, false)]
    [InlineData(15, false, false)]
    [InlineData(15, true, true)]
    [InlineData(30, false, false)]
    [InlineData(30, true, true)]
    [InlineData(25, false, false)]
    [InlineData(25, true, true)]
    [InlineData(65, false, true)]
    public async Task MoltAssignmentUsesOriginalAlert(int remaining, bool confirm, bool allowed)
    {
        // Dùng chung mốc thời gian khi tạo cảnh báo và khi kiểm tra phân công.
        var now = DateTimeOffset.UtcNow;
        var fixture = new Fixture(HarvestAssignmentStatus.Assigned, lineCount: 1, timeProvider: new FixedClock(now));
        var crab = Assert.Single(fixture.Crabs);
        fixture.Lines.Clear();
        fixture.UseManager();
        var assignments = new List<HarvestAssignment>();
        fixture.UnitOfWork.Setup(x => x.HarvestAssignments).Returns(CreateRepository(assignments).Object);
        var first = now.UtcDateTime.AddMinutes(remaining - 180);
        foreach (var at in new[] { first, first.AddMinutes(1) })
            fixture.Alerts.Add(new Alert { IncidentType = "crab_molting", SourceType = "Box",
                SourceId = crab.BoxId!.Value.ToString("D"), CreatedAt = at, Status = at == first ? AlertStatus.Resolved : AlertStatus.Active,
                ReviewCrabId = crab.Id, ResolutionReason = at == first ? "Molt confirmed" : null,
                ResolvedBy = Guid.NewGuid(), ResolvedAt = now.UtcDateTime });
        var req = new CreateHarvestAssignmentRequest(fixture.Assignment.FarmingAreaId,
            fixture.StaffAccount.Id, [crab.Id], ConfirmUrgent: confirm, MoltCrabIds: [crab.Id]);
        if (!allowed)
        {
            await Assert.ThrowsAsync<AppException>(() => fixture.Service.CreateAssignmentAsync(req));
            Assert.Empty(assignments);
            return;
        }
        await fixture.Service.CreateAssignmentAsync(req);
        Assert.Equal(first.AddHours(3), Assert.Single(Assert.Single(assignments).Lines).MoltDeadlineUtc);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ManagerCanCompleteSelfAssignedOrTakenOverHarvest(bool selfPerform)
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 1);
        var crab = Assert.Single(fixture.Crabs);
        var assignment = fixture.Assignment;
        fixture.UseManager();
        if (selfPerform)
        {
            fixture.Lines.Clear();
            var assignments = new List<HarvestAssignment>();
            fixture.UnitOfWork.Setup(x => x.HarvestAssignments)
                .Returns(CreateRepository(assignments).Object);
            await fixture.Service.CreateAssignmentAsync(new CreateHarvestAssignmentRequest(
                assignment.FarmingAreaId, Guid.NewGuid(), [crab.Id], SelfPerform: true));
            assignment = Assert.Single(assignments);
            fixture.Lines.Add(Assert.Single(assignment.Lines));
            Assert.Equal(fixture.OriginalManagerId, assignment.AssignedByUserId);
        }
        else
        {
            await fixture.Service.TakeOverAssignmentAsync(assignment.Id, new("Staff vắng mặt"));
            Assert.Equal(fixture.OriginalManagerId, assignment.AssignedByUserId);
            fixture.UseStaff();
            var forbidden = await Assert.ThrowsAsync<AppException>(() =>
                fixture.Service.AcceptAssignmentAsync(assignment.Id));
            Assert.Equal(403, forbidden.StatusCode);
            fixture.UseManager();
        }

        Assert.Equal(fixture.OriginalManagerId, assignment.AssignedToUserId);
        Assert.Equal(HarvestAssignmentStatus.Assigned, assignment.Status);
        await fixture.Service.AcceptAssignmentAsync(assignment.Id);
        var line = Assert.Single(fixture.Lines);
        await fixture.Service.SubmitAssignmentResultsAsync(assignment.Id, new([
            new(line.Id, HarvestAssignmentOutcome.Harvested, WeightGram: 200,
                IsSoftshell: true, CarapaceLengthMm: 75, CarapaceWidthMm: 72,
                HarvestedAt: DateTimeOffset.UtcNow, MoltConfirmed: true)
        ]));
        await fixture.Service.CompleteAssignmentAsync(assignment.Id, new());

        Assert.Equal(HarvestAssignmentStatus.Completed, assignment.Status);
        Assert.Equal(fixture.OriginalManagerId, line.CheckedByUserId);
        Assert.Equal("softshell", crab.MoltingStage);
        Assert.True(Assert.Single(Assert.Single(fixture.Vouchers).Lines).IsSoftshell);
        Assert.Single(fixture.FrozenCrabItems);
        var detail = (await fixture.Service.GetAssignmentByIdAsync(assignment.Id)).Data!;
        Assert.Contains(detail.WorkflowAudit!, entry =>
            entry.Action == (selfPerform ? "self-assigned" : "taken-over"));
        Assert.Equal(fixture.OriginalManagerId,
            Assert.Single(detail.WorkflowAudit!, entry => entry.Action == "completed").ActorId);
    }

    [Fact]
    public async Task ManagerCannotTakeOverAfterStaffRecordsAnOutcome()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 1);
        fixture.Lines[0].Outcome = HarvestAssignmentOutcome.ContinueRaising;
        fixture.UseManager();

        var error = await Assert.ThrowsAsync<AppException>(() =>
            fixture.Service.TakeOverAssignmentAsync(fixture.Assignment.Id, new("Staff vắng mặt")));

        Assert.Equal(409, error.StatusCode);
        Assert.Equal(fixture.StaffAccount.Id, fixture.Assignment.AssignedToUserId);
    }

    [Fact]
    public async Task TakenOverAssignment_RecordsMortalityOnlyForTheNewAssignee()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 1);
        var crab = Assert.Single(fixture.Crabs);
        fixture.UnitOfWork.Setup(x => x.GetCrabWithDetailsAsync(crab.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(crab);
        var userId = fixture.OriginalManagerId;
        var current = new Mock<ICurrentUserService>();
        current.Setup(x => x.UserId).Returns(() => userId);
        current.Setup(x => x.IsAuthenticated).Returns(true);
        var mortality = new MortalityService(fixture.UnitOfWork.Object, current.Object);
        var request = new RecordMortalityRequest(crab.Id, null, MortalityCause.Unknown, null,
            HarvestAssignmentId: fixture.Assignment.Id);

        fixture.UseManager();
        var denied = await Assert.ThrowsAsync<AppException>(() => mortality.RecordMortalityAsync(userId, request));
        Assert.Equal(403, denied.StatusCode);
        await fixture.Service.TakeOverAssignmentAsync(fixture.Assignment.Id, new("Staff vắng mặt"));
        await fixture.Service.AcceptAssignmentAsync(fixture.Assignment.Id);

        userId = fixture.StaffAccount.Id;
        denied = await Assert.ThrowsAsync<AppException>(() => mortality.RecordMortalityAsync(userId, request));
        Assert.Equal(403, denied.StatusCode);
        Assert.Empty(fixture.MortalityRecords);

        userId = fixture.OriginalManagerId;
        var first = await mortality.RecordMortalityAsync(userId, request);
        var retry = await mortality.RecordMortalityAsync(userId, request);
        Assert.Equal(first.Id, retry.Id);
        Assert.Single(fixture.MortalityRecords);

        var line = Assert.Single(fixture.Lines);
        await fixture.Service.SubmitAssignmentResultsAsync(fixture.Assignment.Id,
            new([new(line.Id, HarvestAssignmentOutcome.Died, PhotoUrls: fixture.UploadedPhotosFor(line))]));
        await fixture.Service.CompleteAssignmentAsync(fixture.Assignment.Id, new());
        Assert.Equal(HarvestAssignmentStatus.Completed, fixture.Assignment.Status);
        Assert.Empty(fixture.Vouchers);
    }

    [Fact]
    public async Task AssignmentDetail_ResolvesHistoricalNamesForInactiveStaff()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.Completed, lineCount: 1);
        fixture.UseManager();
        fixture.StaffAccount.IsActive = false;
        fixture.Lines[0].CheckedByUserId = fixture.StaffAccount.Id;
        fixture.Assignment.WorkflowAuditJson = System.Text.Json.JsonSerializer.Serialize(new[]
        {
            new { At = DateTime.UtcNow, ActorId = fixture.StaffAccount.Id, Action = "completed" }
        });

        var result = await fixture.Service.GetAssignmentByIdAsync(fixture.Assignment.Id);

        var detail = Assert.IsType<HarvestAssignmentDetailDto>(result.Data);
        Assert.Equal("Test Manager", detail.AssignedByName);
        Assert.Equal("Test Staff", detail.AssignedToName);
        Assert.Equal("Test Staff", Assert.Single(detail.Lines).CheckedByName);
        Assert.Equal("Test Staff", Assert.Single(detail.WorkflowAudit!).ActorName);
    }

    [Fact]
    public async Task GetAiCandidates_ReturnsOnlyAliveCrabs()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 2);
        fixture.UseManager();
        foreach (var line in fixture.Lines)
            line.Status = HarvestAssignmentLineStatus.Harvested;

        var aliveCrab = fixture.Crabs[0];
        var moltingCrab = fixture.Crabs[1];
        moltingCrab.Status = CrabStatus.Molting;

        foreach (var crab in fixture.Crabs)
        {
            fixture.AiDetections.Add(new AiDetection
            {
                CrabId = crab.Id,
                FarmingAreaId = fixture.Assignment.FarmingAreaId,
                InferenceJobId = Guid.NewGuid(),
                DetectionType = "molting",
                Confidence = 0.9m,
                ModelVersion = "model-v1",
                Status = "completed",
                DetectedAt = DateTime.UtcNow
            });
        }

        var result = await fixture.Service.GetAiCandidatesAsync(
            fixture.Assignment.FarmingAreaId);

        Assert.True(result.Success);
        var candidate = Assert.Single(result.Data!);
        Assert.Equal(aliveCrab.Id, candidate.CrabId);
    }

    [Fact]
    public async Task GetAiCandidates_ExpandsBoxLevelMoltingDetectionToAliveCrabsInThatBox()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 2);
        fixture.UseManager();
        foreach (var line in fixture.Lines)
            line.Status = HarvestAssignmentLineStatus.Harvested;

        var detectedBoxId = fixture.Crabs[0].BoxId!.Value;
        var additionalCrab = new Crab
        {
            Id = Guid.NewGuid(),
            Code = "CRAB-EXTRA",
            Status = CrabStatus.Alive,
            Condition = CrabCondition.Normal,
            StockedAt = DateTime.UtcNow.AddDays(-10),
            BoxId = detectedBoxId
        };
        var nonAliveCrab = new Crab
        {
            Id = Guid.NewGuid(),
            Code = "CRAB-MOLTING",
            Status = CrabStatus.Molting,
            Condition = CrabCondition.Normal,
            StockedAt = DateTime.UtcNow.AddDays(-10),
            BoxId = detectedBoxId
        };
        fixture.Crabs.Add(additionalCrab);
        fixture.Crabs.Add(nonAliveCrab);

        var detection = new AiDetection
        {
            BoxId = detectedBoxId,
            FarmingAreaId = fixture.Assignment.FarmingAreaId,
            InferenceJobId = Guid.NewGuid(),
            DetectionType = "molt",
            Confidence = 0.9m,
            ModelVersion = "model-v1",
            Status = "completed",
            DetectedAt = DateTime.UtcNow
        };
        fixture.AiDetections.Add(detection);

        var result = await fixture.Service.GetAiCandidatesAsync(
            fixture.Assignment.FarmingAreaId);

        Assert.True(result.Success);
        Assert.Equal(
            new HashSet<Guid> { fixture.Crabs[0].Id, additionalCrab.Id },
            result.Data!.Select(candidate => candidate.CrabId).ToHashSet());
        Assert.All(result.Data!, candidate =>
        {
            Assert.True(candidate.IsBoxLevelMoltingDetection);
            Assert.Equal(detection.Id, candidate.DetectionId);
        });
    }

    [Theory]
    [InlineData(AlertStatus.Resolved, false)]
    [InlineData(AlertStatus.Active, true)]
    public async Task GetAiCandidates_FallbackDoesNotReviveClosedMoltingAlert(
        AlertStatus status, bool expectedCandidate)
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 1);
        fixture.UseManager();
        fixture.Lines[0].Status = HarvestAssignmentLineStatus.Harvested;
        var boxId = fixture.Crabs[0].BoxId!.Value;
        fixture.AiDetections.Add(new AiDetection
        {
            BoxId = boxId,
            FarmingAreaId = fixture.Assignment.FarmingAreaId,
            DetectionType = "molt",
            Status = "completed",
            ModelVersion = "model-v1",
            DetectedAt = DateTime.UtcNow
        });
        fixture.Alerts.Add(new Alert
        {
            IncidentType = "crab_molting", SourceType = "Box",
            SourceId = boxId.ToString("D"), Status = status
        });

        var result = await fixture.Service.GetAiCandidatesAsync(fixture.Assignment.FarmingAreaId);

        Assert.Equal(expectedCandidate, result.Data!.Any());
        if (expectedCandidate)
            Assert.Equal(fixture.Alerts.Single().CreatedAt.AddHours(3),
                Assert.Single(result.Data!).MoltingReviewExpiresAt);
    }

    [Fact]
    public async Task GetAiCandidates_ExpandsMoltingDetectionLinkedToCrabToOtherAliveCrabsInBox()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 2);
        fixture.UseManager();
        foreach (var line in fixture.Lines)
            line.Status = HarvestAssignmentLineStatus.Harvested;

        var detectedCrab = fixture.Crabs[0];
        var detectedBoxId = detectedCrab.BoxId!.Value;
        detectedCrab.Status = CrabStatus.Molting;
        fixture.Crabs[1].BoxId = detectedBoxId;

        fixture.AiDetections.Add(new AiDetection
        {
            CrabId = detectedCrab.Id,
            BoxId = detectedBoxId,
            FarmingAreaId = fixture.Assignment.FarmingAreaId,
            InferenceJobId = Guid.NewGuid(),
            DetectionType = "molt",
            Confidence = 0.9m,
            ModelVersion = "model-v1",
            Status = "completed",
            DetectedAt = DateTime.UtcNow
        });

        var result = await fixture.Service.GetAiCandidatesAsync(
            fixture.Assignment.FarmingAreaId);

        Assert.True(result.Success);
        var candidate = Assert.Single(result.Data!);
        Assert.Equal(fixture.Crabs[1].Id, candidate.CrabId);
        Assert.True(candidate.IsBoxLevelMoltingDetection);
    }

    [Fact]
    public async Task GetAiCandidates_LaterNonMoltingBoxDetectionClearsBoxLevelCandidates()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 2);
        fixture.UseManager();
        foreach (var line in fixture.Lines)
            line.Status = HarvestAssignmentLineStatus.Harvested;

        var boxId = fixture.Crabs[0].BoxId!.Value;
        fixture.AiDetections.Add(new AiDetection
        {
            BoxId = boxId,
            FarmingAreaId = fixture.Assignment.FarmingAreaId,
            InferenceJobId = Guid.NewGuid(),
            DetectionType = "molt",
            ModelVersion = "model-v1",
            Status = "completed",
            DetectedAt = DateTime.UtcNow.AddMinutes(-1)
        });
        fixture.AiDetections.Add(new AiDetection
        {
            BoxId = boxId,
            FarmingAreaId = fixture.Assignment.FarmingAreaId,
            InferenceJobId = Guid.NewGuid(),
            DetectionType = "no_detection",
            ModelVersion = "model-v1",
            Status = "completed",
            DetectedAt = DateTime.UtcNow
        });

        var result = await fixture.Service.GetAiCandidatesAsync(
            fixture.Assignment.FarmingAreaId);

        Assert.True(result.Success);
        Assert.Empty(result.Data!);
    }

    [Fact]
    public async Task AcceptAssignment_MovesAssignmentAndLinesToInProgress()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.Assigned, lineCount: 1);

        await fixture.Service.AcceptAssignmentAsync(fixture.Assignment.Id);

        Assert.Equal(HarvestAssignmentStatus.InProgress, fixture.Assignment.Status);
        Assert.NotNull(fixture.Assignment.StartedAt);
        Assert.All(fixture.Lines, line =>
            Assert.Equal(HarvestAssignmentLineStatus.InProgress, line.Status));
        fixture.UnitOfWork.Verify(
            x => x.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Once);
    }


    [Fact]
    public async Task CreateAssignment_RejectsDeadCrab()
    {
        var managerId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var areaId = Guid.NewGuid();

        var administrator =
            CreateAdministrator(Guid.NewGuid());

        var manager = new AppUser
        {
            Id = managerId,
            Role = UserRole.FarmManager,
            IsActive = true,
            FullName = "Manager",
            OwningFarmAdministratorId = administrator.Id
        };

        var staff = new AppUser
        {
            Id = staffId,
            Role = UserRole.FarmStaff,
            IsActive = true,
            FullName = "Staff",
            OwningFarmAdministratorId = administrator.Id
        };

        var crab = new Crab
        {
            Id = Guid.NewGuid(),
            Code = "CRAB-DEAD",
            Status = CrabStatus.Dead,
            StockedAt = DateTime.UtcNow.AddDays(-10)
        };

        var currentUser = new Mock<ICurrentUserService>();

        currentUser.Setup(x => x.UserId)
            .Returns(managerId);

        currentUser.Setup(x => x.IsAuthenticated)
            .Returns(true);

        var unitOfWork = new Mock<IUnitOfWork>();

        unitOfWork.SetupAuthorizationGraph(
            users: new[]
            {
            administrator,
            manager,
            staff
            },
            areas: new[]
            {
            CreateOwnedArea(areaId, administrator)
            },
            managers: new[]
            {
            CreateManagerAssignment(
                managerId,
                areaId,
                administrator.Id)
            },
            staff: new[]
            {
            new FarmStaffAssignment
            {
                Id = Guid.NewGuid(),
                StaffUserId = staffId,
                ManagerUserId = managerId,
                FarmingAreaId = areaId,
                AssignedByUserId = administrator.Id
            }
            });

        unitOfWork.Setup(x => x.Crabs)
            .Returns(CreateRepository(
                new List<Crab> { crab }).Object);

        unitOfWork.Setup(x => x.FrozenLots).Returns(CreateRepository(
            new List<FrozenLot>
            {
                new()
                {
                    FarmingAreaId = areaId,
                    IsOpenForInbound = true,
                    FrozenDate = DateTime.UtcNow.Date,
                    ExpiryDate = DateTime.UtcNow.Date.AddMonths(6)
                }
            }).Object);

        var service = new HarvestAssignmentService(
        unitOfWork.Object,
        currentUser.Object,
        new HarvestRecorder(
            unitOfWork.Object,
            currentUser.Object),
        Mock.Of<INotificationService>());

        var request = new CreateHarvestAssignmentRequest(
            areaId,
            staffId,
            [crab.Id]);

        var error = await Assert.ThrowsAsync<AppException>(() =>
            service.CreateAssignmentAsync(request));
        Assert.Equal(409, error.StatusCode);
        Assert.Contains(crab.Code, error.Message);
    }

    [Fact]
    public async Task MoltingCrab_CanBeAssignedAcceptedAndHarvested()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.Assigned, lineCount: 1);
        var crab = Assert.Single(fixture.Crabs);
        crab.Status = CrabStatus.Molting;
        crab.MoltingStartedAt = DateTime.UtcNow.AddMinutes(-10);
        fixture.Lines.Clear();
        var assignments = new List<HarvestAssignment>();
        fixture.UnitOfWork.Setup(x => x.HarvestAssignments)
            .Returns(CreateRepository(assignments).Object);

        fixture.UseManager();
        await fixture.Service.CreateAssignmentAsync(new CreateHarvestAssignmentRequest(
            fixture.Assignment.FarmingAreaId, fixture.StaffAccount.Id, [crab.Id]));

        var assignment = Assert.Single(assignments);
        var line = Assert.Single(assignment.Lines);
        Assert.Equal(crab.Id, line.CrabId);
        Assert.Equal(CrabStatus.Molting, crab.Status);
        fixture.Lines.Add(line); // EF persists the new assignment's child rows.
        fixture.Notifications.Verify(n => n.NotifyAsync(
                NotificationTypeCodes.AssignmentAssigned, It.IsAny<string>(), null,
                assignment.FarmingAreaId, null, It.IsAny<IReadOnlyDictionary<string, string?>?>(),
                It.IsAny<CancellationToken>(),
                It.Is<IReadOnlyCollection<Guid>?>(ids =>
                    ids != null && ids.Count == 1 && ids.Contains(fixture.StaffAccount.Id))),
            Times.Once);

        fixture.UseStaff();
        await fixture.Service.AcceptAssignmentAsync(assignment.Id);
        await fixture.Service.SubmitAssignmentResultsAsync(assignment.Id,
            new SubmitHarvestAssignmentResultsRequest(
            [
                new HarvestAssignmentResultRequest(
                    AssignmentLineId: line.Id,
                    Outcome: HarvestAssignmentOutcome.Harvested,
                    WeightGram: 350,
                    Grade: "M",
                    CarapaceLengthMm: 72,
                    CarapaceWidthMm: 85,
                    HarvestedAt: DateTimeOffset.UtcNow,
                    PhotoUrls: fixture.UploadedPhotosFor(line),
                    MoltConfirmed: true)
            ]));
        Assert.Equal(CrabStatus.Molting, crab.Status);

        await fixture.Service.CompleteAssignmentAsync(assignment.Id,
            new CompleteHarvestAssignmentRequest("Thu hoạch sau khi lột"));
        Assert.Equal(HarvestAssignmentStatus.Completed, assignment.Status);
        Assert.Equal(CrabStatus.Harvested, crab.Status);
        Assert.Equal(crab.Id, Assert.Single(fixture.MoltingRecords).CrabId);
        Assert.Single(fixture.Vouchers);
        Assert.Equal("PendingInbound", Assert.Single(fixture.FrozenCrabItems).StockState);
        VerifyCompletionNotification(fixture, assignment);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    public async Task StaffHarvest_RequiresOneToThreeUploadedPhotos(int count, bool accepted)
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 1);
        var line = fixture.Lines[0];
        var request = new SubmitHarvestAssignmentResultsRequest(
        [
            new HarvestAssignmentResultRequest(
                AssignmentLineId: line.Id,
                Outcome: HarvestAssignmentOutcome.Harvested,
                WeightGram: 200,
                CarapaceLengthMm: 75,
                CarapaceWidthMm: 72,
                HarvestedAt: DateTimeOffset.UtcNow,
                PhotoUrls: fixture.UploadedPhotosFor(line, count))
        ]);

        if (!accepted)
        {
            var error = await Assert.ThrowsAsync<AppException>(() =>
                fixture.Service.SubmitAssignmentResultsAsync(fixture.Assignment.Id, request));
            Assert.Equal(400, error.StatusCode);
            Assert.Contains("ảnh thu hoạch", error.Message);
            Assert.Null(line.Outcome);
            return;
        }

        await fixture.Service.SubmitAssignmentResultsAsync(fixture.Assignment.Id, request);
        // Khi sửa kết quả, ảnh đã lưu vẫn đáp ứng yêu cầu nếu payload không thay ảnh.
        await fixture.Service.SubmitAssignmentResultsAsync(fixture.Assignment.Id,
            new([request.Lines.Single() with { PhotoUrls = null }]));
        await fixture.Service.CompleteAssignmentAsync(fixture.Assignment.Id, new CompleteHarvestAssignmentRequest());
        var harvestLine = Assert.Single(Assert.Single(fixture.Vouchers).Lines);
        Assert.Equal(count, JsonStringList.Parse(harvestLine.PhotoUrlsJson).Count);
    }

    [Fact]
    public async Task StaffHarvest_RejectsPhotoFromAnotherCrab()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 2);
        var request = new SubmitHarvestAssignmentResultsRequest(
        [
            new HarvestAssignmentResultRequest(
                AssignmentLineId: fixture.Lines[0].Id,
                Outcome: HarvestAssignmentOutcome.Harvested,
                WeightGram: 200,
                CarapaceLengthMm: 75,
                CarapaceWidthMm: 72,
                HarvestedAt: DateTimeOffset.UtcNow,
                PhotoUrls: fixture.UploadedPhotosFor(fixture.Lines[1]))
        ]);

        var error = await Assert.ThrowsAsync<AppException>(() =>
            fixture.Service.SubmitAssignmentResultsAsync(fixture.Assignment.Id, request));
        Assert.Equal(400, error.StatusCode);
        Assert.Contains("không thuộc con cua này", error.Message);
        Assert.Null(fixture.Lines[0].Outcome);
    }

    [Fact]
    public async Task StaffHarvest_CannotCompleteSavedResultWithoutPhoto()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 1);
        var line = fixture.Lines[0];
        line.Outcome = HarvestAssignmentOutcome.Harvested;
        line.HarvestWeightGram = 200;
        line.HarvestGrade = "XL";
        line.HarvestCarapaceLengthMm = 75;
        line.HarvestCarapaceWidthMm = 72;
        line.PendingHarvestedAt = DateTime.UtcNow;

        var error = await Assert.ThrowsAsync<AppException>(() =>
            fixture.Service.CompleteAssignmentAsync(fixture.Assignment.Id, new CompleteHarvestAssignmentRequest()));
        Assert.Equal(409, error.StatusCode);
        Assert.Contains("ít nhất 1 ảnh", error.Message);
        Assert.Empty(fixture.Vouchers);
    }

    [Fact]
    public async Task SubmitResults_RequiresReviewWhenSizeConfigurationChanges()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 1);
        var versions = new List<FarmHarvestSizeVersion>();
        fixture.UnitOfWork.Setup(x => x.FarmHarvestSizeVersions)
            .Returns(CreateRepository(versions).Object);
        var configuration = new HarvestSizeConfiguration(fixture.UnitOfWork.Object);
        var service = fixture.CreateService(configuration);
        var original = await configuration.CurrentAsync(fixture.Assignment.FarmingAreaId, default);

        var line = new HarvestAssignmentResultRequest(
            AssignmentLineId: fixture.Lines[0].Id,
            Outcome: HarvestAssignmentOutcome.Harvested,
            WeightGram: 125,
            CarapaceLengthMm: 72,
            CarapaceWidthMm: 85,
            HarvestedAt: DateTimeOffset.UtcNow,
            SizeConfigVersion: original.Version,
            PhotoUrls: fixture.UploadedPhotosFor(fixture.Lines[0]));
        var updated = await configuration.ApplyAsync(fixture.Assignment.FarmingAreaId,
            fixture.StaffAccount.Id, original.Version, new(70, 100, 130, 150, 200), default);

        var failure = await Assert.ThrowsAsync<AppException>(() => service.SubmitAssignmentResultsAsync(
            fixture.Assignment.Id, new([line])));
        Assert.Equal(409, failure.StatusCode);
        Assert.Null(fixture.Lines[0].HarvestGrade);
        Assert.Empty(fixture.Vouchers);

        await service.SubmitAssignmentResultsAsync(fixture.Assignment.Id,
            new([line with { SizeConfigVersion = updated.Version }]));
        Assert.Equal("M", fixture.Lines[0].HarvestGrade);
        Assert.Equal(updated.VersionId, fixture.Lines[0].SizeConfigVersionId);
    }

    [Fact]
    public async Task SubmitResults_SavesOutcomesWithoutCreatingVoucherOrChangingCrabStatus()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 2);

        var request = new SubmitHarvestAssignmentResultsRequest(
        [
            new HarvestAssignmentResultRequest(
                AssignmentLineId: fixture.Lines[0].Id,
                Outcome: HarvestAssignmentOutcome.Harvested,
                WeightGram: 350,
                Grade: "M",
                CarapaceLengthMm: 72,
                CarapaceWidthMm: 85,
                HarvestedAt: DateTimeOffset.UtcNow,
                PhotoUrls: fixture.UploadedPhotosFor(fixture.Lines[0])),
            new HarvestAssignmentResultRequest(
                AssignmentLineId: fixture.Lines[1].Id,
                Outcome: HarvestAssignmentOutcome.ContinueRaising,
                Reason: "Chưa đủ kích thước",
                MoltConfirmed: false,
                PhotoUrls: fixture.UploadedPhotosFor(fixture.Lines[1]))
        ]);

        await fixture.Service.SubmitAssignmentResultsAsync(
            fixture.Assignment.Id,
            request);

        Assert.Equal(
            HarvestAssignmentOutcome.Harvested,
            fixture.Lines[0].Outcome);
        Assert.Equal(350, fixture.Lines[0].HarvestWeightGram);
        Assert.Equal("XXL", fixture.Lines[0].HarvestGrade);
        Assert.Equal(72, fixture.Lines[0].HarvestCarapaceLengthMm);
        Assert.Equal(85, fixture.Lines[0].HarvestCarapaceWidthMm);
        Assert.NotNull(fixture.Lines[0].PendingHarvestedAt);

        Assert.Equal(
            HarvestAssignmentOutcome.ContinueRaising,
            fixture.Lines[1].Outcome);
        Assert.Equal(
            "Chưa đủ kích thước",
            fixture.Lines[1].EligibilityReason);

        Assert.All(fixture.Lines, line =>
            Assert.Equal(HarvestAssignmentLineStatus.InProgress, line.Status));
        Assert.All(fixture.Crabs, crab =>
            Assert.Equal(CrabStatus.Alive, crab.Status));

        Assert.Empty(fixture.Vouchers);
        fixture.VoucherRepository.Verify(
            repo => repo.AddAsync(
                It.IsAny<HarvestVoucher>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task SubmitResults_RejectsContinueRaisingAfter45DaysEvenWithMolt()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 1);
        fixture.Crabs[0].StockedAt = DateTime.UtcNow.AddDays(-46);
        // Cua từng lột vẫn phải thu hoạch khi đủ tuổi nuôi.
        fixture.Crabs[0].MoltedAt = DateTime.UtcNow.AddDays(-16);

        var request = new SubmitHarvestAssignmentResultsRequest(
        [
            new HarvestAssignmentResultRequest(
                AssignmentLineId: fixture.Lines[0].Id,
                Outcome: HarvestAssignmentOutcome.ContinueRaising,
                Reason: "Chưa lột",
                MoltConfirmed: false,
                PhotoUrls: fixture.UploadedPhotosFor(fixture.Lines[0]))
        ]);

        await Assert.ThrowsAsync<AppException>(() =>
            fixture.Service.SubmitAssignmentResultsAsync(
                fixture.Assignment.Id,
                request));

        Assert.Null(fixture.Lines[0].Outcome);
    }

    [Theory]
    [InlineData(-30)]
    [InlineData(1)]
    public async Task SubmitResults_RejectsHarvestOutsideStockingWindow(int days)
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 1);
        var request = new SubmitHarvestAssignmentResultsRequest(
        [
            new HarvestAssignmentResultRequest(
                AssignmentLineId: fixture.Lines[0].Id,
                Outcome: HarvestAssignmentOutcome.Harvested,
                WeightGram: 200, CarapaceWidthMm: 80, CarapaceLengthMm: 60,
                HarvestedAt: DateTimeOffset.UtcNow.AddDays(days))
        ]);
        await Assert.ThrowsAsync<AppException>(() =>
            fixture.Service.SubmitAssignmentResultsAsync(fixture.Assignment.Id, request));
        Assert.Null(fixture.Lines[0].Outcome);
        Assert.Empty(fixture.Vouchers);
        fixture.UnitOfWork.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CompleteAssignment_RejectsDeferredCrabWithChangedLocation()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 1);
        fixture.Lines[0].Outcome = HarvestAssignmentOutcome.ContinueRaising;
        fixture.Lines[0].EligibilityReason = "Chưa lột";
        fixture.Lines[0].BoxId = Guid.NewGuid();
        await Assert.ThrowsAsync<AppException>(() =>
            fixture.Service.CompleteAssignmentAsync(fixture.Assignment.Id, new CompleteHarvestAssignmentRequest()));
        Assert.Equal(HarvestAssignmentStatus.InProgress, fixture.Assignment.Status);
        Assert.Empty(fixture.Vouchers);
        fixture.UnitOfWork.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CompleteAssignment_RejectsDeferredTerminalCrab()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 1);
        fixture.Lines[0].Outcome = HarvestAssignmentOutcome.ContinueRaising;
        fixture.Lines[0].EligibilityReason = "Chưa lột";
        fixture.Crabs[0].Status = CrabStatus.Dead;
        await Assert.ThrowsAsync<AppException>(() =>
            fixture.Service.CompleteAssignmentAsync(fixture.Assignment.Id, new CompleteHarvestAssignmentRequest()));
        Assert.Equal(HarvestAssignmentStatus.InProgress, fixture.Assignment.Status);
        Assert.Empty(fixture.Vouchers);
        fixture.UnitOfWork.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CompleteAssignment_RejectsTaskWithUnprocessedCrabs()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 2);
        fixture.Lines[0].Outcome = HarvestAssignmentOutcome.ContinueRaising;
        fixture.Lines[0].EligibilityReason = "Chưa đủ kích thước";

        await Assert.ThrowsAsync<AppException>(() =>
            fixture.Service.CompleteAssignmentAsync(
                fixture.Assignment.Id,
                new CompleteHarvestAssignmentRequest()));

        Assert.Equal(HarvestAssignmentStatus.InProgress, fixture.Assignment.Status);
        Assert.Empty(fixture.Vouchers);
        fixture.UnitOfWork.Verify(
            x => x.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task CompleteAssignment_RejectsDeferredCrabThatPassed45DaysEvenWithMolt()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 1);
        fixture.Crabs[0].StockedAt = DateTime.UtcNow.AddDays(-46);
        // Cua từng lột vẫn phải thu hoạch khi đủ tuổi nuôi.
        fixture.Crabs[0].MoltedAt = DateTime.UtcNow.AddDays(-16);

        fixture.Lines[0].Outcome = HarvestAssignmentOutcome.ContinueRaising;
        fixture.Lines[0].EligibilityReason = "Chưa lột";
        fixture.Lines[0].PendingMoltConfirmed = false;

        await Assert.ThrowsAsync<AppException>(() =>
            fixture.Service.CompleteAssignmentAsync(
                fixture.Assignment.Id,
                new CompleteHarvestAssignmentRequest()));

        Assert.Equal(
            HarvestAssignmentStatus.InProgress,
            fixture.Assignment.Status);
        Assert.Empty(fixture.Vouchers);
    }

    [Fact]
    public async Task CompleteAssignment_DeferredWithoutMolt_LeavesCrabAliveWithoutMoltRecord()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 1);
        var crab = fixture.Crabs[0];
        var line = fixture.Lines[0];

        line.Outcome = HarvestAssignmentOutcome.ContinueRaising;
        line.EligibilityReason = "Chưa đủ kích thước";
        line.PendingMoltConfirmed = false;

        var result = await fixture.Service.CompleteAssignmentAsync(
            fixture.Assignment.Id,
            new CompleteHarvestAssignmentRequest());
        Assert.Equal(HarvestAssignmentStatus.Completed, fixture.Assignment.Status);
        Assert.Empty(fixture.Vouchers);
        Assert.Equal("Completed", result.Data!.AssignmentStatus);
        Assert.Equal(CrabStatus.Alive, crab.Status);
        Assert.Null(crab.MoltedAt);
        Assert.Empty(fixture.MoltingRecords);
        Assert.Equal(HarvestAssignmentLineStatus.Deferred, line.Status);
        Assert.Equal(HarvestAssignmentStatus.Completed, fixture.Assignment.Status);
    }

    [Fact]
    public async Task CompleteAssignment_DeferredWithConfirmedMolt_RecordsMoltAndLeavesCrabAlive()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 1);
        var crab = fixture.Crabs[0];
        var line = fixture.Lines[0];

        line.Outcome = HarvestAssignmentOutcome.ContinueRaising;
        line.EligibilityReason = "Đã lột, tiếp tục nuôi";
        line.PendingMoltConfirmed = true;
        line.CheckedAt = DateTime.UtcNow;

        var result = await fixture.Service.CompleteAssignmentAsync(
            fixture.Assignment.Id,
            new CompleteHarvestAssignmentRequest());
        Assert.Equal(HarvestAssignmentStatus.Completed, fixture.Assignment.Status);
        Assert.Equal(CrabStatus.Alive, crab.Status);
        Assert.Equal(CrabCondition.Normal, crab.Condition);
        Assert.NotNull(crab.MoltedAt);

        var moltRecord = Assert.Single(fixture.MoltingRecords);
        Assert.Equal(crab.Id, moltRecord.CrabId);
        Assert.Equal("success", moltRecord.Result);
        Assert.Equal("harvest-assignment", moltRecord.Source);

        Assert.Equal(HarvestAssignmentLineStatus.Deferred, line.Status);
        Assert.Equal(HarvestAssignmentStatus.Completed, fixture.Assignment.Status);
        Assert.Empty(fixture.Vouchers);
        Assert.Equal("Completed", result.Data!.AssignmentStatus);
    }

    [Theory]
    [InlineData("Dead", null)]
    [InlineData("Normal", "pre-molt")]
    public async Task SubmitResults_RejectsInvalidCurrentConditionAndStage(
        string currentCondition,
        string? currentStage)
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 1);
        var line = fixture.Lines[0];

        await Assert.ThrowsAsync<AppException>(() =>
            fixture.Service.SubmitAssignmentResultsAsync(
                fixture.Assignment.Id,
                new SubmitHarvestAssignmentResultsRequest(
                [
                    new HarvestAssignmentResultRequest(
                        AssignmentLineId: line.Id,
                        Outcome: HarvestAssignmentOutcome.ContinueRaising,
                        Reason: "Tiếp tục nuôi",
                        PhotoUrls: fixture.UploadedPhotosFor(line),
                        CurrentCondition: currentCondition,
                        CurrentMoltingStage: currentStage)
                ])));

        Assert.Null(line.Outcome);
        Assert.Null(line.PendingCondition);
        Assert.Null(line.PendingMoltingStage);
    }

    [Theory]
    [InlineData(HarvestAssignmentOutcome.ContinueRaising)]
    [InlineData(HarvestAssignmentOutcome.Died)]
    public async Task SubmitResults_RejectsMissingEvidence(HarvestAssignmentOutcome outcome)
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 1);
        var line = fixture.Lines[0];
        var error = await Assert.ThrowsAsync<AppException>(() =>
            fixture.Service.SubmitAssignmentResultsAsync(fixture.Assignment.Id,
                new([new(line.Id, outcome, Reason: "Lý do kiểm tra", PhotoUrls: [])])));

        Assert.Equal(400, error.StatusCode);
        Assert.Contains("ít nhất 1 ảnh minh chứng", error.Message);
        Assert.Null(line.Outcome);
    }

    [Fact]
    public async Task ContinueRaising_AppliesSubmittedConditionAndStageOnlyOnCompletion()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 1);
        var crab = fixture.Crabs[0];
        var line = fixture.Lines[0];
        var photos = fixture.UploadedPhotosFor(line);

        await fixture.Service.SubmitAssignmentResultsAsync(
            fixture.Assignment.Id,
            new SubmitHarvestAssignmentResultsRequest(
            [
                new HarvestAssignmentResultRequest(
                    AssignmentLineId: line.Id,
                    Outcome: HarvestAssignmentOutcome.ContinueRaising,
                    Reason: "Đã lột, tiếp tục nuôi",
                    MoltConfirmed: true,
                    CurrentCondition: "Premolt",
                    CurrentMoltingStage: "pre-molt",
                    PhotoUrls: photos)
            ]));

        Assert.Equal(CrabCondition.Normal, crab.Condition);
        Assert.Equal(string.Empty, crab.MoltingStage);
        Assert.Equal(CrabCondition.Premolt, line.PendingCondition);
        Assert.Equal("pre-molt", line.PendingMoltingStage);

        await fixture.Service.CompleteAssignmentAsync(
            fixture.Assignment.Id,
            new CompleteHarvestAssignmentRequest());

        Assert.Equal(CrabStatus.Alive, crab.Status);
        Assert.Equal(photos.ToArray(), JsonStringList.Parse(line.HarvestPhotoUrlsJson).ToArray());
        Assert.Equal(CrabCondition.Premolt, crab.Condition);
        Assert.Equal("pre-molt", crab.MoltingStage);

        var history = Assert.Single(fixture.UnitOfWork.Object
            .CrabStatusHistories.Query());
        Assert.Equal(CrabCondition.Normal, history.OldCondition);
        Assert.Equal(CrabCondition.Premolt, history.NewCondition);
        VerifyCompletionNotification(fixture, fixture.Assignment);
    }

    [Fact]
    public async Task ChangingConfirmedContinueRaisingToHarvestedClearsPendingMolt()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 1);
        var line = fixture.Lines[0];

        await fixture.Service.SubmitAssignmentResultsAsync(
            fixture.Assignment.Id,
            new SubmitHarvestAssignmentResultsRequest(
            [
                new HarvestAssignmentResultRequest(
                    AssignmentLineId: line.Id,
                    Outcome: HarvestAssignmentOutcome.ContinueRaising,
                    Reason: "Đã lột",
                    MoltConfirmed: true,
                    PhotoUrls: fixture.UploadedPhotosFor(line))
            ]));

        await fixture.Service.SubmitAssignmentResultsAsync(
            fixture.Assignment.Id,
            new SubmitHarvestAssignmentResultsRequest(
            [
                new HarvestAssignmentResultRequest(
                    AssignmentLineId: line.Id,
                    Outcome: HarvestAssignmentOutcome.Harvested,
                    WeightGram: 350,
                    Grade: "M",
                    CarapaceLengthMm: 72,
                    CarapaceWidthMm: 85,
                    HarvestedAt: DateTimeOffset.UtcNow,
                    PhotoUrls: fixture.UploadedPhotosFor(line),
                    MoltConfirmed: false)
            ]));

        Assert.False(line.PendingMoltConfirmed);

        await fixture.Service.CompleteAssignmentAsync(
            fixture.Assignment.Id,
            new CompleteHarvestAssignmentRequest());

        Assert.Empty(fixture.MoltingRecords);
    }

    [Fact]
    public async Task ChangingConfirmedContinueRaisingToDiedRequiresNewMoltConfirmation()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 1);
        var crab = fixture.Crabs[0];
        var line = fixture.Lines[0];

        await fixture.Service.SubmitAssignmentResultsAsync(
            fixture.Assignment.Id,
            new SubmitHarvestAssignmentResultsRequest(
            [
                new HarvestAssignmentResultRequest(
                    AssignmentLineId: line.Id,
                    Outcome: HarvestAssignmentOutcome.ContinueRaising,
                    Reason: "Đã lột",
                    MoltConfirmed: true,
                    PhotoUrls: fixture.UploadedPhotosFor(line))
            ]));

        var deathBoxId = crab.BoxId;
        crab.Status = CrabStatus.Dead;
        crab.Condition = CrabCondition.Dead;
        crab.BoxId = null;
        fixture.MortalityRecords.Add(new CrabMortalityRecord
        {
            CrabId = crab.Id,
            BoxId = deathBoxId,
            MortalityDate = DateTime.UtcNow,
            Cause = MortalityCause.Unknown,
            RecordedBy = Guid.NewGuid()
        });

        await fixture.Service.SubmitAssignmentResultsAsync(
            fixture.Assignment.Id,
            new SubmitHarvestAssignmentResultsRequest(
            [
                new HarvestAssignmentResultRequest(
                    AssignmentLineId: line.Id,
                    Outcome: HarvestAssignmentOutcome.Died,
                    Notes: "Phát hiện chết",
                    MoltConfirmed: false,
                    PhotoUrls: fixture.UploadedPhotosFor(line))
            ]));

        Assert.False(line.PendingMoltConfirmed);

        await fixture.Service.CompleteAssignmentAsync(
            fixture.Assignment.Id,
            new CompleteHarvestAssignmentRequest());

        Assert.Empty(fixture.MoltingRecords);
    }

    [Theory]
    [InlineData(0, 100, "dài")]
    [InlineData(100, 0, "rộng")]
    [InlineData(100001, 100, "dài")]
    [InlineData(100, 100001, "rộng")]
    [InlineData(1, 100000, null)]
    [InlineData(100000, 1, null)]
    [InlineData(100, 100, null)]
    public async Task HarvestAssignment_ValidatesCarapaceMeasurementBoundaries(
        int lengthHundredths, int widthHundredths, string? invalidDimension)
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 1);
        var line = fixture.Lines[0];
        var lengthMm = lengthHundredths / 100m;
        var widthMm = widthHundredths / 100m;
        var request = new SubmitHarvestAssignmentResultsRequest(
        [
            new HarvestAssignmentResultRequest(
                AssignmentLineId: line.Id,
                Outcome: HarvestAssignmentOutcome.Harvested,
                WeightGram: 200,
                CarapaceLengthMm: lengthMm,
                CarapaceWidthMm: widthMm,
                HarvestedAt: DateTimeOffset.UtcNow,
                PhotoUrls: fixture.UploadedPhotosFor(line))
        ]);

        if (invalidDimension is not null)
        {
            var exception = await Assert.ThrowsAsync<AppException>(() =>
                fixture.Service.SubmitAssignmentResultsAsync(fixture.Assignment.Id, request));
            Assert.Equal(400, exception.StatusCode);
            Assert.Contains($"Chiều {invalidDimension} mai", exception.Message);
            Assert.Null(line.HarvestCarapaceLengthMm);
            Assert.Null(line.HarvestCarapaceWidthMm);
            return;
        }

        await fixture.Service.SubmitAssignmentResultsAsync(fixture.Assignment.Id, request);
        await fixture.Service.CompleteAssignmentAsync(fixture.Assignment.Id, new CompleteHarvestAssignmentRequest());

        var harvestLine = Assert.Single(Assert.Single(fixture.Vouchers).Lines);
        Assert.Equal(lengthMm, harvestLine.CarapaceLengthMm);
        Assert.Equal(widthMm, harvestLine.CarapaceWidthMm);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CompleteAssignment_RejectsStoredCarapaceMeasurementsAboveMaximum(bool invalidLength)
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 1);
        var line = fixture.Lines[0];
        line.Outcome = HarvestAssignmentOutcome.Harvested;
        line.HarvestWeightGram = 200;
        line.HarvestGrade = "M";
        line.HarvestCarapaceLengthMm = invalidLength ? 1000.01m : 80m;
        line.HarvestCarapaceWidthMm = invalidLength ? 80m : 1000.01m;
        line.PendingHarvestedAt = DateTime.UtcNow;

        var exception = await Assert.ThrowsAsync<AppException>(() =>
            fixture.Service.CompleteAssignmentAsync(fixture.Assignment.Id, new CompleteHarvestAssignmentRequest()));

        Assert.Equal(409, exception.StatusCode);
        Assert.Contains("không quá 1.000 mm", exception.Message);
        Assert.Equal(HarvestAssignmentStatus.InProgress, fixture.Assignment.Status);
        Assert.Empty(fixture.Vouchers);
    }

    [Fact]
    public async Task CompleteAssignment_AllowsHarvestAboveLegacyLotCapacityWithoutIncreasingStock()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 1);
        var lot = fixture.FrozenLots[0];
        lot.WeightKg = 0.3m;
        lot.CapacityKg = 0.999m;
        fixture.FrozenCrabItems.Add(new FrozenCrabItem
        {
            FrozenLotId = lot.Id,
            HarvestVoucherCode = "HAR-TEST-PENDING",
            StockState = "PendingInbound",
            WeightGram = 500m
        });
        var line = fixture.Lines[0];
        line.Outcome = HarvestAssignmentOutcome.Harvested;
        line.HarvestPhotoUrlsJson = JsonStringList.Serialize(fixture.UploadedPhotosFor(line));
        line.HarvestWeightGram = 200m;
        line.HarvestGrade = "XL";
        line.HarvestCarapaceLengthMm = 72;
        line.HarvestCarapaceWidthMm = 85;
        line.PendingHarvestedAt = DateTime.UtcNow;

        await fixture.Service.CompleteAssignmentAsync(
            fixture.Assignment.Id, new CompleteHarvestAssignmentRequest());

        Assert.Single(fixture.Vouchers);
        Assert.Equal(2, fixture.FrozenCrabItems.Count);
        Assert.All(fixture.FrozenCrabItems,
            item => Assert.Equal("PendingInbound", item.StockState));
        Assert.Equal(0.3m, lot.WeightKg);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CompleteAssignment_ArchivesPrivatePhotoAndCleansUpTheRightCopy(bool saveSucceeds)
    {
        var storage = new Mock<IMediaStorageService>();
        storage.SetupGet(x => x.ProviderName).Returns("GoogleDrive");
        storage.Setup(x => x.DownloadAsync("staged", It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new MemoryStream([1, 2, 3]));
        storage.Setup(x => x.UploadAsync(It.IsAny<Stream>(), "crab.png", "image/png",
                It.Is<string>(path => path.Contains("ThuHoach/HAR-")), It.IsAny<CancellationToken>(), false))
            .ReturnsAsync(new MediaUploadResult("archived", null, null, null, 3));

        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 1, storage.Object);
        var line = fixture.Lines[0];
        var asset = new MediaAsset
        {
            Category = "image",
            FileName = "crab.png",
            ContentType = "image/png",
            CrabId = line.CrabId,
            BoxId = line.BoxId,
            RelatedEntityType = "crab",
            RelatedEntityId = line.CrabId,
            StorageKey = "staged"
        };
        fixture.UnitOfWork.Setup(x => x.MediaAssets).Returns(CreateRepository([asset]).Object);
        var url = $"/api/media/{asset.Id:D}/content";
        line.Outcome = HarvestAssignmentOutcome.Harvested;
        line.HarvestWeightGram = 200m;
        line.HarvestGrade = "XL";
        line.HarvestCarapaceLengthMm = 72;
        line.HarvestCarapaceWidthMm = 85;
        line.PendingHarvestedAt = DateTime.UtcNow;
        line.HarvestPhotoUrlsJson = JsonStringList.Serialize([url]);

        var request = new CompleteHarvestAssignmentRequest();
        if (saveSucceeds)
        {
            await fixture.Service.CompleteAssignmentAsync(fixture.Assignment.Id, request);
            var voucher = Assert.Single(fixture.Vouchers);
            Assert.Equal(url, Assert.Single(JsonStringList.Parse(Assert.Single(voucher.Lines).PhotoUrlsJson)));
            Assert.Equal(voucher.Id, asset.RelatedEntityId);
            Assert.Equal("HarvestVoucher", asset.RelatedEntityType);
            Assert.Equal("archived", asset.StorageKey);
        }
        else
        {
            fixture.UnitOfWork.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("Save failed"));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                fixture.Service.CompleteAssignmentAsync(fixture.Assignment.Id, request));
        }

        storage.Verify(x => x.DeleteAsync(saveSucceeds ? "staged" : "archived",
            It.IsAny<CancellationToken>()), Times.Once);
        storage.Verify(x => x.DeleteAsync(saveSucceeds ? "archived" : "staged",
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(true, "hard-shell", "softshell")]
    [InlineData(false, "post-molt", "post-molt")]
    public async Task CompleteAssignment_SavesVoucherAndPreservesOrUpdatesShellStage(
        bool isSoftshell, string previousStage, string expectedStage)
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 1);
        var crab = fixture.Crabs[0];
        var line = fixture.Lines[0];
        crab.MoltingStage = previousStage;

        line.Outcome = HarvestAssignmentOutcome.Harvested;
        line.HarvestPhotoUrlsJson = JsonStringList.Serialize(fixture.UploadedPhotosFor(line));
        line.CheckedAt = DateTime.UtcNow;
        line.PendingMoltConfirmed = true;
        line.HarvestWeightGram = 350;
        line.HarvestGrade = "M";
        line.HarvestIsSoftshell = isSoftshell;
        line.HarvestCarapaceLengthMm = 72;
        line.HarvestCarapaceWidthMm = 85;
        line.PendingHarvestedAt = DateTime.UtcNow;

        var result = await fixture.Service.CompleteAssignmentAsync(
            fixture.Assignment.Id,
            new CompleteHarvestAssignmentRequest("Thu hoạch sau khi lột"));
        Assert.Equal(HarvestAssignmentStatus.Completed, fixture.Assignment.Status);
        Assert.Equal(CrabStatus.Harvested, crab.Status);
        Assert.Equal(CrabCondition.Harvested, crab.Condition);
        Assert.Equal(expectedStage, crab.MoltingStage);

        var moltRecord = Assert.Single(fixture.MoltingRecords);
        Assert.Equal(crab.Id, moltRecord.CrabId);
        Assert.Equal("success", moltRecord.Result);

        var voucher = Assert.Single(fixture.Vouchers);
        Assert.Equal(1, voucher.TotalQuantity);
        Assert.Equal(HarvestStatus.Completed, voucher.Status);
        Assert.Equal(isSoftshell, Assert.Single(voucher.Lines).IsSoftshell);
        Assert.Equal(voucher.Id, result.Data!.VoucherId);

        var frozenItem = Assert.Single(fixture.FrozenCrabItems);
        Assert.Equal(fixture.FrozenLots[0].Id, frozenItem.FrozenLotId);
        Assert.Equal(voucher.Lines.Single().Id, frozenItem.HarvestLineId);
        Assert.Equal("PendingInbound", frozenItem.StockState);
        Assert.Equal(frozenItem.BarcodeValue, Assert.Single(result.Data.CrabLabels!).BarcodeValue);
    }

    [Fact]
    public async Task CompleteAssignment_WithDiedCrabCompletesLineWithoutSkippingOrCreatingVoucher()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 1);
        var crab = fixture.Crabs[0];
        var line = fixture.Lines[0];
        var photos = fixture.UploadedPhotosFor(line);
        crab.Status = CrabStatus.Dead;
        crab.Condition = CrabCondition.Dead;
        crab.BoxId = null;
        fixture.MortalityRecords.Add(new CrabMortalityRecord
        {
            CrabId = crab.Id,
            MortalityDate = DateTime.UtcNow,
            Cause = MortalityCause.Unknown,
            RecordedBy = Guid.NewGuid()
        });

        await fixture.Service.SubmitAssignmentResultsAsync(
            fixture.Assignment.Id,
            new SubmitHarvestAssignmentResultsRequest(
            [
                new HarvestAssignmentResultRequest(
                    AssignmentLineId: line.Id,
                    Outcome: HarvestAssignmentOutcome.Died,
                    Notes: "Phát hiện cua chết",
                    PhotoUrls: photos)
            ]));

        Assert.Equal(HarvestAssignmentLineStatus.InProgress, line.Status);
        Assert.Equal(HarvestAssignmentOutcome.Died, line.Outcome);
        Assert.Equal("Phát hiện cua chết", line.Notes);

        var result = await fixture.Service.CompleteAssignmentAsync(
            fixture.Assignment.Id,
            new CompleteHarvestAssignmentRequest("Không có cua thu hoạch"));

        Assert.Equal(HarvestAssignmentStatus.Completed, fixture.Assignment.Status);
        Assert.Equal(HarvestAssignmentLineStatus.Died, line.Status);
        Assert.Equal(photos.ToArray(), JsonStringList.Parse(line.HarvestPhotoUrlsJson).ToArray());
        Assert.Empty(fixture.Vouchers);
        Assert.Null(result.Data!.VoucherId);
        Assert.Equal(1, result.Data.DiedCount);
        VerifyCompletionNotification(fixture, fixture.Assignment);
    }

    [Fact]
    public async Task CompleteAssignment_WithDiedCrabAndConfirmedMoltRecordsBothEvents()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 1);
        var crab = fixture.Crabs[0];
        var line = fixture.Lines[0];
        var deathBoxId = crab.BoxId;
        crab.Status = CrabStatus.Dead;
        crab.Condition = CrabCondition.Dead;
        crab.BoxId = null;
        fixture.MortalityRecords.Add(new CrabMortalityRecord
        {
            CrabId = crab.Id,
            MortalityDate = DateTime.UtcNow,
            Cause = MortalityCause.Unknown,
            RecordedBy = Guid.NewGuid(),
            BoxId = deathBoxId
        });

        await fixture.Service.SubmitAssignmentResultsAsync(
            fixture.Assignment.Id,
            new SubmitHarvestAssignmentResultsRequest(
            [
                new HarvestAssignmentResultRequest(
                    AssignmentLineId: line.Id,
                    Outcome: HarvestAssignmentOutcome.Died,
                    Notes: "Dấu hiệu đã lột trước khi chết",
                    MoltConfirmed: true,
                    PhotoUrls: fixture.UploadedPhotosFor(line))
            ]));

        var result = await fixture.Service.CompleteAssignmentAsync(
            fixture.Assignment.Id,
            new CompleteHarvestAssignmentRequest());

        Assert.Equal(CrabStatus.Dead, crab.Status);
        Assert.Equal(CrabCondition.Dead, crab.Condition);
        Assert.NotNull(crab.MoltedAt);
        Assert.Equal(HarvestAssignmentLineStatus.Died, line.Status);
        Assert.Empty(fixture.Vouchers);
        Assert.Null(result.Data!.VoucherId);

        var moltRecord = Assert.Single(fixture.MoltingRecords);
        Assert.Equal(deathBoxId, moltRecord.BoxId);
        Assert.Equal("mortality-observation", moltRecord.Source);
        Assert.Contains("observed molt signs", moltRecord.Notes);
    }

    [Fact]
    public async Task CompleteAssignment_FinalizesLegacyPendingReviewAssignmentWithoutManagerApproval()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.PendingReview, lineCount: 1);
        var line = fixture.Lines[0];
        line.Outcome = HarvestAssignmentOutcome.Harvested;
        line.HarvestPhotoUrlsJson = JsonStringList.Serialize(fixture.UploadedPhotosFor(line));
        line.HarvestWeightGram = 350;
        line.HarvestGrade = "M";
        line.HarvestCarapaceLengthMm = 72;
        line.HarvestCarapaceWidthMm = 85;
        line.PendingHarvestedAt = DateTime.UtcNow;

        var result = await fixture.Service.CompleteAssignmentAsync(
            fixture.Assignment.Id,
            new CompleteHarvestAssignmentRequest());

        Assert.Equal(HarvestAssignmentStatus.Completed, fixture.Assignment.Status);
        Assert.Equal(CrabStatus.Harvested, fixture.Crabs[0].Status);
        Assert.Single(fixture.Vouchers);
        Assert.NotNull(result.Data!.VoucherId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompleteAssignment_RequiresOpenFrozenLotThatHasNotExpired(bool expired)
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 1);
        var line = fixture.Lines[0];
        line.Outcome = HarvestAssignmentOutcome.Harvested;
        line.HarvestPhotoUrlsJson = JsonStringList.Serialize(fixture.UploadedPhotosFor(line));
        line.HarvestWeightGram = 350;
        line.HarvestGrade = "M";
        line.HarvestCarapaceLengthMm = 72;
        line.HarvestCarapaceWidthMm = 85;
        line.PendingHarvestedAt = DateTime.UtcNow;
        if (expired)
            fixture.FrozenLots.Single().ExpiryDate = DateTime.UtcNow.AddDays(-2);
        else
            fixture.FrozenLots.Clear();

        await Assert.ThrowsAsync<AppException>(() =>
            fixture.Service.CompleteAssignmentAsync(
                fixture.Assignment.Id,
                new CompleteHarvestAssignmentRequest()));

        Assert.Empty(fixture.Vouchers);
        Assert.Empty(fixture.FrozenCrabItems);
    }

    [Fact]
    public async Task CompleteAssignment_CreatesOneVoucherForHarvestedCrabsAndDefersOthers()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, lineCount: 2);
        var harvestedCrab = fixture.Crabs[0];
        var deferredCrab = fixture.Crabs[1];

        fixture.Lines[0].Outcome = HarvestAssignmentOutcome.Harvested;
        fixture.Lines[0].HarvestPhotoUrlsJson = JsonStringList.Serialize(fixture.UploadedPhotosFor(fixture.Lines[0]));
        fixture.Lines[0].HarvestWeightGram = 350;
        fixture.Lines[0].HarvestGrade = "M";
        fixture.Lines[0].HarvestIsSoftshell = true;
        fixture.Lines[0].HarvestCarapaceLengthMm = 72;
        fixture.Lines[0].HarvestCarapaceWidthMm = 85;
        fixture.Lines[0].PendingHarvestedAt = DateTime.UtcNow;

        fixture.Lines[1].Outcome = HarvestAssignmentOutcome.ContinueRaising;
        fixture.Lines[1].EligibilityReason = "Chưa đủ kích thước";

        var result = await fixture.Service.CompleteAssignmentAsync(
    fixture.Assignment.Id,
    new CompleteHarvestAssignmentRequest("Thu hoạch theo task"));

        VerifyCompletionNotification(fixture, fixture.Assignment);

        Assert.Equal(HarvestAssignmentStatus.Completed, fixture.Assignment.Status);
        Assert.NotNull(fixture.Assignment.CompletedAt);

        var voucher = Assert.Single(fixture.Vouchers);
        Assert.Equal(HarvestStatus.Completed, voucher.Status);
        Assert.Equal(fixture.Assignment.Id, voucher.HarvestAssignmentId);
        Assert.Equal(1, voucher.TotalQuantity);

        var harvestLine = Assert.Single(voucher.Lines);
        Assert.Equal(harvestedCrab.Id, harvestLine.CrabId);
        Assert.Equal(350, harvestLine.WeightGram);

        Assert.Equal(CrabStatus.Harvested, harvestedCrab.Status);
        Assert.Equal(HarvestAssignmentLineStatus.Harvested, fixture.Lines[0].Status);
        Assert.Equal(CrabStatus.Alive, deferredCrab.Status);
        Assert.Equal(HarvestAssignmentLineStatus.Deferred, fixture.Lines[1].Status);
        Assert.Empty(fixture.MoltingRecords);
        Assert.Equal("Completed", result.Data!.AssignmentStatus);
    }

    [Fact]
    public async Task CancelAssignment_RequiresManagerAndPreservesCrab()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, 1);
        await Assert.ThrowsAsync<AppException>(() => fixture.Service.CancelAssignmentAsync(fixture.Assignment.Id, new ReviewHarvestAssignmentRequest("Hủy")));
        fixture.UseManager();
        await fixture.Service.CancelAssignmentAsync(fixture.Assignment.Id, new ReviewHarvestAssignmentRequest("Không thực hiện"));
        Assert.Equal(HarvestAssignmentStatus.Cancelled, fixture.Assignment.Status);
        Assert.Equal(HarvestAssignmentLineStatus.Cancelled, fixture.Lines[0].Status);
        Assert.Equal(CrabStatus.Alive, fixture.Crabs[0].Status);
        Assert.NotNull(fixture.Crabs[0].BoxId);
        Assert.Empty(fixture.Vouchers);
        Assert.Contains("cancelled", fixture.Assignment.WorkflowAuditJson);
    }

    [Fact]
    public async Task CancelAssignment_RejectsRecordedOutcome()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, 1);
        fixture.Lines[0].Outcome = HarvestAssignmentOutcome.Harvested;
        fixture.UseManager();
        await Assert.ThrowsAsync<AppException>(() => fixture.Service.CancelAssignmentAsync(fixture.Assignment.Id, new ReviewHarvestAssignmentRequest("Hủy")));
        Assert.Equal(HarvestAssignmentStatus.InProgress, fixture.Assignment.Status);
        Assert.Equal(HarvestAssignmentLineStatus.InProgress, fixture.Lines[0].Status);
    }

    [Fact]
    public async Task SkipTerminalLine_ExcludesPendingHarvestFromVoucherAndKeepsEvidence()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, 1);
        fixture.Lines[0].Outcome = HarvestAssignmentOutcome.Harvested;
        fixture.Lines[0].HarvestWeightGram = 350;
        fixture.Crabs[0].Status = CrabStatus.Dead;
        fixture.Crabs[0].BoxId = null;
        fixture.UseManager();
        await fixture.Service.SkipAssignmentLineAsync(fixture.Assignment.Id, fixture.Lines[0].Id, new SkipHarvestAssignmentLineRequest("Đối soát tử vong"));
        Assert.Equal(HarvestAssignmentStatus.InProgress, fixture.Assignment.Status);
        Assert.Equal(HarvestAssignmentLineStatus.Skipped, fixture.Lines[0].Status);
        Assert.Equal(HarvestAssignmentOutcome.Harvested, fixture.Lines[0].Outcome);
        Assert.Equal(350, fixture.Lines[0].HarvestWeightGram);
        Assert.Equal(CrabStatus.Dead, fixture.Crabs[0].Status);
        Assert.Empty(fixture.Vouchers);
        Assert.Contains("line-skipped", fixture.Assignment.WorkflowAuditJson);
    }

    [Fact]
    public async Task SkipLine_RejectsLiveCrabAtOriginalLocation()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, 1);
        fixture.UseManager();
        await Assert.ThrowsAsync<AppException>(() => fixture.Service.SkipAssignmentLineAsync(fixture.Assignment.Id, fixture.Lines[0].Id, new SkipHarvestAssignmentLineRequest("Bỏ qua")));
        Assert.Equal(HarvestAssignmentLineStatus.InProgress, fixture.Lines[0].Status);
    }

    [Fact]
    public async Task Reassign_RequiresScopedStaffAndResetsAcceptance()
    {
        var fixture = new Fixture(HarvestAssignmentStatus.InProgress, 1);
        var old = fixture.Assignment.AssignedToUserId;
        var replacement = fixture.AddReplacementStaff();
        fixture.UseManager();
        await Assert.ThrowsAsync<AppException>(() => fixture.Service.ReassignAssignmentAsync(fixture.Assignment.Id, new ReassignHarvestAssignmentRequest(Guid.NewGuid(), "Đổi ca")));
        await fixture.Service.ReassignAssignmentAsync(fixture.Assignment.Id, new ReassignHarvestAssignmentRequest(replacement, "Đổi ca"));
        Assert.NotEqual(old, fixture.Assignment.AssignedToUserId);
        Assert.Equal(replacement, fixture.Assignment.AssignedToUserId);
        Assert.Equal(HarvestAssignmentStatus.Assigned, fixture.Assignment.Status);
        Assert.Equal(HarvestAssignmentLineStatus.Assigned, fixture.Lines[0].Status);
        Assert.Null(fixture.Assignment.StartedAt);
    }


    [Theory]
    [InlineData(HarvestAssignmentStatus.Assigned)]
    [InlineData(HarvestAssignmentStatus.InProgress)]
    [InlineData(HarvestAssignmentStatus.PendingReview)]
    public async Task StaffReassignment_ListExcludesOldAreaTasks(
        HarvestAssignmentStatus status)
    {
        var fixture = new Fixture(status, lineCount: 1);

        var before = await fixture.Service.GetAssignmentsAsync();

        Assert.Contains(
            before.Data!,
            task => task.Id == fixture.Assignment.Id);

        fixture.SimulateStaffReassignment();

        var after = await fixture.Service.GetAssignmentsAsync();

        Assert.DoesNotContain(
            after.Data!,
            task => task.Id == fixture.Assignment.Id);

        Assert.Equal(
            fixture.StaffAccount.Id,
            fixture.Assignment.AssignedToUserId);

        Assert.Equal(status, fixture.Assignment.Status);

        fixture.UnitOfWork.Verify(
            x => x.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }



    [Fact]
    public async Task StaffReassignment_RejectsExplicitOldAreaTaskFilter()
    {
        var fixture = new Fixture(
            HarvestAssignmentStatus.Assigned,
            lineCount: 1);

        var oldAreaId = fixture.Assignment.FarmingAreaId;

        fixture.SimulateStaffReassignment();

        var exception = await Assert.ThrowsAsync<AppException>(
            () => fixture.Service.GetAssignmentsAsync(
                oldAreaId));

        Assert.Equal(403, exception.StatusCode);

        fixture.UnitOfWork.Verify(
            x => x.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }



    [Theory]
    [InlineData(HarvestAssignmentStatus.Assigned)]
    [InlineData(HarvestAssignmentStatus.InProgress)]
    [InlineData(HarvestAssignmentStatus.PendingReview)]
    public async Task StaffReassignment_RejectsOldTaskDetail(
        HarvestAssignmentStatus status)
    {
        var fixture = new Fixture(status, lineCount: 1);

        fixture.SimulateStaffReassignment();

        var exception = await Assert.ThrowsAsync<AppException>(
            () => fixture.Service.GetAssignmentByIdAsync(
                fixture.Assignment.Id));

        Assert.Equal(403, exception.StatusCode);

        Assert.Equal(
            fixture.StaffAccount.Id,
            fixture.Assignment.AssignedToUserId);

        Assert.Equal(status, fixture.Assignment.Status);

        fixture.UnitOfWork.Verify(
            x => x.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }



    [Fact]
    public async Task StaffReassignment_RejectsAcceptingOldTask()
    {
        var fixture = new Fixture(
            HarvestAssignmentStatus.Assigned,
            lineCount: 1);

        var originalStartedAt = fixture.Assignment.StartedAt;
        var originalUpdatedAt = fixture.Assignment.UpdatedAt;
        var originalAudit = fixture.Assignment.WorkflowAuditJson;

        fixture.SimulateStaffReassignment();

        var exception = await Assert.ThrowsAsync<AppException>(
            () => fixture.Service.AcceptAssignmentAsync(
                fixture.Assignment.Id));

        Assert.Equal(403, exception.StatusCode);

        Assert.Equal(
            HarvestAssignmentStatus.Assigned,
            fixture.Assignment.Status);

        Assert.Equal(
            originalStartedAt,
            fixture.Assignment.StartedAt);

        Assert.Equal(
            originalUpdatedAt,
            fixture.Assignment.UpdatedAt);

        Assert.Equal(
            originalAudit,
            fixture.Assignment.WorkflowAuditJson);

        Assert.All(fixture.Lines, line =>
            Assert.Equal(
                HarvestAssignmentLineStatus.Assigned,
                line.Status));

        fixture.UnitOfWork.Verify(
            x => x.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }



    [Fact]
    public async Task StaffReassignment_RejectsSubmittingOldTask()
    {
        var fixture = new Fixture(
            HarvestAssignmentStatus.InProgress,
            lineCount: 1);

        var line = fixture.Lines[0];

        var originalOutcome = line.Outcome;
        var originalWeight = line.HarvestWeightGram;
        var originalPhotos = line.HarvestPhotoUrlsJson;
        var originalCheckedAt = line.CheckedAt;
        var originalSubmittedAt = fixture.Assignment.SubmittedAt;

        fixture.SimulateStaffReassignment();

        var request = new SubmitHarvestAssignmentResultsRequest(
        [
            new HarvestAssignmentResultRequest(
            AssignmentLineId: line.Id,
            Outcome: HarvestAssignmentOutcome.Harvested,
            WeightGram: 350,
            Grade: "M",
            CarapaceLengthMm: 72,
            CarapaceWidthMm: 85,
            HarvestedAt: DateTimeOffset.UtcNow,
            PhotoUrls: ["https://example.test/crab.jpg"])
        ]);

        var exception = await Assert.ThrowsAsync<AppException>(
            () => fixture.Service.SubmitAssignmentResultsAsync(
                fixture.Assignment.Id,
                request));

        Assert.Equal(403, exception.StatusCode);

        Assert.Equal(
            HarvestAssignmentStatus.InProgress,
            fixture.Assignment.Status);

        Assert.Equal(originalOutcome, line.Outcome);
        Assert.Equal(originalWeight, line.HarvestWeightGram);
        Assert.Equal(originalPhotos, line.HarvestPhotoUrlsJson);
        Assert.Equal(originalCheckedAt, line.CheckedAt);

        Assert.Equal(
            originalSubmittedAt,
            fixture.Assignment.SubmittedAt);

        Assert.Empty(fixture.Vouchers);

        Assert.All(fixture.Crabs, crab =>
            Assert.Equal(CrabStatus.Alive, crab.Status));

        fixture.UnitOfWork.Verify(
            x => x.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);

        fixture.VoucherRepository.Verify(
            x => x.AddAsync(
                It.IsAny<HarvestVoucher>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }



    [Theory]
    [InlineData(HarvestAssignmentStatus.InProgress)]
    [InlineData(HarvestAssignmentStatus.PendingReview)]
    public async Task StaffReassignment_RejectsCompletingOldTaskAndPreservesEvidence(
        HarvestAssignmentStatus status)
    {
        var fixture = new Fixture(status, lineCount: 1);

        var line = fixture.Lines[0];
        var crab = fixture.Crabs[0];

        line.Outcome = HarvestAssignmentOutcome.Harvested;
        line.HarvestWeightGram = 350;
        line.HarvestGrade = "M";
        line.HarvestIsSoftshell = true;
        line.HarvestCarapaceLengthMm = 72;
        line.HarvestCarapaceWidthMm = 85;
        line.PendingHarvestedAt = DateTime.UtcNow;
        line.CheckedAt = DateTime.UtcNow;
        line.CheckedByUserId = fixture.StaffAccount.Id;
        line.HarvestPhotoUrlsJson =
            "[\"https://example.test/existing-evidence.jpg\"]";

        var originalArea = fixture.Assignment.FarmingAreaId;
        var originalActor = fixture.Assignment.AssignedByUserId;
        var originalStaff = fixture.Assignment.AssignedToUserId;
        var originalCompletedAt = fixture.Assignment.CompletedAt;
        var originalAudit = fixture.Assignment.WorkflowAuditJson;
        var originalLineStatus = line.Status;
        var originalHarvestedAt = line.PendingHarvestedAt;
        var originalCheckedAt = line.CheckedAt;
        var originalPhotos = line.HarvestPhotoUrlsJson;
        var originalBoxId = crab.BoxId;

        fixture.SimulateStaffReassignment();

        var exception = await Assert.ThrowsAsync<AppException>(
            () => fixture.Service.CompleteAssignmentAsync(
                fixture.Assignment.Id,
                new CompleteHarvestAssignmentRequest()));

        Assert.Equal(403, exception.StatusCode);

        Assert.Equal(status, fixture.Assignment.Status);
        Assert.Equal(originalArea, fixture.Assignment.FarmingAreaId);
        Assert.Equal(originalActor, fixture.Assignment.AssignedByUserId);
        Assert.Equal(originalStaff, fixture.Assignment.AssignedToUserId);
        Assert.Equal(originalCompletedAt, fixture.Assignment.CompletedAt);
        Assert.Equal(originalAudit, fixture.Assignment.WorkflowAuditJson);

        Assert.Equal(originalLineStatus, line.Status);
        Assert.Equal(HarvestAssignmentOutcome.Harvested, line.Outcome);
        Assert.Equal(350m, line.HarvestWeightGram);
        Assert.Equal("M", line.HarvestGrade);
        Assert.Equal(originalHarvestedAt, line.PendingHarvestedAt);
        Assert.Equal(originalCheckedAt, line.CheckedAt);
        Assert.Equal(originalPhotos, line.HarvestPhotoUrlsJson);

        Assert.Equal(CrabStatus.Alive, crab.Status);
        Assert.Equal(originalBoxId, crab.BoxId);

        Assert.Empty(fixture.Vouchers);
        Assert.Empty(fixture.FrozenCrabItems);
        Assert.Empty(fixture.MoltingRecords);

        fixture.UnitOfWork.Verify(
            x => x.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);

        fixture.VoucherRepository.Verify(
            x => x.AddAsync(
                It.IsAny<HarvestVoucher>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }



    [Fact]
    public async Task StaffReassignment_ManagerOnlyPreservesTaskVisibility()
    {
        var fixture = new Fixture(
            HarvestAssignmentStatus.Assigned,
            lineCount: 1);

        var historicalManagerId =
            fixture.Assignment.AssignedByUserId;

        fixture.SimulateStaffReassignment(
            changeArea: false,
            changeManager: true);

        var result = await fixture.Service.GetAssignmentsAsync();

        Assert.Contains(
            result.Data!,
            task => task.Id == fixture.Assignment.Id);

        Assert.Equal(
            fixture.DestinationManagerId,
            fixture.StaffMembership.ManagerUserId);

        Assert.Equal(
            historicalManagerId,
            fixture.Assignment.AssignedByUserId);

        Assert.Equal(
            fixture.Assignment.FarmingAreaId,
            fixture.StaffMembership.FarmingAreaId);

        fixture.UnitOfWork.Verify(
            x => x.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }



    [Fact]
    public async Task StaffReassignment_ManagerOnlyPreservesTaskExecution()
    {
        var fixture = new Fixture(
            HarvestAssignmentStatus.Assigned,
            lineCount: 1);

        var historicalManagerId =
            fixture.Assignment.AssignedByUserId;

        fixture.SimulateStaffReassignment(
            changeArea: false,
            changeManager: true);

        await fixture.Service.AcceptAssignmentAsync(
            fixture.Assignment.Id);

        Assert.Equal(
            HarvestAssignmentStatus.InProgress,
            fixture.Assignment.Status);

        Assert.NotNull(fixture.Assignment.StartedAt);

        Assert.Equal(
            historicalManagerId,
            fixture.Assignment.AssignedByUserId);

        Assert.Equal(
            fixture.StaffAccount.Id,
            fixture.Assignment.AssignedToUserId);

        Assert.Equal(
            fixture.DestinationManagerId,
            fixture.StaffMembership.ManagerUserId);

        fixture.UnitOfWork.Verify(
            x => x.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Once);
    }



    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task StaffReassignment_FormerManagerCannotSelectMovedStaff(
        bool changeArea,
        bool changeManager)
    {
        var fixture = new Fixture(
            HarvestAssignmentStatus.Assigned,
            lineCount: 1);

        var oldAreaId = fixture.Assignment.FarmingAreaId;

        fixture.UseManager();

        var before = await fixture.Service.GetStaffForAreaAsync(
            oldAreaId);

        Assert.Contains(
            before.Data!,
            staff => staff.Id == fixture.StaffAccount.Id);

        fixture.SimulateStaffReassignment(
            changeArea,
            changeManager);

        var after = await fixture.Service.GetStaffForAreaAsync(
            oldAreaId);

        Assert.DoesNotContain(
            after.Data!,
            staff => staff.Id == fixture.StaffAccount.Id);

        Assert.Contains(
            after.Data!,
            staff => staff.Id == fixture.AddReplacementStaff());

        fixture.UnitOfWork.Verify(
            x => x.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }



    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task StaffReassignment_FormerManagerCannotCreateTaskForMovedStaff(
        bool changeArea,
        bool changeManager)
    {
        var fixture = new Fixture(
            HarvestAssignmentStatus.Assigned,
            lineCount: 1);

        fixture.SimulateStaffReassignment(
            changeArea,
            changeManager);

        fixture.UseManager();

        var request = new CreateHarvestAssignmentRequest(
            fixture.Assignment.FarmingAreaId,
            fixture.StaffAccount.Id,
            [fixture.Crabs[0].Id]);

        var exception = await Assert.ThrowsAsync<AppException>(
            () => fixture.Service.CreateAssignmentAsync(
                request));

        Assert.Equal(403, exception.StatusCode);

        fixture.UnitOfWork.Verify(
            x => x.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);

        Mock.Get(fixture.UnitOfWork.Object.HarvestAssignments)
            .Verify(
                x => x.AddAsync(
                    It.IsAny<HarvestAssignment>(),
                    It.IsAny<CancellationToken>()),
                Times.Never);
    }



    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task StaffReassignment_ManagerCannotReassignTaskToOutOfScopeStaff(
        bool changeArea,
        bool changeManager)
    {
        var fixture = new Fixture(
            HarvestAssignmentStatus.InProgress,
            lineCount: 1);

        var replacementId = fixture.AddReplacementStaff();

        var replacementMembership =
            await fixture.UnitOfWork.Object.FarmStaffAssignments
                .FirstOrDefaultAsync(
                    membership =>
                        membership.StaffUserId == replacementId,
                    CancellationToken.None);

        Assert.NotNull(replacementMembership);

        var originalAssignee =
            fixture.Assignment.AssignedToUserId;

        var originalStatus = fixture.Assignment.Status;
        var originalAudit = fixture.Assignment.WorkflowAuditJson;

        replacementMembership!.Reassign(
            changeArea
                ? fixture.DestinationAreaId
                : replacementMembership.FarmingAreaId,

            changeManager
                ? fixture.DestinationManagerId
                : replacementMembership.ManagerUserId,

            replacementMembership.AssignedByUserId,
            DateTime.UtcNow);

        fixture.UseManager();

        var exception = await Assert.ThrowsAsync<AppException>(
            () => fixture.Service.ReassignAssignmentAsync(
                fixture.Assignment.Id,
                new ReassignHarvestAssignmentRequest(
                    replacementId,
                    "Change shift")));

        Assert.Equal(403, exception.StatusCode);

        Assert.Equal(
            originalAssignee,
            fixture.Assignment.AssignedToUserId);

        Assert.Equal(
            originalStatus,
            fixture.Assignment.Status);

        Assert.Equal(
            originalAudit,
            fixture.Assignment.WorkflowAuditJson);

        fixture.UnitOfWork.Verify(
            x => x.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }



    [Fact]
    public async Task StaffReassignment_ManagerCanSeparatelyReassignUnworkedTask()
    {
        var fixture = new Fixture(
            HarvestAssignmentStatus.InProgress,
            lineCount: 1);

        var oldStaffId = fixture.StaffAccount.Id;
        var oldAreaId = fixture.Assignment.FarmingAreaId;
        var replacementId = fixture.AddReplacementStaff();

        fixture.SimulateStaffReassignment();

        Assert.Equal(
            oldStaffId,
            fixture.Assignment.AssignedToUserId);

        Assert.Equal(
            HarvestAssignmentStatus.InProgress,
            fixture.Assignment.Status);

        fixture.UseManager();

        await fixture.Service.ReassignAssignmentAsync(
            fixture.Assignment.Id,
            new ReassignHarvestAssignmentRequest(
                replacementId,
                "Staff moved to another farming area."));

        Assert.Equal(
            replacementId,
            fixture.Assignment.AssignedToUserId);

        Assert.Equal(
            oldAreaId,
            fixture.Assignment.FarmingAreaId);

        Assert.Equal(
            HarvestAssignmentStatus.Assigned,
            fixture.Assignment.Status);

        Assert.Null(fixture.Assignment.StartedAt);

        Assert.All(fixture.Lines, line =>
            Assert.Equal(
                HarvestAssignmentLineStatus.Assigned,
                line.Status));

        Assert.Equal(
            fixture.DestinationAreaId,
            fixture.StaffMembership.FarmingAreaId);

        Assert.Equal(
            oldStaffId,
            fixture.StaffMembership.StaffUserId);

        Assert.Empty(fixture.Vouchers);

        fixture.UnitOfWork.Verify(
            x => x.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Once);
    }



    [Fact]
    public async Task StaffReassignment_SeparateTaskHandlingPreservesRecordedOutcome()
    {
        var fixture = new Fixture(
            HarvestAssignmentStatus.InProgress,
            lineCount: 1);

        var line = fixture.Lines[0];

        line.Outcome = HarvestAssignmentOutcome.Harvested;
        line.HarvestWeightGram = 350;
        line.HarvestPhotoUrlsJson =
            "[\"https://example.test/existing-evidence.jpg\"]";

        var originalAssignee =
            fixture.Assignment.AssignedToUserId;

        var originalAudit = fixture.Assignment.WorkflowAuditJson;
        var originalPhotos = line.HarvestPhotoUrlsJson;
        var originalStatus = fixture.Assignment.Status;

        fixture.SimulateStaffReassignment();

        fixture.UseManager();

        var request = new ReassignHarvestAssignmentRequest(
            fixture.AddReplacementStaff(),
            "Staff moved to another farming area.");

        await Assert.ThrowsAsync<AppException>(
            () => fixture.Service.ReassignAssignmentAsync(
                fixture.Assignment.Id,
                request));

        Assert.Equal(
            originalAssignee,
            fixture.Assignment.AssignedToUserId);

        Assert.Equal(originalStatus, fixture.Assignment.Status);
        Assert.Equal(originalAudit, fixture.Assignment.WorkflowAuditJson);

        Assert.Equal(
            HarvestAssignmentOutcome.Harvested,
            line.Outcome);

        Assert.Equal(350m, line.HarvestWeightGram);
        Assert.Equal(originalPhotos, line.HarvestPhotoUrlsJson);

        Assert.Empty(fixture.Vouchers);

        fixture.UnitOfWork.Verify(
            x => x.SaveChangesAsync(
                It.IsAny<CancellationToken>()),
            Times.Never);
    }


    private static void VerifyCompletionNotification(Fixture fixture, HarvestAssignment assignment)
    {
        // Chỉ có một lần gửi thông báo hoàn tất, với đúng người giao và đúng nhiệm vụ.
        Assert.Single(fixture.Notifications.Invocations.Where(call =>
            call.Method.Name == nameof(INotificationService.NotifyAsync)
            && Equals(call.Arguments[0], NotificationTypeCodes.AssignmentCompleted)));

        fixture.Notifications.Verify(service => service.NotifyAsync(
                NotificationTypeCodes.AssignmentCompleted,
                It.Is<string>(message => message.Contains(HarvestAssignmentService.ReadAssignmentName(assignment))
                    && !message.Contains(assignment.AssignmentCode)),
                null,
                assignment.FarmingAreaId,
                null,
                It.Is<IReadOnlyDictionary<string, string?>?>(tokens =>
                    tokens != null && tokens["targetType"] == "harvest_assignment"
                        && tokens["targetId"] == assignment.Id.ToString()),
                It.IsAny<CancellationToken>(),
                It.Is<IReadOnlyCollection<Guid>?>(recipients =>
                    recipients != null && recipients.Count == 1
                        && recipients.Contains(assignment.AssignedByUserId))),
            Times.Once);
    }

    private sealed class Fixture
    {
        private readonly Mock<ICurrentUserService> _currentUser = new();
        private readonly Guid _managerId = Guid.NewGuid();
        public void UseManager() => _currentUser.Setup(x => x.UserId).Returns(_managerId);
        public void UseStaff() => _currentUser.Setup(x => x.UserId).Returns(StaffAccount.Id);
        public Guid AddReplacementStaff() => _replacementId;
        private readonly Guid _replacementId = Guid.NewGuid();

        private readonly Guid _administratorId = Guid.NewGuid();

        public Guid DestinationAreaId { get; } = Guid.NewGuid();

        public Guid DestinationManagerId { get; } = Guid.NewGuid();

        public AppUser StaffAccount { get; }

        public FarmStaffAssignment StaffMembership { get; }

        public Guid OriginalManagerId => _managerId;

        public Mock<IRepository<FarmStaffAssignment>>
            StaffMembershipRepository
        { get; }

        public Mock<IUnitOfWork> UnitOfWork { get; } = new();
        public Mock<IRepository<HarvestVoucher>> VoucherRepository { get; }
        public HarvestAssignmentService Service { get; }
        private readonly List<MediaAsset> _mediaAssets = [];
        private readonly IMediaStorageService _mediaStorage;

        public IReadOnlyList<string> UploadedPhotosFor(HarvestAssignmentLine line, int count = 1)
        {
            var urls = new List<string>();
            for (var index = 0; index < count; index++)
            {
                var asset = new MediaAsset
                {
                    FileName = "harvest.png",
                    ContentType = "image/png",
                    StorageKey = $"staged/{Guid.NewGuid():N}",
                    CrabId = line.CrabId,
                    RelatedEntityType = "crab",
                    RelatedEntityId = line.CrabId
                };
                _mediaAssets.Add(asset);
                urls.Add($"/api/media/{asset.Id:D}/content");
            }
            return urls;
        }
        public HarvestAssignmentService CreateService(HarvestSizeConfiguration configuration) =>
            new(UnitOfWork.Object, _currentUser.Object,
                new HarvestRecorder(UnitOfWork.Object, _currentUser.Object), Notifications.Object, configuration, _mediaStorage);
        public HarvestAssignment Assignment { get; }
        public List<HarvestAssignmentLine> Lines { get; }
        public List<Crab> Crabs { get; }
        public List<FrozenLot> FrozenLots { get; }
        public List<FrozenCrabItem> FrozenCrabItems { get; }
        public List<HarvestVoucher> Vouchers { get; }
        public List<MoltingRecord> MoltingRecords { get; }
        public List<CrabMortalityRecord> MortalityRecords { get; }
        public List<AiDetection> AiDetections { get; } = new();
        public List<Alert> Alerts { get; } = new();

        public Mock<INotificationService> Notifications { get; } = new();


        /// <summary>
        /// Simulates the committed employee membership and session
        /// changes without modifying historical Harvest tasks.
        ///
        /// This helper does not execute the Staff reassignment
        /// application service or a database transaction.
        /// </summary>
        public void SimulateStaffReassignment(
            bool changeArea = true,
            bool changeManager = true)
        {
            var targetAreaId = changeArea
                ? DestinationAreaId
                : StaffMembership.FarmingAreaId;

            var targetManagerId = changeManager
                ? DestinationManagerId
                : StaffMembership.ManagerUserId;

            if (StaffMembership.FarmingAreaId == targetAreaId
                && StaffMembership.ManagerUserId == targetManagerId)
            {
                return;
            }

            var changedAt = DateTime.UtcNow;

            StaffMembership.Reassign(
                targetAreaId,
                targetManagerId,
                _administratorId,
                changedAt);

            StaffAccount.InvalidateSessionsForStaffReassignment(
                changedAt);
        }


        public Fixture(HarvestAssignmentStatus status, int lineCount, IMediaStorageService? mediaStorage = null,
            TimeProvider? timeProvider = null)
        {
            var staffId = Guid.NewGuid();
            var areaId = Guid.NewGuid();
            var rowId = Guid.NewGuid();

            _currentUser.Setup(x => x.UserId).Returns(staffId);
            _currentUser.Setup(x => x.IsAuthenticated).Returns(true);

            StaffAccount = new AppUser
            {
                Id = staffId,
                Role = UserRole.FarmStaff,
                IsActive = true,
                FullName = "Test Staff",
                OwningFarmAdministratorId = _administratorId,
                TokenVersion = 5,
                RefreshTokenVersion = 7
            };

            var staff = StaffAccount;

            Assignment = new HarvestAssignment
            {
                Id = Guid.NewGuid(),
                FarmingAreaId = areaId,
                AssignedToUserId = staffId,
                AssignedByUserId = _managerId,
                AssignmentCode = "HA-TEST",
                Status = status
            };

            Lines = Enumerable.Range(0, lineCount)
                .Select(_ => new HarvestAssignmentLine
                {
                    Id = Guid.NewGuid(),
                    HarvestAssignmentId = Assignment.Id,
                    CrabId = Guid.NewGuid(),
                    Status = status == HarvestAssignmentStatus.Assigned
                        ? HarvestAssignmentLineStatus.Assigned
                        : HarvestAssignmentLineStatus.InProgress
                })
                .ToList();

            Assignment.Lines = Lines;

            var boxes = new List<Box>();
            Crabs = new List<Crab>();

            foreach (var (line, index) in Lines.Select((line, index) => (line, index)))
            {
                var boxId = Guid.NewGuid();

                line.CrabCode = $"CRAB-{index + 1}";
                line.BoxId = boxId;
                line.BoxCode = $"BOX-{index + 1}";

                Crabs.Add(new Crab
                {
                    Id = line.CrabId,
                    Code = line.CrabCode,
                    Status = CrabStatus.Alive,
                    Condition = CrabCondition.Normal,
                    StockedAt = DateTime.UtcNow.AddDays(-10),
                    BoxId = boxId
                });

                boxes.Add(new Box
                {
                    Id = boxId,
                    Code = line.BoxCode!,
                    FarmingRowId = rowId,
                    Status = "Occupied",
                    IsOccupied = true
                });
            }

            FrozenLots =
            [
                new FrozenLot
                {
                    Id = Guid.NewGuid(),
                    LotCode = "FROZEN-TEST",
                    FarmingAreaId = areaId,
                    FrozenDate = DateTime.UtcNow.Date,
                    ExpiryDate = DateTime.UtcNow.Date.AddMonths(6),
                    IsOpenForInbound = true
                }
            ];
            FrozenCrabItems = [];

            var rows = new List<FarmingRow>
            {
                new()
                {
                    Id = rowId,
                    FarmingAreaId = areaId,
                    Code = "ROW-1",
                    Name = "Row 1"
                }
            };

            Vouchers = new List<HarvestVoucher>();
            MoltingRecords = new List<MoltingRecord>();
            MortalityRecords = new List<CrabMortalityRecord>();

            var harvestLines = new List<HarvestLine>();
            var harvestHistories = new List<CrabHarvestHistory>();
            var crabStatusHistories = new List<CrabStatusHistory>();
            var boxStatusHistories = new List<BoxStatusHistory>();


            var administrator =
                CreateAdministrator(_administratorId);

            var originalManager =
                CreateManager(_managerId, _administratorId);

            originalManager.FullName = "Test Manager";

            var destinationManager =
                CreateManager(
                    DestinationManagerId,
                    _administratorId);

            destinationManager.FullName = "Destination Manager";

            var replacementStaff = new AppUser
            {
                Id = _replacementId,
                Role = UserRole.FarmStaff,
                IsActive = true,
                FullName = "Replacement",
                OwningFarmAdministratorId = _administratorId
            };

            var authorizationUsers = new List<AppUser>
        {
            staff,
            administrator,
            originalManager,
            destinationManager,
            replacementStaff
        };

            UnitOfWork.Setup(x => x.Users)
                .Returns(CreateRepository(authorizationUsers).Object);
            UnitOfWork.Setup(x => x.CrabWeightHistories)
                .Returns(CreateRepository(new List<CrabWeightHistory>()).Object);
            UnitOfWork.Setup(x => x.HarvestWeightReviews)
                .Returns(CreateRepository(new List<HarvestWeightReview>()).Object);

            var managerAssignments =
                new List<FarmManagerAssignment>
                {
                CreateManagerAssignment(
                    _managerId,
                    areaId,
                    _administratorId),

                CreateManagerAssignment(
                    _managerId,
                    DestinationAreaId,
                    _administratorId),

                CreateManagerAssignment(
                    DestinationManagerId,
                    areaId,
                    _administratorId),

                CreateManagerAssignment(
                    DestinationManagerId,
                    DestinationAreaId,
                    _administratorId)
                };

            UnitOfWork.Setup(x => x.FarmManagerAssignments)
                .Returns(CreateRepository(managerAssignments).Object);


            StaffMembership = new FarmStaffAssignment
            {
                Id = Guid.NewGuid(),
                StaffUserId = staffId,
                ManagerUserId = _managerId,
                FarmingAreaId = areaId,
                AssignedByUserId = _administratorId
            };

            StaffMembershipRepository = CreateRepository(
                new List<FarmStaffAssignment>
                {
                    StaffMembership,

                    new FarmStaffAssignment
                    {
                        StaffUserId = _replacementId,
                        ManagerUserId = _managerId,
                        FarmingAreaId = areaId,
                        AssignedByUserId = _administratorId
                    }
                });

            UnitOfWork.Setup(x => x.FarmStaffAssignments)
                .Returns(StaffMembershipRepository.Object);

            UnitOfWork.Setup(x => x.HarvestAssignments)
                .Returns(CreateRepository([Assignment]).Object);
            UnitOfWork.Setup(x => x.HarvestAssignmentLines)
                .Returns(CreateRepository(Lines).Object);
            UnitOfWork.Setup(x => x.Crabs)
                .Returns(CreateRepository(Crabs).Object);
            UnitOfWork.Setup(x => x.AiDetections)
                .Returns(CreateRepository(AiDetections).Object);
            UnitOfWork.Setup(x => x.Alerts)
                .Returns(CreateRepository(Alerts).Object);
            UnitOfWork.Setup(x => x.FrozenLots)
                .Returns(CreateRepository(FrozenLots).Object);
            UnitOfWork.Setup(x => x.FrozenCrabItems)
                .Returns(CreateRepository(FrozenCrabItems).Object);
            UnitOfWork.Setup(u => u.OperationLogs).Returns(Mock.Of<IRepository<OperationLog>>());
            UnitOfWork.Setup(x => x.Boxes)
                .Returns(CreateRepository(boxes).Object);
            UnitOfWork.Setup(x => x.FarmingRows)
                .Returns(CreateRepository(rows).Object);

            var originalArea =
                CreateOwnedArea(areaId, administrator);

            originalArea.Code = "AREA-1";
            originalArea.Name = "Area 1";

            var destinationArea =
                CreateOwnedArea(
                    DestinationAreaId,
                    administrator);

            destinationArea.Code = "AREA-2";
            destinationArea.Name = "Area 2";

            UnitOfWork.Setup(x => x.FarmingAreas)
                .Returns(CreateRepository(
                    new List<FarmingArea>
                    {
            originalArea,
            destinationArea
                    }).Object);


            UnitOfWork.Setup(x => x.CrabHarvestHistories)
                .Returns(CreateRepository(harvestHistories).Object);
            UnitOfWork.Setup(x => x.CrabStatusHistories)
                .Returns(CreateRepository(crabStatusHistories).Object);
            UnitOfWork.Setup(x => x.MoltingRecords)
                .Returns(CreateRepository(MoltingRecords).Object);
            UnitOfWork.Setup(x => x.CrabMortalityRecords)
                .Returns(CreateRepository(MortalityRecords).Object);
            UnitOfWork.Setup(x => x.BoxStatusHistories)
                .Returns(CreateRepository(boxStatusHistories).Object);
            UnitOfWork.Setup(x => x.CrabBoxAllocations)
                .Returns(CreateRepository(new List<CrabBoxAllocation>()).Object);
            UnitOfWork.Setup(x => x.HarvestLines)
                .Returns(CreateRepository(harvestLines).Object);

            VoucherRepository = CreateRepository(Vouchers);
            UnitOfWork.Setup(x => x.HarvestVouchers)
                .Returns(VoucherRepository.Object);

            UnitOfWork.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(1);

            var storage = new Mock<IMediaStorageService>();
            storage.SetupGet(x => x.ProviderName).Returns("GoogleDrive");
            storage.Setup(x => x.DownloadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => new MemoryStream([1, 2, 3]));
            storage.Setup(x => x.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(),
                    It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>(), false))
                .ReturnsAsync(() => new MediaUploadResult($"archived/{Guid.NewGuid():N}", null, null, null, 3));
            _mediaStorage = mediaStorage ?? storage.Object;
            UnitOfWork.Setup(x => x.MediaAssets).Returns(CreateRepository(_mediaAssets).Object);

            Service = new HarvestAssignmentService(
    UnitOfWork.Object,
    _currentUser.Object,
    new HarvestRecorder(UnitOfWork.Object, _currentUser.Object),
    Notifications.Object, mediaStorage: _mediaStorage, timeProvider: timeProvider);
        }
    }

    private static Mock<IRepository<T>> CreateRepository<T>(List<T> items)
        where T : BaseEntity
    {
        var repository = new Mock<IRepository<T>>();

        repository.Setup(x => x.GetByIdAsync(
                It.IsAny<Guid>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) =>
                items.FirstOrDefault(item => item.Id == id));

        repository.Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => (IEnumerable<T>)items.ToList());

        repository.Setup(x => x.FindAsync(
                It.IsAny<Expression<Func<T, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((Expression<Func<T, bool>> predicate, CancellationToken _) =>
                items.Where(predicate.Compile()).ToList());

        repository.Setup(x => x.FirstOrDefaultAsync(
                It.IsAny<Expression<Func<T, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((Expression<Func<T, bool>> predicate, CancellationToken _) =>
                items.FirstOrDefault(predicate.Compile()));

        repository.Setup(x => x.AnyAsync(
                It.IsAny<Expression<Func<T, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((Expression<Func<T, bool>> predicate, CancellationToken _) =>
                items.Any(predicate.Compile()));

        repository.Setup(x => x.AddAsync(
                It.IsAny<T>(),
                It.IsAny<CancellationToken>()))
            .Callback<T, CancellationToken>((item, _) => items.Add(item))
            .Returns(Task.CompletedTask);

        repository.Setup(x => x.Update(It.IsAny<T>()));

        repository.Setup(x => x.Remove(It.IsAny<T>()))
            .Callback<T>(item => items.Remove(item));

        repository.Setup(x => x.CountAsync(
                It.IsAny<Expression<Func<T, bool>>?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((Expression<Func<T, bool>>? predicate, CancellationToken _) =>
                predicate is null
                    ? items.Count
                    : items.Count(predicate.Compile()));

        repository.Setup(x => x.Query())
            .Returns(() => items.AsQueryable());

        return repository;
    }
}
