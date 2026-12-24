using CrabSenseBE.Api.Services;
using CrabSenseBE.Api.Controllers;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Kiosk;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Moq;
using System.Text.Json;

namespace CrabSenseBE.UnitTests.Api;

public sealed class WaterBenchTwinTests
{
    [Fact]
    public async Task OnlyBoundKioskCanSendAndOnlyAssignedAreaCanRead()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        using var feed = new WaterBenchTwinFeed();
        var actor = new AppUser { Role=UserRole.FarmAdministrator,IsActive=true };
        var area = new FarmingArea { Administrators=[actor],Code="A" };
        var other = new FarmingArea { Code="B" };
        var kiosk = new FarmKiosk { FarmingAreaId=area.Id,Code="WB" };
        var station = new WaterBenchStation { KioskId=kiosk.Id,MasterHardwareId="123456789abc",SlaveHardwareId="123456789abd" };
        var snapshot = new WaterBenchControlSnapshot {
            StationId=station.Id,ConnectionId=Guid.NewGuid(),BootId="0123456789abcdef",
            ObservedAt=DateTime.UtcNow,ReceivedAt=DateTime.UtcNow,
            StatusJson="""{"identified":true,"recoveryRequired":false,"master":{"hardwareId":"123456789abc","outputsEnabled":true},"slave":{"hardwareId":"123456789abd","outputsEnabled":true}}"""
        };
        db.AddRange(actor,area,other,kiosk,station,snapshot);
        await db.SaveChangesAsync();
        var sessions=new Mock<IKioskProvisioningService>();
        sessions.Setup(k=>k.GetSessionAsync("fixture",It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResponse<KioskSessionDto>.Ok(new(kiosk.Id,"WB","site","Online")));
        var edge=new WaterBenchEdgeTwinController(db,sessions.Object,feed)
            {ControllerContext=new ControllerContext { HttpContext=new DefaultHttpContext() }};
        edge.Request.Headers["X-Kiosk-Key"]="fixture";
        var user=Mock.Of<ICurrentUserService>(u=>u.IsAuthenticated && u.UserId==actor.Id);
        var web=new WaterBenchTwinController(db,new UnitOfWork(db),user,feed)
            {ControllerContext=new ControllerContext { HttpContext=new DefaultHttpContext() }};
        var denied=await Assert.ThrowsAsync<AppException>(()=>web.Get(other.Id,0,default));
        Assert.Equal(403,denied.StatusCode);
        var update=new TwinUpload(station.Id,station.ConfigurationVersion,snapshot.ConnectionId,snapshot.BootId,
            station.MasterHardwareId,station.SlaveHardwareId,new(8,DateTimeOffset.UtcNow,true,4,0,2,[]));
        await Assert.ThrowsAsync<AppException>(()=>edge.Post(update with {ConnectionId=Guid.NewGuid()},default));
        Assert.IsType<NoContentResult>(await edge.Post(update,default));
        var response=Assert.IsType<OkObjectResult>(await web.Get(area.Id,0,default));
        var view=JsonSerializer.SerializeToElement(response.Value,WaterBenchOperatorPolicy.Json).GetProperty("data");
        Assert.Equal("live",view.GetProperty("state").GetString());
        Assert.Equal(4,view.GetProperty("reading").GetProperty("local").GetInt32());
        Assert.False(view.GetProperty("physicalFlowMeasured").GetBoolean());
        Assert.Empty(db.WaterBenchOperatorCommands);
        Assert.False(db.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task WaitIsSignalledOnlyForSameConnectionAndReplaysAreRejected()
    {
        // Test connection isolation independently of thread scheduling and the three-second expiry.
        var now = DateTimeOffset.UtcNow;
        var clock = new Mock<TimeProvider>();
        clock.Setup(t=>t.GetUtcNow()).Returns(now);
        using var feed = new WaterBenchTwinFeed(clock.Object);
        var scope = new TwinScope(Guid.NewGuid(),2,Guid.NewGuid(),"0123456789abcdef");
        var sample = new TwinReading(1,now,true,0,1,1,[new(1,now,0,1,1)]);
        var task = feed.Next(scope,0,default);
        Assert.True(feed.Publish(scope with {ConnectionId=Guid.NewGuid()},sample,now));
        Assert.False(task.IsCompleted);
        Assert.True(feed.Publish(scope,sample,now));
        Assert.Equal(sample,await task);
        Assert.False(feed.Publish(scope,sample,now));
        Assert.False(feed.Publish(scope,sample with {Sequence=2,ObservedAt=now.AddSeconds(-1)},now));
        Assert.False(WaterBenchTwinFeed.Valid(sample,now.AddSeconds(3)));
        clock.Setup(t=>t.GetUtcNow()).Returns(now.AddSeconds(3));
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>feed.Next(scope,0,canceled.Token));
        Assert.False(WaterBenchTwinFeed.Valid(sample with {Dosing=8},now));
        Assert.False(WaterBenchTwinFeed.Valid(sample with {Local=1},now));
        Assert.False(WaterBenchTwinFeed.Valid(sample with {Linked=false},now));
        Assert.False(WaterBenchTwinFeed.Valid(sample with {Dosing=0,Local=6},now)); // Y6 cannot target one vial.
        var flush=sample with {Dosing=0,Local=6,Vial=0,RelayMask=60,Recent=[new(1,now,6,0,0,60)]};
        Assert.True(WaterBenchTwinFeed.Valid(flush,now));
        Assert.True(WaterBenchTwinFeed.Valid(flush with {Local=3,RelayMask=28},now));
        Assert.False(WaterBenchTwinFeed.Valid(flush with {Local=1,RelayMask=1},now));
        Assert.False(WaterBenchTwinFeed.Valid(flush with {RelayMask=124},now));
        Assert.False(WaterBenchTwinFeed.Valid(flush with {Recent=[new(1,now,6,0,0,61)]},now));
    }

    [Fact]
    public void RequireActiveStationAndBothIdentifiedBoards()
    {
        var now=DateTime.UtcNow;
        var station=new WaterBenchStation { MasterHardwareId="123456789abc",SlaveHardwareId="123456789abd" };
        var s=new WaterBenchControlSnapshot {
            StationId=station.Id,ConnectionId=Guid.NewGuid(),BootId="0123456789abcdef",
            ObservedAt=now,ReceivedAt=now,
            StatusJson="""{"identified":true,"recoveryRequired":false,"master":{"hardwareId":"123456789abc","outputsEnabled":true},"slave":{"hardwareId":"123456789abd","outputsEnabled":true}}"""
        };
        Assert.True(WaterBenchTwinFeed.Matches(station,s,now));
        Assert.False(WaterBenchTwinFeed.Matches(station,s,now.AddMinutes(1)));
        station.SlaveHardwareId="123456789abe";
        Assert.False(WaterBenchTwinFeed.Matches(station,s,now));
    }
}
