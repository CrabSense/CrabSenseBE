using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Alert;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Moq;
using System.Net;

namespace CrabSenseBE.UnitTests.Application;

public sealed class AlertRoundSevenTests
{
    private readonly DbContextOptions<AppDbContext> options = new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
    private static AlertService Service(AppDbContext db) =>
        new(new UnitOfWork(db), Mock.Of<INotificationService>());

    [Fact]
    public async Task Only_one_concurrent_transition_can_win()
    {
        await using var first = new AppDbContext(options);
        await using var second = new AppDbContext(options);
        var row = new Alert();
        first.Add(row);
        await first.SaveChangesAsync();
        var other = await second.Set<Alert>().SingleAsync();
        row.Status = AlertStatus.InProgress;
        await first.SaveChangesAsync();
        other.Status = AlertStatus.Resolved;
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
    }

    [Fact]
    public async Task Operational_writes_do_not_close_molting_or_accept_empty_resolution()
    {
        await using var db = new AppDbContext(options);
        var ai = new Alert { IncidentType = "crab_molting" };
        var other = new Alert();
        db.AddRange(ai,other);
        await db.SaveChangesAsync();
        var service = Service(db);
        await Assert.ThrowsAsync<AppException>(() => service.StartProcessingAsync(ai.Id,null));
        await Assert.ThrowsAsync<AppException>(() => service.AcknowledgeAsync(ai.Id,new(null)));
        await Assert.ThrowsAsync<AppException>(() => service.ResolveAsync(ai.Id,new(Note:"done")));
        await Assert.ThrowsAsync<AppException>(() => service.ResolveAsync(other.Id,new(Note:" ")));
        Assert.All(db.Set<Alert>(),a => Assert.Equal(AlertStatus.Active,a.Status));
    }

    [Fact]
    public async Task Closed_window_uses_resolution_time_and_separate_open_counts()
    {
        await using var db = new AppDbContext(options);
        var now = DateTime.UtcNow;
        var old = new Alert { CreatedAt=now.AddDays(-10), ResolvedAt=now.AddMinutes(-2), Status=AlertStatus.Resolved };
        db.AddRange(old,new Alert(),new Alert{Status=AlertStatus.InProgress},
            new Alert{Status=AlertStatus.Recovered,ResolvedAt=now});
        await db.SaveChangesAsync();
        var svc=Service(db);
        var count=(await svc.GetUnreadCountAsync()).Data!;
        Assert.Equal(1,count.UnreadCount);
        Assert.Equal(2,count.OpenCount);
        var page=await svc.QueryAsync(false,null,null,1,new(){From=now.AddDays(-1),To=now,PageSize=1},default);
        Assert.Equal(old.Id,Assert.Single(page.Data!).Id);
        await Assert.ThrowsAsync<AppException>(()=>svc.QueryAsync(true,null,null,null,new(){PageSize=201},default));
    }

    [Fact]
    public async Task Notification_page_excludes_other_users_read_and_private_delivery_rows()
    {
        await using var db = new AppDbContext(options);
        var owner = Guid.NewGuid();
        Notification Row(int minutes) => new() { UserId=owner, Title="notice", Body="body",
            Channel="in_app", CreatedAt=DateTime.UtcNow.AddMinutes(-minutes) };
        var old=Row(5);
        var other=Row(0);other.UserId=Guid.NewGuid();
        var hidden=Row(0);hidden.Channel="delivery";
        var seen=Row(0);seen.IsRead=true;
        db.AddRange(old,Row(1),other,hidden,seen);
        await db.SaveChangesAsync();
        var svc=new NotificationService(new UnitOfWork(db),Mock.Of<IHttpClientFactory>(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<NotificationService>.Instance,
            Microsoft.Extensions.Options.Options.Create(new CrabSenseBE.Application.Options.FcmOptions()),
            Microsoft.Extensions.Options.Options.Create(new CrabSenseBE.Application.Options.NotificationOptions()));
        var page=await svc.GetPageAsync(owner,true,false,false,2,1,false,default);
        Assert.Equal(old.Id,Assert.Single(page.Data!).Id);
    }

    private sealed class FakePush : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Calls++;
            if(Calls==1)throw new HttpRequestException();
            var result=new HttpResponseMessage(Calls==2?HttpStatusCode.ServiceUnavailable:HttpStatusCode.OK)
            { Content=new StringContent("{\"name\":\"accepted\"}") };
            result.Headers.RetryAfter=new(TimeSpan.Zero);
            return Task.FromResult(result);
        }
    }

    [Fact]
    public async Task Ambiguous_delivery_is_not_replayed_and_next_device_retries_explicit_failure()
    {
        var handler=new FakePush();
        using var http=new HttpClient(handler);
        Task<string> Send()=>NotificationService.DispatchDeviceAsync(http,"https://test.invalid","fake",new {},default);
        Assert.Equal("delivery_unknown",await Send());
        Assert.Equal("accepted",await Send());
        Assert.Equal(3,handler.Calls);
    }
}
