using CrabSenseBE.Api.Controllers;
using Microsoft.AspNetCore.Http;
using System.Linq.Expressions;
using System.Reflection;
using CrabSenseBE.Application.DTOs.Ops;
using CrabSenseBE.Application.Common;
using System.Text.Json;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using FluentAssertions;
using Moq;
using CrabSenseBE.UnitTests;

namespace CrabSenseBE.UnitTests.Application;

public class FarmOperationFollowsCrabTests
{
    [Fact]
    public async Task ListByBox_IncludesOpsOfCrabNowInThatBox()
    {
        var crabId = Guid.NewGuid();
        var oldBox = Guid.NewGuid();
        var newBox = Guid.NewGuid();
        var op = new FarmOperation
        {
            Id = Guid.NewGuid(),
            Type = "feeding",
            BoxIdsJson = JsonSerializer.Serialize(new[] { oldBox.ToString() }),
            CrabIdsJson = JsonSerializer.Serialize(new[] { crabId.ToString() }),
            Appetite = "many",
            Timestamp = DateTime.UtcNow.AddHours(-2)
        };

        var ops = new Mock<IRepository<FarmOperation>>();
        ops.Setup(r => r.Query()).Returns(new[] { op }.AsQueryable());

        var crabs = new Mock<IRepository<Crab>>();
        crabs.Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Crab, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { new Crab { Id = crabId, BoxId = newBox } });

        var uow = new Mock<IUnitOfWork>();
        uow.Setup(u => u.FarmOperations).Returns(ops.Object);
        uow.Setup(u => u.Crabs).Returns(crabs.Object);
        var current = ConfigureScope(uow, newBox);

        var result = await new FarmOperationService(uow.Object, current.Object)
            .ListByBoxAsync(newBox);

        result.Data.Should().ContainSingle(o => o.Id == op.Id);
    }

    [Fact]
    public async Task ListByCrab_IncludesLegacyBoxOnlyOpsWhileCrabLivedThere()
    {
        var crabId = Guid.NewGuid();
        var boxId = Guid.NewGuid();
        var op = new FarmOperation
        {
            Id = Guid.NewGuid(),
            Type = "inspection",
            BoxIdsJson = JsonSerializer.Serialize(new[] { boxId.ToString() }),
            CrabIdsJson = "[]",
            Timestamp = DateTime.UtcNow.AddHours(-3)
        };

        var ops = new Mock<IRepository<FarmOperation>>();
        ops.Setup(r => r.Query()).Returns(new[] { op }.AsQueryable());

        var allocs = new Mock<IRepository<CrabBoxAllocation>>();
        allocs.Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<CrabBoxAllocation, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new CrabBoxAllocation
                {
                    CrabId = crabId,
                    BoxId = boxId,
                    StartTime = DateTime.UtcNow.AddDays(-2),
                    EndTime = DateTime.UtcNow.AddHours(-1)
                }
            });

        var uow = new Mock<IUnitOfWork>();
        uow.Setup(u => u.FarmOperations).Returns(ops.Object);
        uow.Setup(u => u.CrabBoxAllocations).Returns(allocs.Object);
        var crabs = new Mock<IRepository<Crab>>();
        crabs.Setup(repo => repo.GetByIdAsync(crabId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Crab { Id = crabId });
        uow.Setup(unit => unit.Crabs).Returns(crabs.Object);
        var current = ConfigureScope(uow, boxId);

        var result = await new FarmOperationService(uow.Object, current.Object)
            .ListByCrabAsync(crabId);

        result.Data.Should().ContainSingle(o => o.Id == op.Id);
    }

    [Theory]
    [InlineData(10, "box_feeding")]
    [InlineData(null, "box_care")]
    public async Task Care_and_feeding_log_the_box_without_clearing_quarantine(int? quantity, string action)
    {
        var box = Guid.NewGuid();
        var crab = new Crab { Id = Guid.NewGuid(), BoxId = box, Status = CrabStatus.Quarantined,
            Condition = CrabCondition.Problem, StockedAt = DateTime.UtcNow.AddDays(-1) };
        var uow = new Mock<IUnitOfWork>();
        var logs = new Mock<IRepository<OperationLog>>();
        uow.Setup(u => u.OperationLogs).Returns(logs.Object);
        var current = ConfigureScope(uow, box);
        var crabs = new Mock<IRepository<Crab>>();
        crabs.Setup(r => r.GetByIdAsync(crab.Id, It.IsAny<CancellationToken>())).ReturnsAsync(crab);
        uow.Setup(x => x.Crabs).Returns(crabs.Object);
        var ops = new Mock<IRepository<FarmOperation>>();
        ops.Setup(r => r.AddAsync(It.IsAny<FarmOperation>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        uow.Setup(x => x.FarmOperations).Returns(ops.Object);
        var result = await new FarmOperationService(uow.Object, current.Object).CreateAsync(
            new CreateFarmOperationRequest("feeding", BoxIds: new[] { box.ToString() },
                CrabIds: new[] { crab.Id.ToString() }, Condition: "normal", Quantity: quantity));
        result.Success.Should().BeTrue();
        logs.Verify(r => r.AddAsync(It.Is<OperationLog>(log =>
            log.Action == action && log.EntityId == box && log.EntityType == "Box"
            && log.CreatedAt == result.Data!.Timestamp), It.IsAny<CancellationToken>()), Times.Once);
        crab.Status.Should().Be(CrabStatus.Quarantined);
        crab.Condition.Should().Be(CrabCondition.Problem);
        crabs.Verify(r => r.Update(It.IsAny<Crab>()), Times.Never);
    }

    [Fact]
    public async Task Feeding_future_timestamp_rejected_before_database_access()
    {
        var uow = new Mock<IUnitOfWork>(MockBehavior.Strict);
        var act = () => new FarmOperationService(uow.Object, Mock.Of<ICurrentUserService>()).CreateAsync(
            new CreateFarmOperationRequest("feeding", Timestamp: DateTime.UtcNow.AddHours(1)));
        (await act.Should().ThrowAsync<AppException>()).Which.StatusCode.Should().Be(400);
        uow.VerifyNoOtherCalls();
    }


    [Fact]
    public async Task R402_BatchUpdate_RejectsOwnedLogOutsideAssignedArea()
    {
        var uow = new Mock<IUnitOfWork> { DefaultValue = DefaultValue.Mock };
        var current = ConfigureScope(uow, Guid.NewGuid());
        var op = new FarmOperation { Id = Guid.NewGuid(), OperatorId = current.Object.UserId,
            Timestamp = DateTime.UtcNow, Notes = "before", BoxIdsJson = JsonSerializer.Serialize(new[] { Guid.NewGuid() }) };
        uow.Setup(x => x.FarmOperations.GetByIdAsync(op.Id, default)).ReturnsAsync(op);
        uow.Setup(x => x.FarmOperations.GetAllAsync(default)).ReturnsAsync(new[] { op });
        var inbox = await Dispatch(uow, current, "update_operation_log", op.Id, new() { ["notes"] = "after" });
        inbox.Status.Should().Be("failed");
        inbox.ErrorMessage.Should().Contain("khu");
        op.Notes.Should().Be("before");
    }

    [Theory]
    [InlineData(-1, null)]
    [InlineData(12, "/local/photo.jpg")]
    public async Task R403_BatchCreate_ValidatesAmountAndEvidence(int quantity, string? photo)
    {
        var box = Guid.NewGuid();
        var uow = new Mock<IUnitOfWork> { DefaultValue = DefaultValue.Mock };
        var current = ConfigureScope(uow, box);
        var crab = new Crab { Id = Guid.NewGuid(), BoxId = box, StockedAt = DateTime.UtcNow.AddHours(-1) };
        uow.Setup(x => x.Crabs.GetByIdAsync(crab.Id, default)).ReturnsAsync(crab);
        uow.Setup(x => x.MediaAssets.FirstOrDefaultAsync(It.IsAny<Expression<Func<MediaAsset,bool>>>(), default))
            .ReturnsAsync((MediaAsset?)null);
        var inbox = await Dispatch(uow, current, "create_operation_log", Guid.NewGuid(), new()
        {
            ["type"] = "feeding", ["quantity"] = quantity, ["boxIds"] = new[] { box.ToString() },
            ["crabIds"] = new[] { crab.Id.ToString() }, ["photoUrls"] = photo == null ? Array.Empty<string>() : new[] { photo }
        });
        inbox.Status.Should().Be("failed");
        inbox.ErrorMessage.Should().NotContain("Không thể thực hiện");
        if (photo != null) inbox.ErrorMessage.Should().Contain("Ảnh");
        uow.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    private static async Task<SyncInboxItem> Dispatch(Mock<IUnitOfWork> uow, Mock<ICurrentUserService> current,
        string type, Guid id, Dictionary<string, object?> payload)
    {
        var controller = new SyncQueueStubController(null!, uow.Object, null!, current.Object)
        {
            ControllerContext = new() { HttpContext = new DefaultHttpContext() }
        };
        var item = new SyncBatchItem { OperationType = type, EntityId = id.ToString(), Payload = payload,
            IdempotencyKey = "test", ClientUpdatedAt = DateTimeOffset.UtcNow };
        var inbox = new SyncInboxItem();
        var method = typeof(SyncQueueStubController).GetMethod("ApplyMobileOp", BindingFlags.NonPublic | BindingFlags.Instance)!;
        await (Task)method.Invoke(controller, new object[] { item, inbox, new List<string>(), new List<string>() })!;
        return inbox;
    }

    [Fact]
    public async Task R405_Create_RetryIsIdempotentOnlyForSamePayload()
    {
        var box = Guid.NewGuid();
        var uow = new Mock<IUnitOfWork> { DefaultValue = DefaultValue.Mock };
        var current = ConfigureScope(uow, box);
        var crab = new Crab { Id = Guid.NewGuid(), BoxId = box, StockedAt = DateTime.UtcNow.AddHours(-1) };
        uow.Setup(x => x.Crabs.GetByIdAsync(crab.Id, default)).ReturnsAsync(crab);
        var id = Guid.NewGuid();
        FarmOperation? saved = null;
        uow.Setup(x => x.FarmOperations.GetByIdAsync(id, default)).ReturnsAsync(() => saved);
        uow.Setup(x => x.FarmOperations.AddAsync(It.IsAny<FarmOperation>(), default))
            .Callback<FarmOperation,CancellationToken>((op, _) => saved = op).Returns(Task.CompletedTask);
        var service = new FarmOperationService(uow.Object, current.Object);
        var request = new CreateFarmOperationRequest("feeding", new[] { box.ToString() }, Quantity: 5,
            Timestamp: DateTime.UtcNow, CrabIds: new[] { crab.Id.ToString() }, Id: id);
        await service.CreateAsync(request);
        (await service.CreateAsync(request)).Data!.Id.Should().Be(id);
        var changed = () => service.CreateAsync(request with { Quantity = 7 });
        (await changed.Should().ThrowAsync<AppException>()).Which.StatusCode.Should().Be(409);
        uow.Verify(x => x.SaveChangesAsync(default), Times.Once);
    }

    [Fact]
    public async Task R407_FirstOpenAlertWinsOverBoxUpdateAndRepeatedAlerts()
    {
        var box = new Box { Id = Guid.NewGuid(), Status = BoxStatuses.Molting, UpdatedAt = DateTime.UtcNow };
        var first = DateTime.UtcNow.AddHours(-2);
        var uow = new Mock<IUnitOfWork> { DefaultValue = DefaultValue.Mock };
        var current = ConfigureScope(uow, box.Id);
        uow.Setup(x => x.Boxes.FindAsync(It.IsAny<Expression<Func<Box,bool>>>(), default)).ReturnsAsync(new[] { box });
        var alerts = new[] { first.AddHours(1), first }.Select(at => new Alert { SourceId = box.Id.ToString(),
            IncidentType = "crab_molting", SourceType = "Box", CreatedAt = at, Status = AlertStatus.Active }).ToArray();
        uow.Setup(x => x.Alerts.FindAsync(It.IsAny<Expression<Func<Alert,bool>>>(), default))
            .ReturnsAsync((Expression<Func<Alert,bool>> filter, CancellationToken _) => alerts.Where(filter.Compile()).ToArray());
        var result = await new OperationLogService(uow.Object, current.Object).GetTodayTasksAsync();
        result.Data!.Single(t => t.Id.StartsWith("molt-")).Deadline.Should().Be(first.AddHours(3));
    }

private static Mock<ICurrentUserService> ConfigureScope(
    Mock<IUnitOfWork> uow,
    Guid boxId)
{
    var userId = Guid.NewGuid();
    var areaId = Guid.NewGuid();
    var rowId = Guid.NewGuid();

    var current = new Mock<ICurrentUserService>();

    current.SetupGet(service => service.IsAuthenticated)
        .Returns(true);

    current.SetupGet(service => service.UserId)
        .Returns(userId);

    uow.SetupSingleAreaStaff(userId, areaId);

    var boxes = new Mock<IRepository<Box>>();

    boxes.Setup(repo => repo.GetByIdAsync(
            boxId,
            It.IsAny<CancellationToken>()))
        .ReturnsAsync(new Box
        {
            Id = boxId,
            FarmingRowId = rowId,
            Code = "BOX"
        });

    var rows = new Mock<IRepository<FarmingRow>>();

    rows.Setup(repo => repo.GetByIdAsync(
            rowId,
            It.IsAny<CancellationToken>()))
        .ReturnsAsync(new FarmingRow
        {
            Id = rowId,
            FarmingAreaId = areaId,
            Code = "ROW"
        });

    uow.Setup(unit => unit.Boxes)
        .Returns(boxes.Object);

    uow.Setup(unit => unit.FarmingRows)
        .Returns(rows.Object);

    return current;
}

}
