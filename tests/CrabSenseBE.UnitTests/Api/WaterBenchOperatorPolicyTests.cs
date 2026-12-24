using System.Reflection;
using System.Text.Json;
using CrabSenseBE.Api.Controllers;
using CrabSenseBE.Api.Services;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Moq;

namespace CrabSenseBE.UnitTests.Api;

public sealed class WaterBenchOperatorPolicyTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 1, 0, 0, DateTimeKind.Utc);
    private static WaterBenchOperatorRequest Request(string action = "manual") => new(
        Guid.NewGuid(), Guid.NewGuid(), 4, Guid.NewGuid(), "0123456789abcdef", action,
        "Operator inspected the current setup", Mask: action == "manual" ? 7 : 0);

    private static WaterBenchControlSnapshot Snapshot(WaterBenchOperatorRequest request, DateTime? observed = null,
        bool remote = true, Guid? prompt = null) => new()
    {
        StationId = request.StationId, ConfigurationVersion = request.ExpectedConfigurationVersion,
        ConnectionId = request.ExpectedConnectionId, BootId = request.ExpectedBootId,
        ReceivedAt = Now, ObservedAt = observed ?? Now,
        StatusJson = JsonSerializer.Serialize(new
        {
            remoteControlEnabled = remote, controlEnabled = true, scheduleReadiness = "ready",
            activeBatch = request.ExpectedBatchId,
            operatorPrompt = prompt is null ? null : new { promptId = prompt, action = request.Action,
                channel = request.Id, captureId = request.CaptureId }
        }, WaterBenchOperatorPolicy.Json)
    };

    [Fact]
    public void OnlyFarmAdministratorCanSubmitAndEdgeRequiresKioskAuthentication()
    {
        Assert.Equal(AppRoles.FarmAdministrator, typeof(WaterBenchControlController).GetCustomAttribute<AuthorizeAttribute>()!.Roles);
        Assert.Null(typeof(WaterBenchControlController).GetMethod(nameof(WaterBenchControlController.Enqueue))!.GetCustomAttribute<AllowAnonymousAttribute>());
        Assert.NotNull(typeof(WaterBenchControlSyncController).GetMethod(nameof(WaterBenchControlSyncController.Exchange))!.GetCustomAttribute<AllowAnonymousAttribute>());
    }

    [Fact]
    public async Task WrongFarmIsRejectedBeforeAnyCommandCanBeQueued()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var actor = new AppUser { Role = UserRole.FarmAdministrator, IsActive = true };
        var owned = new FarmingArea { Administrators = [actor], Code = "OWNED" };
        var other = new FarmingArea { Code = "OTHER" };
        db.Set<AppUser>().Add(actor); db.FarmingAreas.AddRange(owned, other); await db.SaveChangesAsync();
        var user = new Mock<ICurrentUserService>(); user.SetupGet(x => x.IsAuthenticated).Returns(true); user.SetupGet(x => x.UserId).Returns(actor.Id);
        var controller = new WaterBenchControlController(db, new UnitOfWork(db), user.Object, new ConfigurationBuilder().Build())
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        var error = await Assert.ThrowsAsync<AppException>(() => controller.Enqueue(other.Id, Request(), default));
        Assert.Equal(403, error.StatusCode);
        Assert.Empty(db.WaterBenchOperatorCommands);
    }

    [Fact]
    public async Task InvalidKioskKeyCannotStoreSnapshotOrClaimCommand()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var kiosks = new Mock<IKioskProvisioningService>();
        kiosks.Setup(x => x.GetSessionAsync("invalid", It.IsAny<CancellationToken>())).ThrowsAsync(AppException.Unauthorized());
        var controller = new WaterBenchControlSyncController(db, kiosks.Object, new ConfigurationBuilder().Build())
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        controller.Request.Headers["X-Kiosk-Key"] = "invalid";
        var sync = new WaterBenchControlSyncRequest(Guid.NewGuid(), 1, Guid.NewGuid(), null, Now,
            JsonSerializer.SerializeToElement(new { }), JsonSerializer.SerializeToElement(new { }));
        var error = await Assert.ThrowsAsync<AppException>(() => controller.Exchange(sync, default));
        Assert.Equal(401, error.StatusCode);
        Assert.Empty(db.WaterBenchControlSnapshots);
    }

    [Fact]
    public void RepostedOldSnapshotCannotBecomeFreshByServerReceiptAlone()
    {
        var request = Request();
        var old = Snapshot(request, Now.AddSeconds(-16));
        Assert.False(WaterBenchOperatorPolicy.Fresh(old, 4, Now));
        Assert.Throws<AppException>(() => WaterBenchOperatorPolicy.EnsureBinding(request, old, 4, Now));
        Assert.False(WaterBenchOperatorPolicy.Fresh(Snapshot(request, Now.AddSeconds(6)), 4, Now));
        Assert.True(WaterBenchOperatorPolicy.Fresh(Snapshot(request), 4, Now));
    }

    [Fact]
    public void DisabledRemoteControlChangedBootAndConfigurationRejectEvenFreshState()
    {
        var request = Request();
        Assert.Throws<AppException>(() => WaterBenchOperatorPolicy.EnsureBinding(request, Snapshot(request, remote: false), 4, Now));
        Assert.Throws<AppException>(() => WaterBenchOperatorPolicy.EnsureBinding(request, Snapshot(request), 5, Now));
        var snapshot = Snapshot(request); snapshot.BootId = "ffffffffffffffff";
        Assert.Throws<AppException>(() => WaterBenchOperatorPolicy.EnsureBinding(request, snapshot, 4, Now));
        snapshot = Snapshot(request); snapshot.ConnectionId = Guid.NewGuid();
        Assert.Throws<AppException>(() => WaterBenchOperatorPolicy.EnsureBinding(request, snapshot, 4, Now));
    }

    [Fact]
    public void AConfirmationCannotApplyToAnotherPromptBatchOrCapture()
    {
        var prompt = Guid.NewGuid();
        var request = Request("image") with { Id = 2, CaptureId = 42, ExpectedBatchId = "fedcba9876543210", ExpectedPromptId = prompt };
        WaterBenchOperatorPolicy.Validate(request);
        var snapshot = Snapshot(request, prompt: prompt);
        WaterBenchOperatorPolicy.EnsureBinding(request, snapshot, 4, Now);
        Assert.Throws<AppException>(() => WaterBenchOperatorPolicy.EnsureBinding(request with { ExpectedPromptId = Guid.NewGuid() }, snapshot, 4, Now));
        Assert.Throws<AppException>(() => WaterBenchOperatorPolicy.EnsureBinding(request with { ExpectedBatchId = "aaaaaaaaaaaaaaaa" }, snapshot, 4, Now));
        Assert.Throws<AppException>(() => WaterBenchOperatorPolicy.EnsureBinding(request with { CaptureId = 43 }, snapshot, 4, Now));
    }

    [Fact]
    public void ProfilesAreBoundedAndNeverAcceptRawCommandsOrExtraValues()
    {
        WaterBenchOperatorPolicy.Validate(Request("assayProfile") with { Id = 2, Values = [0, 10000, 1, 65535, 1, 1, 10000] });
        WaterBenchOperatorPolicy.Validate(Request("cleanProfile") with { Id = 1, Values = [0, 9999, 60000, 1, 10000, 2] });
        WaterBenchOperatorPolicy.Validate(Request("cleanStart") with {Mask=7});
        Assert.Throws<AppException>(() => WaterBenchOperatorPolicy.Validate(Request("cleanStart") with {Mask=1}));
        foreach (uint[] v in new uint[][] { [0,9999,60000,2,400,2], [0,3000,59999,400,400,2],
            [0,3000,60000,400,400,1], [1,3000,60000,400,400,2] })
            Assert.Throws<AppException>(() => WaterBenchOperatorPolicy.Validate(Request("cleanProfile") with { Id=2,Values=v }));
        Assert.Throws<AppException>(() => WaterBenchOperatorPolicy.Validate(Request("manual") with { Values = [1] }));
        Assert.Throws<AppException>(() => WaterBenchOperatorPolicy.Validate(Request("assayProfile") with { Id = 1, Values = [0, 1, 65536, 1, 1, 1] }));
        Assert.Throws<AppException>(() => WaterBenchOperatorPolicy.Validate(Request("cleanProfile") with { Id = 1, Values = [1, 1, 60001, 1, 1, 1] }));
        Assert.Throws<AppException>(() => WaterBenchOperatorPolicy.Validate(Request("cleanProfile") with { Id = 1, Values = [1, 1, 0, 1, 1, 6] }));
        Assert.Throws<AppException>(() => WaterBenchOperatorPolicy.Validate(Request("batch start manual 7")));
        Assert.Throws<AppException>(() => WaterBenchOperatorPolicy.Validate(Request("recovery")));
        WaterBenchOperatorPolicy.Validate(Request("recovery") with { InspectionConfirmed = true });
        WaterBenchOperatorPolicy.Validate(Request("batchReset") with { InspectionConfirmed = true });
        WaterBenchOperatorPolicy.Validate(Request("cleanReset") with { InspectionConfirmed = true });
        Assert.Throws<AppException>(() => WaterBenchOperatorPolicy.Validate(Request("manual") with { InspectionConfirmed = true }));
    }

    [Fact]
    public void DeploymentMigrationOnlyAddsControlTablesAndIndexes()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=localhost;Database=unused;Username=unused").Options);
        var sql = db.GetService<IMigrator>().GenerateScript(
            "20261207001500_BackfillAiMoltingStartedAt", "20261207010000_WaterBenchOperatorControl");
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(sql, "CREATE TABLE ").Count);
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(sql, "CREATE (?:UNIQUE )?INDEX ").Count);
        Assert.Contains("CREATE TABLE be.\"WaterBenchControlSnapshots\"", sql);
        Assert.Contains("CREATE TABLE be.\"WaterBenchOperatorCommands\"", sql);
        Assert.Contains("CREATE UNIQUE INDEX \"IX_WaterBenchOperatorCommands_StationId_RequestId\"", sql);
        Assert.DoesNotContain("ALTER TABLE", sql);
        Assert.DoesNotContain("DROP ", sql);
        Assert.DoesNotContain("CrabLot", sql);
        Assert.DoesNotContain("UPDATE ", sql);
    }

    [Fact]
    public void LostDeliveryBecomesUnknownAndCannotTurnBackIntoPending()
    {
        var requestId = Guid.NewGuid();
        var command = new WaterBenchOperatorCommand { RequestId = requestId, Status = "dispatched", DispatchedAt = Now,
            CreatedAt = Now, ExpiresAt = Now.AddSeconds(30) };
        WaterBenchOperatorPolicy.Expire(command, Now.AddMinutes(3));
        Assert.Equal("unknown_no_replay", command.Status);
        WaterBenchOperatorPolicy.ApplyOutcome(command, new(requestId, "awaiting_ack"), Now.AddMinutes(3));
        Assert.Equal("unknown_no_replay", command.Status);
        WaterBenchOperatorPolicy.ApplyOutcome(command, new(requestId, "acknowledged", "Actual recorded firmware ACK"), Now.AddMinutes(4));
        Assert.Equal("acknowledged", command.Status);
        Assert.Throws<AppException>(() => WaterBenchOperatorPolicy.ApplyOutcome(command, new(requestId, "rejected"), Now.AddMinutes(4)));
        Assert.Throws<AppException>(() => WaterBenchOperatorPolicy.ApplyOutcome(command, new(requestId, "pending"), Now.AddMinutes(4)));
    }

    [Fact]
    public void UndeliveredExpiredCommandCannotAcquireAnAcknowledgement()
    {
        var command = new WaterBenchOperatorCommand { RequestId = Guid.NewGuid(), CreatedAt = Now, ExpiresAt = Now.AddSeconds(30) };
        WaterBenchOperatorPolicy.Expire(command, Now.AddSeconds(31));
        Assert.Equal("expired", command.Status);
        Assert.Null(command.DispatchedAt);
        Assert.Throws<AppException>(() => WaterBenchOperatorPolicy.ApplyOutcome(command, new(command.RequestId, "accepted"), Now.AddMinutes(1)));
    }

    [Fact]
    public void SnapshotEnvelopeCannotSpoofItsInnerConnection()
    {
        var connection = Guid.NewGuid();
        var sync = new WaterBenchControlSyncRequest(Guid.NewGuid(), 1, connection, "0123456789abcdef", Now,
            JsonSerializer.SerializeToElement(new { connection = Guid.NewGuid(), gatewayBootId = "0123456789abcdef" }),
            JsonSerializer.SerializeToElement(new { }));
        Assert.Throws<AppException>(() => WaterBenchOperatorPolicy.ValidateSync(sync, Now));
    }

    [Fact]
    public void Shared_pumps_require_confirmed_profiles_matching_the_requested_channels()
    {
        var request = Request() with { Mask = 5 };
        var snapshot = Snapshot(request);
        Assert.Throws<AppException>(() => WaterBenchOperatorPolicy.EnsureBinding(request, snapshot, 4, Now));
        var first = new uint[] { 0, 500, 100, 100, 300, 700 };
        var third = new uint[] { 0, 500, 150, 200, 400, 700 };
        void Stage(object last) => snapshot.StatusJson = JsonSerializer.Serialize(new
        {
            remoteControlEnabled = true, controlEnabled = true, scheduleReadiness = "ready",
            master = new { revision = 3 },
            pumpProfiles = new { assay = new Dictionary<int, object> { [1] = first, [3] = last } }
        });
        Stage(third);
        WaterBenchOperatorPolicy.EnsureBinding(request, snapshot, 4, Now);
        Assert.Throws<AppException>(() => WaterBenchOperatorPolicy.EnsureBinding(request with { Mask = 7 }, snapshot, 4, Now));
        third[1]++;
        Stage(third);
        Assert.Throws<AppException>(() => WaterBenchOperatorPolicy.EnsureBinding(request, snapshot, 4, Now));
        Stage(new object[] { 0, "500", 150, 200, 400, 700 });
        Assert.Throws<AppException>(() => WaterBenchOperatorPolicy.EnsureBinding(request, snapshot, 4, Now));
    }
}
