using CrabSenseBE.Application.DTOs.Alert;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Options;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;

namespace CrabSenseBE.UnitTests.Application;

/// <summary>Unit test: seed kênh thông báo (gồm Zalo) + mark read.</summary>
public class NotificationServiceTests
{
    private readonly Mock<IUnitOfWork> _uow = new();
    private readonly Mock<IHttpClientFactory> _httpClientFactory = new();
    private readonly Mock<ILogger<NotificationService>> _logger = new();
    private readonly IOptions<FcmOptions> _fcm = Options.Create(new FcmOptions());
    private readonly IOptions<NotificationOptions> _fallback = Options.Create(new NotificationOptions());

    private NotificationService Create() =>
        new(_uow.Object, _httpClientFactory.Object, _logger.Object, _fcm, _fallback);

    [Fact]
    public async Task InboxDisplaysNamesForLegacyHarvestAndFrozenLotNotifications()
    {
        var userId = Guid.NewGuid();
        var assignment = new HarvestAssignment
        {
            Id = Guid.NewGuid(), FarmingAreaId = Guid.NewGuid(), AssignmentCode = "HA-TEST",
            DisplayName = "Thu hoạch cua – 29/12/2026 11:37 #02"
        };
        var legacy = new Notification
        {
            UserId = userId, TargetType = "harvest_assignment", TargetId = assignment.Id,
            TargetAreaId = assignment.FarmingAreaId, Body = "Bạn được giao Assignment HA-TEST."
        };
        var notifications = new Mock<IRepository<Notification>>();
        notifications.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<Notification, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Notification>
            {
                legacy,
                new() { UserId = userId, Body = "Đã nhập vào Frozen Lot FZ-20261223-A02." }
            });
        var assignments = new Mock<IRepository<HarvestAssignment>>();
        assignments.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<HarvestAssignment, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<HarvestAssignment> { assignment });
        _uow.Setup(u => u.Notifications).Returns(notifications.Object);
        _uow.Setup(u => u.HarvestAssignments).Returns(assignments.Object);
        _uow.Setup(u => u.Users).Returns(new Mock<IRepository<AppUser>>().Object);

        var result = await Create().GetByUserAsync(userId);
        result.Data.Should().Contain(n => n.Body == "Bạn được giao nhiệm vụ “Thu hoạch cua – 29/12/2026 11:37 #02”.");
        result.Data.Should().Contain(n => n.Body == "Đã nhập vào Lô cấp đông tháng 12/2026 · Ngày 23/12.");
        legacy.Body.Should().Be("Bạn được giao Assignment HA-TEST.");
    }

    [Fact]
    public async Task OfflineRelease_IsScopedAndCannotRemoveANewerLogin()
    {
        var repo = new Mock<IRepository<UserPushToken>>();
        var rows = new List<UserPushToken>();
        repo.Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<UserPushToken, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<UserPushToken, bool>> pred, CancellationToken _) =>
                rows.Where(pred.Compile()).ToList());
        repo.Setup(r => r.AddAsync(It.IsAny<UserPushToken>(), It.IsAny<CancellationToken>()))
            .Callback<UserPushToken, CancellationToken>((t, _) => rows.Add(t)).Returns(Task.CompletedTask);
        _uow.Setup(u => u.UserPushTokens).Returns(repo.Object);
        var service = Create();
        var user = Guid.NewGuid();
        var key = new string('a', 64);
        var other = new string('b', 64);
        await service.RegisterPushTokenAsync(user, new("first", RemovalKey: key));
        await service.RegisterPushTokenAsync(user, new("rotated", RemovalKey: key));
        rows.Single(x => x.IsActive).Token.Should().Be("rotated");
        await service.ReleasePushAsync(new(other));
        rows.Single(x => x.IsActive).DeviceId.Should().NotBe(key);
        var payload = System.Text.Json.JsonSerializer.SerializeToElement(
            NotificationService.PushPayload(rows.Single(x => x.IsActive), user, "title", "body", null)).GetProperty("message");
        payload.TryGetProperty("notification", out _).Should().BeFalse();
        payload.GetProperty("data").GetProperty("binding").GetString().Should().Be(NotificationService.PushBindingId(key));
        await service.ReleasePushAsync(new(key));
        rows.Should().OnlyContain(t => !t.IsActive);
        await service.RegisterPushTokenAsync(user, new("rotated", RemovalKey: other));
        await service.ReleasePushAsync(new(key));
        rows.Single(x => x.IsActive).Token.Should().Be("rotated");
        await Assert.ThrowsAsync<AppException>(() => service.ReleasePushAsync(new("bad")));
    }

    [Fact]
    public async Task GetChannels_SeedsDefaultsIncludingZalo()
    {
        var channelRepo = new Mock<IRepository<NotificationChannel>>();
        var stored = new List<NotificationChannel>();

        channelRepo.Setup(r => r.AnyAsync(It.IsAny<System.Linq.Expressions.Expression<Func<NotificationChannel, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => stored.Count > 0);
        channelRepo.Setup(r => r.AddAsync(It.IsAny<NotificationChannel>(), It.IsAny<CancellationToken>()))
            .Callback<NotificationChannel, CancellationToken>((c, _) => stored.Add(c))
            .Returns(Task.CompletedTask);
        channelRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => stored);

        _uow.Setup(u => u.NotificationChannels).Returns(channelRepo.Object);
        _uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        var result = await Create().GetChannelsAsync();

        result.Success.Should().BeTrue();
        result.Data!.Select(c => c.ChannelCode).Should().Contain(new[] { "in_app", "telegram", "zalo_oa", "push", "email" });
    }

    [Fact]
    public async Task MarkRead_SetsFlags()
    {
        var id = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var n = new Notification { Id = id, UserId = userId, IsRead = false };
        var repo = new Mock<IRepository<Notification>>();
        repo.Setup(r => r.GetByIdAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(n);
        repo.Setup(r => r.Update(It.IsAny<Notification>()));
        _uow.Setup(u => u.Notifications).Returns(repo.Object);
        _uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        var result = await Create().MarkReadAsync(id, userId);
        result.Success.Should().BeTrue();
        n.IsRead.Should().BeTrue();
        n.ReadAt.Should().NotBeNull();
    }

    [Fact]
    public async Task MarkRead_OfAnotherUser_IsRejected()
    {
        var id = Guid.NewGuid();
        var owner = Guid.NewGuid();
        var n = new Notification { Id = id, UserId = owner, IsRead = false };
        var repo = new Mock<IRepository<Notification>>();
        repo.Setup(r => r.GetByIdAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(n);
        _uow.Setup(u => u.Notifications).Returns(repo.Object);

        var act = () => Create().MarkReadAsync(id, Guid.NewGuid());

        await act.Should().ThrowAsync<CrabSenseBE.Application.Common.AppException>();
        n.IsRead.Should().BeFalse();
    }

    [Fact]
    public async Task MarkRead_OfAnotherUser_AllowedForSystemAdmin()
    {
        var id = Guid.NewGuid();
        var n = new Notification { Id = id, UserId = Guid.NewGuid(), IsRead = false };
        var repo = new Mock<IRepository<Notification>>();
        repo.Setup(r => r.GetByIdAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(n);
        repo.Setup(r => r.Update(It.IsAny<Notification>()));
        _uow.Setup(u => u.Notifications).Returns(repo.Object);
        _uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        var result = await Create().MarkReadAsync(id, Guid.NewGuid(), isSystemAdmin: true);

        result.Success.Should().BeTrue();
        n.IsRead.Should().BeTrue();
    }

    [Theory]
    [InlineData(null, 0, CrabStatus.Alive, CrabCondition.Normal)]
    [InlineData(null, 0, CrabStatus.Alive, CrabCondition.Problem)]
    [InlineData("molting", 0, CrabStatus.Molting, CrabCondition.Molting)]
    [InlineData("softshell", 0, CrabStatus.Alive, CrabCondition.Softshell)]
    [InlineData("molting", 180, CrabStatus.Alive, CrabCondition.Problem)]
    public async Task ReviewMolting_ChangesCrabOnlyOnTimelyConfirmation(
        string? confirmedCondition, int alertAgeMinutes, CrabStatus expectedStatus, CrabCondition expectedCondition)
    {
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            Role = UserRole.FarmAdministrator,
            IsActive = true
        };
        var area = SetupArea(user);
        var boxId = Guid.NewGuid();
        var alertId = Guid.NewGuid();
        var notification = new Notification
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            AlertId = alertId,
            TypeCode = NotificationTypeCodes.CrabMolting,
            Body = "AI nhận diện cua lột tại hộp BOX-1."
        };
        var alert = new Alert
        {
            Id = alertId,
            FarmingAreaId = area.Id,
            IncidentType = "crab_molting",
            SourceType = "Box",
            SourceId = boxId.ToString(),
            Status = AlertStatus.Active,
            CreatedAt = DateTime.UtcNow.AddMinutes(-Math.Max(5, alertAgeMinutes))
        };
        var crab = new Crab
        {
            Id = Guid.NewGuid(),
            BoxId = boxId,
            Status = CrabStatus.Alive,
            Condition = confirmedCondition is null ? expectedCondition : CrabCondition.Problem
        };
        var otherNotification = new Notification
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            AlertId = alertId,
            TypeCode = NotificationTypeCodes.CrabMolting,
            Body = notification.Body
        };

        var users = new Mock<IRepository<AppUser>>();
        users.Setup(r => r.GetByIdAsync(user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _uow.Setup(u => u.Users).Returns(users.Object);

        var notifications = new Mock<IRepository<Notification>>();
        notifications.Setup(r => r.GetByIdAsync(
                notification.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(notification);
        notifications.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<Notification, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { notification, otherNotification });
        notifications.Setup(r => r.Update(It.IsAny<Notification>()));
        _uow.Setup(u => u.Notifications).Returns(notifications.Object);

        var alerts = new Mock<IRepository<Alert>>();
        alerts.Setup(r => r.GetByIdAsync(alertId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(alert);
        alerts.Setup(r => r.Update(It.IsAny<Alert>()));
        _uow.Setup(u => u.Alerts).Returns(alerts.Object);

        var crabs = new Mock<IRepository<Crab>>();
        crabs.Setup(r => r.GetByIdAsync(crab.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(crab);
        crabs.Setup(r => r.Update(It.IsAny<Crab>()));
        _uow.Setup(u => u.Crabs).Returns(crabs.Object);

        var histories = new Mock<IRepository<CrabStatusHistory>>();
        var addedHistories = new List<CrabStatusHistory>();
        histories.Setup(r => r.AddAsync(
                It.IsAny<CrabStatusHistory>(), It.IsAny<CancellationToken>()))
            .Callback<CrabStatusHistory, CancellationToken>(
                (history, _) => addedHistories.Add(history))
            .Returns(Task.CompletedTask);
        _uow.Setup(u => u.CrabStatusHistories).Returns(histories.Object);
        _uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        _uow.Setup(u => u.ExecuteSerializableAsync(
                It.IsAny<Func<CancellationToken, Task<ApiResponse>>>(), It.IsAny<CancellationToken>()))
            .Returns((Func<CancellationToken, Task<ApiResponse>> action, CancellationToken token) => action(token));

        var current = new Mock<ICurrentUserService>();
        current.SetupGet(x => x.IsAuthenticated).Returns(true);
        current.SetupGet(x => x.UserId).Returns(user.Id);
        var service = new NotificationService(
            _uow.Object, _httpClientFactory.Object, _logger.Object,
            _fcm, _fallback, current.Object);

        if (alertAgeMinutes == 180)
        {
            var error = await Assert.ThrowsAsync<AppException>(() => service.ConfirmMoltingAsync(
                notification.Id, new(crab.Id, confirmedCondition!), user.Id));
            error.StatusCode.Should().Be(409);
            alert.Status.Should().Be(AlertStatus.Active);
            notification.IsDismissed.Should().BeFalse();
            crab.Status.Should().Be(expectedStatus);
            crab.Condition.Should().Be(expectedCondition);
            addedHistories.Should().BeEmpty();
            return;
        }

        alert.ReviewCrabId = Guid.NewGuid();
        var mismatch = await Assert.ThrowsAsync<AppException>(() => confirmedCondition is null
            ? service.RejectMoltingAsync(notification.Id, crab.Id, user.Id)
            : service.ConfirmMoltingAsync(notification.Id, new(crab.Id, confirmedCondition), user.Id));
        mismatch.StatusCode.Should().Be(409);
        alert.Status.Should().Be(AlertStatus.Active);
        addedHistories.Should().BeEmpty();
        alert.ReviewCrabId = crab.Id;
        var result = confirmedCondition is null
            ? await service.RejectMoltingAsync(notification.Id, crab.Id, user.Id)
            : await service.ConfirmMoltingAsync(notification.Id, new(crab.Id, confirmedCondition), user.Id);
        result.Success.Should().BeTrue();
        crab.Status.Should().Be(expectedStatus);
        crab.Condition.Should().Be(expectedCondition);
        alert.Status.Should().Be(AlertStatus.Resolved);
        notification.IsDismissed.Should().BeTrue();
        otherNotification.IsDismissed.Should().BeTrue();
        if (confirmedCondition is not null)
        {
            alert.ResolvedAt.Should().BeAfter(alert.CreatedAt);
            if (confirmedCondition == "softshell")
                crab.MoltedAt.Should().Be(alert.CreatedAt);
            else
                crab.MoltingStartedAt.Should().Be(alert.CreatedAt);
            addedHistories.Should().ContainSingle().Which.ChangedByUserId.Should().Be(user.Id);
            var repeat = await Assert.ThrowsAsync<AppException>(() => service.ConfirmMoltingAsync(
                notification.Id, new(crab.Id, confirmedCondition), user.Id));
            repeat.StatusCode.Should().Be(409);
            addedHistories.Should().ContainSingle();
        }
        else
        {
            AiMoltingCycle.FirstOpenAlert([alert], DateTime.UtcNow).Should().BeNull();
            crab.MoltedAt.Should().BeNull();
            crab.MoltingStartedAt.Should().BeNull();
            crabs.Verify(r => r.Update(It.IsAny<Crab>()), Times.Never);
            addedHistories.Should().BeEmpty();
        }
    }

    [Theory]
    [InlineData(UserRole.FarmManager, 3)]
    [InlineData(UserRole.FarmStaff, 2)]
    public async Task GetUnreadCount_CountsOnlyVisibleUnread(UserRole role, int expected)
    {
        var userId = Guid.NewGuid();
        var all = new List<Notification>
        {
            new() { Id = Guid.NewGuid(), UserId = userId, IsRead = false },
            new() { Id = Guid.NewGuid(), UserId = userId, IsRead = true },
            new() { Id = Guid.NewGuid(), UserId = userId, IsRead = false },
            new() { Id = Guid.NewGuid(), UserId = userId, IsRead = false, TypeCode = NotificationTypeCodes.KioskDisconnect },
            new() { Id = Guid.NewGuid(), UserId = userId, IsRead = false, TypeCode = NotificationTypeCodes.CrabMolting },
            new() { Id = Guid.NewGuid(), UserId = userId, IsRead = false, TypeCode = NotificationTypeCodes.System, Body = "AI nhận diện cua lột tại hộp B-1" },
        };
        var repo = new Mock<IRepository<Notification>>();
        repo.Setup(r => r.CountAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Notification, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<Notification, bool>> pred, CancellationToken _) =>
                all.AsQueryable().Count(pred));
        var users = new Mock<IRepository<AppUser>>();
        users.Setup(r => r.GetByIdAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AppUser { Id = userId, Role = role, IsActive = true });

        _uow.Setup(u => u.Notifications).Returns(repo.Object);
        _uow.Setup(u => u.Users).Returns(users.Object);

        var result = await Create().GetUnreadCountAsync(userId);

        result.Success.Should().BeTrue();
        result.Data!.Count.Should().Be(expected);
    }

    [Fact]
    public async Task GetByUser_DefaultHidesMoltingNotificationsFromManager()
    {
        var userId = Guid.NewGuid();
        var all = new List<Notification>
        {
            new() { Id = Guid.NewGuid(), UserId = userId, TypeCode = NotificationTypeCodes.CrabMolting, Title = "AI molt" },
            new() { Id = Guid.NewGuid(), UserId = userId, TypeCode = NotificationTypeCodes.System, Body = "AI nhận diện cua lột tại hộp B-1" },
            new() { Id = Guid.NewGuid(), UserId = userId, TypeCode = NotificationTypeCodes.AssignmentAssigned, Title = "Assignment" }
        };
        var notifications = new Mock<IRepository<Notification>>();
        notifications.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<Notification, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<Notification, bool>> predicate, CancellationToken _) =>
                all.AsQueryable().Where(predicate).ToList());
        var users = new Mock<IRepository<AppUser>>();
        users.Setup(r => r.GetByIdAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AppUser { Id = userId, Role = UserRole.FarmManager, IsActive = true });
        _uow.Setup(u => u.Notifications).Returns(notifications.Object);
        _uow.Setup(u => u.Users).Returns(users.Object);

        var result = await Create().GetByUserAsync(userId);

        result.Data.Should().ContainSingle().Which.TypeCode.Should().Be(NotificationTypeCodes.AssignmentAssigned);
    }

    [Fact]
    public async Task GetByUser_DesktopOptInIncludesMoltingNotifications()
    {
        var userId = Guid.NewGuid();
        var all = new List<Notification>
        {
            new() { Id = Guid.NewGuid(), UserId = userId, TypeCode = NotificationTypeCodes.CrabMolting, Title = "AI molt" },
            new() { Id = Guid.NewGuid(), UserId = userId, TypeCode = NotificationTypeCodes.AssignmentAssigned, Title = "Assignment" }
        };
        var notifications = new Mock<IRepository<Notification>>();
        notifications.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<Notification, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<Notification, bool>> predicate, CancellationToken _) =>
                all.AsQueryable().Where(predicate).ToList());
        var users = new Mock<IRepository<AppUser>>();
        users.Setup(r => r.GetByIdAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AppUser { Id = userId, Role = UserRole.FarmManager, IsActive = true });
        _uow.Setup(u => u.Notifications).Returns(notifications.Object);
        _uow.Setup(u => u.Users).Returns(users.Object);

        var result = await Create().GetByUserAsync(userId, includeMolting: true);

        result.Data.Should().HaveCount(2);
        result.Data!.Select(notification => notification.TypeCode)
            .Should().Contain(NotificationTypeCodes.CrabMolting);
    }

    [Fact]
    public async Task GetByUser_HarvestOnlyIncludesNotificationsWithAnOpenMoltingAlert()
    {
        var userId = Guid.NewGuid();
        var active = new Alert { IncidentType = "crab_molting", SourceType = "Box", Status = AlertStatus.Active };
        var resolved = new Alert { IncidentType = "crab_molting", SourceType = "Box", Status = AlertStatus.Resolved };
        var items = new[]
        {
            new Notification { UserId = userId, AlertId = active.Id, TypeCode = NotificationTypeCodes.CrabMolting },
            new Notification { UserId = userId, AlertId = resolved.Id, TypeCode = NotificationTypeCodes.CrabMolting },
            new Notification { UserId = userId, TypeCode = NotificationTypeCodes.AssignmentAssigned }
        };
        var notifications = new Mock<IRepository<Notification>>();
        notifications.Setup(repo => repo.FindAsync(
            It.IsAny<System.Linq.Expressions.Expression<Func<Notification, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<Notification, bool>> predicate, CancellationToken _) =>
                items.AsQueryable().Where(predicate).ToList());
        var alerts = new Mock<IRepository<Alert>>();
        alerts.Setup(repo => repo.FindAsync(
            It.IsAny<System.Linq.Expressions.Expression<Func<Alert, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<Alert, bool>> predicate, CancellationToken _) =>
                new[] { active, resolved }.AsQueryable().Where(predicate).ToList());
        var users = new Mock<IRepository<AppUser>>();
        users.Setup(repo => repo.GetByIdAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AppUser { Id = userId, Role = UserRole.FarmManager });
        _uow.Setup(u => u.Notifications).Returns(notifications.Object);
        _uow.Setup(u => u.Alerts).Returns(alerts.Object);
        _uow.Setup(u => u.Users).Returns(users.Object);

        var result = await Create().GetByUserAsync(userId, includeMolting: true, activeMoltingOnly: true);

        result.Data.Should().ContainSingle().Which.Id.Should().Be(items[0].Id);
    }

    [Fact]
    public async Task GetByUser_DesktopIncludesAnnotatedMoltingEvidenceUrl()
    {
        var areaId = Guid.NewGuid();
        var crabId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var alertId = Guid.NewGuid();
        var boxId = Guid.NewGuid();
        var detectionId = Guid.NewGuid();
        var notification = new Notification
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            AlertId = alertId,
            TypeCode = NotificationTypeCodes.CrabMolting
        };
        var notificationRepo = new Mock<IRepository<Notification>>();
        notificationRepo.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<Notification, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { notification });
        var userRepo = new Mock<IRepository<AppUser>>();
        userRepo.Setup(r => r.GetByIdAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AppUser { Id = userId, Role = UserRole.FarmManager, IsActive = true });
        var alertRepo = new Mock<IRepository<Alert>>();
        alertRepo.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<Alert, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new Alert
                {
                    Id = alertId,
                    IncidentType = "crab_molting",
                    FarmingAreaId = areaId,
                    ReviewCrabId = crabId,
                    CreatedAt = DateTime.UtcNow.AddMinutes(-5),
                    SourceType = "Box",
                    SourceId = boxId.ToString("D")
                }
            });
        var detectionRepo = new Mock<IRepository<AiDetection>>();
        detectionRepo.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<AiDetection, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new AiDetection
                {
                    Id = detectionId,
                    BoxId = boxId,
                    CrabId = crabId,
                    FarmingAreaId = areaId,
                    DetectionType = "molt",
                    Status = "completed",
                    ImagePath = "annotated.jpg",
                    ResultJson = """{"annotatedImageUrl":"annotated.jpg"}""",
                    DetectedAt = DateTime.UtcNow
                }
            });

        _uow.Setup(u => u.Notifications).Returns(notificationRepo.Object);
        _uow.Setup(u => u.Users).Returns(userRepo.Object);
        _uow.Setup(u => u.Alerts).Returns(alertRepo.Object);
        _uow.Setup(u => u.AiDetections).Returns(detectionRepo.Object);

        var result = await Create().GetByUserAsync(userId, includeMolting: true);

        result.Data.Should().ContainSingle().Which.EvidenceImageUrl
            .Should().Be($"/ai/detections/{detectionId}/image");
    }

    [Fact]
    public async Task MarkAllRead_UpdatesEveryUnreadRow()
    {
        var userId = Guid.NewGuid();
        var all = new List<Notification>
        {
            new() { Id = Guid.NewGuid(), UserId = userId, IsRead = false },
            new() { Id = Guid.NewGuid(), UserId = userId, IsRead = true, ReadAt = DateTime.UtcNow },
            new() { Id = Guid.NewGuid(), UserId = userId, IsRead = false },
            new() { Id = Guid.NewGuid(), UserId = userId, IsRead = false, TypeCode = NotificationTypeCodes.CrabMolting },
        };
        var repo = new Mock<IRepository<Notification>>();
        repo.Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Notification, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<Notification, bool>> pred, CancellationToken _) =>
                all.AsQueryable().Where(pred).ToList());
        repo.Setup(r => r.Update(It.IsAny<Notification>()));

        _uow.Setup(u => u.Notifications).Returns(repo.Object);
        _uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        var result = await Create().MarkAllReadAsync(userId);

        result.Success.Should().BeTrue();
        all.Where(notification => notification.TypeCode != NotificationTypeCodes.CrabMolting)
            .Should().OnlyContain(notification => notification.IsRead && notification.ReadAt != null);
        all.Single(notification => notification.TypeCode == NotificationTypeCodes.CrabMolting)
            .IsRead.Should().BeFalse();
    }

    private sealed class Harness
    {
        public List<NotificationRule> Rules { get; } = new();
        public List<AppUser> Users { get; } = new();
        public List<NotificationChannel> Channels { get; } = new();
        public List<Notification> Created { get; } = new();
        public List<NotificationDelivery> Deliveries { get; } = new();
    }

    private NotificationService WithRule(Harness h, NotificationRule rule, params AppUser[] users)
    {
        h.Rules.Add(rule);
        h.Users.AddRange(users);
        h.Channels.Add(new NotificationChannel { ChannelCode = "in_app", DisplayName = "In-App", IsEnabled = true });

        var ruleRepo = new Mock<IRepository<NotificationRule>>();
        ruleRepo.Setup(r => r.AnyAsync(It.IsAny<System.Linq.Expressions.Expression<Func<NotificationRule, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        ruleRepo.Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<NotificationRule, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<NotificationRule, bool>> p, CancellationToken _) =>
                h.Rules.AsQueryable().Where(p).ToList());

        var userRepo = new Mock<IRepository<AppUser>>();
        userRepo.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => h.Users.SingleOrDefault(u => u.Id == id));
        userRepo.Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<AppUser, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<AppUser, bool>> p, CancellationToken _) =>
                h.Users.AsQueryable().Where(p).ToList());

        var channelRepo = new Mock<IRepository<NotificationChannel>>();
        channelRepo.Setup(r => r.AnyAsync(It.IsAny<System.Linq.Expressions.Expression<Func<NotificationChannel, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        channelRepo.Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<NotificationChannel, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<NotificationChannel, bool>> p, CancellationToken _) =>
                h.Channels.AsQueryable().Where(p).ToList());

        var notificationRepo = new Mock<IRepository<Notification>>();
        notificationRepo.Setup(r => r.AddAsync(It.IsAny<Notification>(), It.IsAny<CancellationToken>()))
            .Callback<Notification, CancellationToken>((n, _) => h.Created.Add(n))
            .Returns(Task.CompletedTask);
        notificationRepo.Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<Notification, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<Notification, bool>> p, CancellationToken _) =>
                h.Created.AsQueryable().Where(p).ToList());

        var deliveryRepo = new Mock<IRepository<NotificationDelivery>>();
        deliveryRepo.Setup(r => r.AddAsync(It.IsAny<NotificationDelivery>(), It.IsAny<CancellationToken>()))
            .Callback<NotificationDelivery, CancellationToken>((d, _) => h.Deliveries.Add(d))
            .Returns(Task.CompletedTask);

        ruleRepo.Setup(r => r.AddAsync(It.IsAny<NotificationRule>(), It.IsAny<CancellationToken>()))
            .Callback<NotificationRule, CancellationToken>((r, _) => h.Rules.Add(r)).Returns(Task.CompletedTask);
        ruleRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => h.Rules);
        _uow.Setup(u => u.NotificationRules).Returns(ruleRepo.Object);
        _uow.Setup(u => u.Users).Returns(userRepo.Object);
        _uow.Setup(u => u.NotificationChannels).Returns(channelRepo.Object);
        _uow.Setup(u => u.Notifications).Returns(notificationRepo.Object);
        _uow.Setup(u => u.NotificationDeliveries).Returns(deliveryRepo.Object);
        _uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        return Create();
    }

    [Fact]
    public async Task Notify_ScopedByArea_SendsOnlyToAssignedManagerAndStaff()
    {
        var areaA = Guid.NewGuid();
        var areaB = Guid.NewGuid();
        var managerA = new AppUser { Id = Guid.NewGuid(), Role = UserRole.FarmManager, IsActive = true };
        var managerB = new AppUser { Id = Guid.NewGuid(), Role = UserRole.FarmManager, IsActive = true };
        var staffA = new AppUser { Id = Guid.NewGuid(), Role = UserRole.FarmStaff, IsActive = true };
        var staffB = new AppUser { Id = Guid.NewGuid(), Role = UserRole.FarmStaff, IsActive = true };
        var h = new Harness();
        var service = WithRule(h, new NotificationRule
        {
            TypeCode = NotificationTypeCodes.SensorThreshold,
            IsEnabled = true,
            ScopeByArea = true,
            RecipientRoles = "FarmManager,FarmStaff",
            ChannelCodes = "in_app"
        }, managerA, managerB, staffA, staffB);

        var areas = new Mock<IRepository<FarmingArea>>();
        areas.Setup(r => r.Query()).Returns(Array.Empty<FarmingArea>().AsQueryable());
        var managers = new Mock<IRepository<FarmManagerAssignment>>();
        managers.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<FarmManagerAssignment, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<FarmManagerAssignment, bool>> p, CancellationToken _) =>
                new[]
                {
                    new FarmManagerAssignment { ManagerUserId = managerA.Id, FarmingAreaId = areaA },
                    new FarmManagerAssignment { ManagerUserId = managerB.Id, FarmingAreaId = areaB }
                }.AsQueryable().Where(p).ToList());
        var staff = new Mock<IRepository<FarmStaffAssignment>>();
        staff.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<FarmStaffAssignment, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<FarmStaffAssignment, bool>> p, CancellationToken _) =>
                new[]
                {
                    new FarmStaffAssignment { StaffUserId = staffA.Id, FarmingAreaId = areaA },
                    new FarmStaffAssignment { StaffUserId = staffB.Id, FarmingAreaId = areaB }
                }.AsQueryable().Where(p).ToList());
        _uow.Setup(u => u.FarmingAreas).Returns(areas.Object);
        _uow.Setup(u => u.FarmManagerAssignments).Returns(managers.Object);
        _uow.Setup(u => u.FarmStaffAssignments).Returns(staff.Object);

        await service.NotifyAsync(
            NotificationTypeCodes.SensorThreshold, "NO2 vượt ngưỡng", areaId: areaA);

        h.Created.Select(n => n.UserId).Should().BeEquivalentTo([managerA.Id, staffA.Id]);
    }

    [Fact]
    public async Task Notify_CrabMolting_GoesOnlyToFarmManagerEvenIfRuleIncludesStaff()
    {
        var manager = new AppUser { Id = Guid.NewGuid(), Role = UserRole.FarmManager, IsActive = true };
        var staff = new AppUser { Id = Guid.NewGuid(), Role = UserRole.FarmStaff, IsActive = true };
        var h = new Harness();
        var service = WithRule(h, new NotificationRule
        {
            TypeCode = NotificationTypeCodes.CrabMolting,
            IsEnabled = true,
            RecipientRoles = "FarmManager,FarmStaff",
            ChannelCodes = "in_app,push"
        }, manager, staff);
        h.Channels.Add(new NotificationChannel
        {
            ChannelCode = "push",
            DisplayName = "Push",
            IsEnabled = true
        });

        await service.NotifyAsync(NotificationTypeCodes.CrabMolting, "AI phát hiện cua lột");

        h.Created.Should().ContainSingle();
        h.Created[0].UserId.Should().Be(manager.Id);
        h.Deliveries.Should().BeEmpty();
    }

    [Fact]
    public async Task Notify_RepeatedCrabMolting_RefreshesExistingManagerNotification()
    {
        var manager = new AppUser { Id = Guid.NewGuid(), Role = UserRole.FarmManager, IsActive = true };
        var h = new Harness();
        var service = WithRule(h, new NotificationRule
        {
            TypeCode = NotificationTypeCodes.CrabMolting,
            IsEnabled = true,
            RecipientRoles = "FarmManager",
            ChannelCodes = "in_app"
        }, manager);
        var alertId = Guid.NewGuid();

        await service.NotifyAsync(NotificationTypeCodes.CrabMolting, "Lần đầu", alertId);
        var notification = Assert.Single(h.Created);
        var firstCreatedAt = notification.CreatedAt;
        notification.IsRead = true;
        notification.ReadAt = firstCreatedAt;

        await service.NotifyAsync(NotificationTypeCodes.CrabMolting, "Phát hiện lại", alertId);

        h.Created.Should().ContainSingle();
        notification.Body.Should().Be("Phát hiện lại");
        notification.IsRead.Should().BeFalse();
        notification.ReadAt.Should().BeNull();
        notification.CreatedAt.Should().BeAfter(firstCreatedAt);
    }

    [Theory]
    [InlineData(NotificationTypeCodes.KioskDisconnect)]
    [InlineData(NotificationTypeCodes.DeviceDisconnect)]
    [InlineData(NotificationTypeCodes.SensorDisconnect)]
    public async Task Notify_EquipmentDisconnect_OnlyReachesAreaAdministrator(string typeCode)
    {
        var owner = new AppUser { Id = Guid.NewGuid(), Role = UserRole.FarmAdministrator, IsActive = true };
        var other = new AppUser { Id = Guid.NewGuid(), Role = UserRole.FarmAdministrator, IsActive = true };
        var staff = new AppUser { Id = Guid.NewGuid(), Role = UserRole.FarmStaff, IsActive = true };
        var manager = new AppUser { Id = Guid.NewGuid(), Role = UserRole.FarmManager, IsActive = true };
        var h = new Harness();
        var service = WithRule(h, new NotificationRule
        {
            TypeCode = typeCode,
            IsEnabled = true,
            RecipientRoles = "FarmAdministrator,FarmStaff,FarmManager",
            ChannelCodes = "in_app"
        }, owner, other, staff, manager);
        var area = SetupArea(owner);

        await service.NotifyAsync(typeCode, "Mất kết nối", areaId: area.Id, severity: "Critical");
        await service.NotifyAsync(typeCode, "Thiếu khu", severity: "Critical");

        Assert.Equal(owner.Id, Assert.Single(h.Created).UserId);
    }

    [Fact]
    public async Task Notify_WhenRuleDisabled_SendsNothing()
    {
        var h = new Harness();
        var service = WithRule(h, new NotificationRule
        {
            TypeCode = NotificationTypeCodes.KioskDisconnect,
            IsEnabled = false,
            RecipientRoles = "FarmAdministrator",
            ChannelCodes = "in_app",
            TitleTemplate = "Kiosk mất kết nối",
            BodyTemplate = "{message}"
        }, new AppUser { Id = Guid.NewGuid(), Role = UserRole.FarmAdministrator, IsActive = true });

        await service.NotifyAsync(NotificationTypeCodes.KioskDisconnect, "Kiosk mất kết nối: K1", severity: "Critical");

        h.Created.Should().BeEmpty();
    }

    [Fact]
    public async Task Notify_RendersTemplateAndOnlyMatchingRoles()
    {
        var h = new Harness();
        var admin = new AppUser { Id = Guid.NewGuid(), Role = UserRole.FarmAdministrator, IsActive = true };
        var staff = new AppUser { Id = Guid.NewGuid(), Role = UserRole.FarmStaff, IsActive = true };
        var service = WithRule(h, new NotificationRule
        {
            TypeCode = NotificationTypeCodes.SensorThreshold,
            IsEnabled = true,
            RecipientRoles = "FarmAdministrator",
            ChannelCodes = "in_app",
            TitleTemplate = "{sensor} vượt ngưỡng",
            BodyTemplate = "{sensor} = {value}{unit} (ngưỡng {min}–{max})"
        }, admin, staff);

        var area = SetupArea(admin);
        await service.NotifyAsync(
            NotificationTypeCodes.SensorThreshold, "pH cao: 9 > 8.5", areaId: area.Id, severity: "Warning",
            tokens: new Dictionary<string, string?>
            {
                ["sensor"] = "pH",
                ["value"] = "9",
                ["unit"] = "",
                ["min"] = "7",
                ["max"] = "8.5"
            });

        h.Created.Should().ContainSingle();
        h.Created[0].UserId.Should().Be(admin.Id);
        h.Created[0].TypeCode.Should().Be(NotificationTypeCodes.SensorThreshold);
        h.Created[0].Title.Should().Be("pH vượt ngưỡng");
        h.Created[0].Body.Should().Be("pH = 9 (ngưỡng 7–8.5)");
    }

    [Fact]
    public async Task Notify_WhenUserDisabledWarnings_SkipsNonCritical()
    {
        var h = new Harness();
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            Role = UserRole.FarmAdministrator,
            IsActive = true,
            NotificationPrefsJson = """{"warningsEnabled":false,"systemUpdatesEnabled":true}"""
        };
        var service = WithRule(h, new NotificationRule
        {
            TypeCode = NotificationTypeCodes.SensorThreshold,
            IsEnabled = true,
            RecipientRoles = "FarmAdministrator",
            ChannelCodes = "in_app",
            TitleTemplate = "Vượt ngưỡng",
            BodyTemplate = "{message}"
        }, user);

        var area = SetupArea(user);
        await service.NotifyAsync(NotificationTypeCodes.SensorThreshold, "pH cao", areaId: area.Id, severity: "Warning");
        h.Created.Should().BeEmpty();

        await service.NotifyAsync(NotificationTypeCodes.SensorThreshold, "pH cao", areaId: area.Id, severity: "Critical");
        h.Created.Should().ContainSingle();
    }

    private FarmingArea SetupArea(AppUser owner, params FarmingArea[] otherAreas)
    {
        var area = new FarmingArea { Id = Guid.NewGuid(), Administrators = { owner } };
        var areas = new Mock<IRepository<FarmingArea>>();
        areas.Setup(r => r.Query()).Returns(new[] { area }.Concat(otherAreas).AsQueryable());
        _uow.Setup(u => u.FarmingAreas).Returns(areas.Object);
        var managers = new Mock<IRepository<FarmManagerAssignment>>();
        managers.Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<FarmManagerAssignment, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FarmManagerAssignment>());
        _uow.Setup(u => u.FarmManagerAssignments).Returns(managers.Object);
        var staff = new Mock<IRepository<FarmStaffAssignment>>();
        staff.Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<FarmStaffAssignment, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FarmStaffAssignment>());
        _uow.Setup(u => u.FarmStaffAssignments).Returns(staff.Object);
        return area;
    }

    [Fact]
    public async Task EnvironmentalOverride_OnlyChangesAssignedArea()
    {
        var h = new Harness();
        var a = new AppUser { Id = Guid.NewGuid(), Role = UserRole.FarmAdministrator, IsActive = true };
        var b = new AppUser { Id = Guid.NewGuid(), Role = UserRole.FarmAdministrator, IsActive = true };
        var global = new NotificationRule
        {
            TypeCode = NotificationTypeCodes.TankOverflow,
            IsEnabled = true,
            RecipientRoles = "FarmAdministrator",
            ChannelCodes = "in_app"
        };
        var engine = WithRule(h, global, a, b);
        var areaB = new FarmingArea { Id = Guid.NewGuid(), Administrators = { b } };
        var areaA = SetupArea(a, areaB);
        var current = new Mock<ICurrentUserService>();
        current.SetupGet(x => x.IsAuthenticated).Returns(true);
        current.SetupGet(x => x.UserId).Returns(a.Id);
        var admin = new NotificationService(_uow.Object, _httpClientFactory.Object,
            _logger.Object, _fcm, _fallback, current.Object);
        var denied = await Assert.ThrowsAsync<AppException>(() => admin.UpdateRuleAsync(global.TypeCode,
            new UpdateNotificationRuleRequest(IsEnabled: false, FarmingAreaId: areaB.Id)));
        Assert.Equal(403, denied.StatusCode);
        var missing = await Assert.ThrowsAsync<AppException>(() => admin.UpdateRuleAsync(global.TypeCode,
            new UpdateNotificationRuleRequest(IsEnabled: false)));
        Assert.Equal(400, missing.StatusCode);
        var scope = await Assert.ThrowsAsync<AppException>(() => admin.UpdateRuleAsync(global.TypeCode,
            new UpdateNotificationRuleRequest(ScopeByArea: false, FarmingAreaId: areaA.Id)));
        Assert.Equal(403, scope.StatusCode);
        await admin.UpdateRuleAsync(global.TypeCode,
            new UpdateNotificationRuleRequest(IsEnabled: false, FarmingAreaId: areaA.Id));
        Assert.True(global.IsEnabled);
        await engine.NotifyAsync(global.TypeCode, "A", areaId: areaA.Id);
        Assert.Empty(h.Created);
        await engine.NotifyAsync(global.TypeCode, "B", areaId: areaB.Id);
        Assert.Equal(b.Id, Assert.Single(h.Created).UserId);
        var result = await admin.GetRulesAsync();
        Assert.All(result.Data!, r => Assert.True(r.FarmingAreaId == null || r.FarmingAreaId == areaA.Id));
    }

    [Fact]
    public async Task CriticalEnvironmentalWarning_IgnoresDisabledRule()
    {
        var h = new Harness();
        var a = new AppUser { Id = Guid.NewGuid(), Role = UserRole.FarmAdministrator, IsActive = true };
        var service = WithRule(h, new NotificationRule
        {
            TypeCode = NotificationTypeCodes.TankOverflow,
            IsEnabled = false,
            RecipientRoles = "SystemAdministrator",
            ChannelCodes = "email"
        }, a);
        var area = SetupArea(a);
        await service.NotifyAsync(NotificationTypeCodes.TankOverflow, "overflow", areaId: area.Id, severity: "Critical");
        Assert.Equal(a.Id, Assert.Single(h.Created).UserId);
        Assert.Equal("in_app", h.Created[0].Channel);
    }

    [Fact]
    public async Task ChannelOnlyRule_CreatesDeliveryAuditWithoutInApp()
    {
        var h = new Harness();
        var user = new AppUser { Id = Guid.NewGuid(), Role = UserRole.SystemAdministrator, IsActive = true };
        var service = WithRule(h, new NotificationRule
        {
            TypeCode = NotificationTypeCodes.System,
            IsEnabled = true,
            RecipientRoles = "SystemAdministrator",
            ChannelCodes = "email"
        }, user);
        h.Channels.Add(new NotificationChannel { ChannelCode = "email", IsEnabled = true });
        await service.NotifyAsync(NotificationTypeCodes.System, "test");
        Assert.Equal("delivery", Assert.Single(h.Created).Channel);
        Assert.Equal("failed", Assert.Single(h.Deliveries).Status);
    }

    [Fact]
    public async Task Preview_RendersTokensWithoutSending()
    {
        var h = new Harness();
        var service = WithRule(h, new NotificationRule
        {
            TypeCode = NotificationTypeCodes.RasRelayOn,
            IsEnabled = true,
            RecipientRoles = "FarmAdministrator",
            ChannelCodes = "in_app",
            TitleTemplate = "{name} đã bật",
            BodyTemplate = "{message}"
        });

        var result = await service.PreviewRuleAsync(
            NotificationTypeCodes.RasRelayOn,
            new Dictionary<string, string?> { ["name"] = "Máy bơm 1", ["message"] = "Máy bơm 1 đã bật" });

        result.Data!.Title.Should().Be("Máy bơm 1 đã bật");
        result.Data.Body.Should().Be("Máy bơm 1 đã bật");
        h.Created.Should().BeEmpty();
    }

    [Fact]
    public async Task RegisterPushToken_RejectsTokenActiveOnAnotherAccount()
    {
        var owner = Guid.NewGuid();
        var token = new UserPushToken { UserId = owner, Token = "existing-token", IsActive = true };
        var repo = new Mock<IRepository<UserPushToken>>();
        repo.Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<UserPushToken, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<UserPushToken, bool>> predicate, CancellationToken _) =>
                new[] { token }.Where(predicate.Compile()).ToList());
        _uow.Setup(u => u.UserPushTokens).Returns(repo.Object);
        Func<Task> act = () => Create().RegisterPushTokenAsync(Guid.NewGuid(), new RegisterPushTokenRequest(token.Token, "android", "device"));
        (await act.Should().ThrowAsync<CrabSenseBE.Application.Common.AppException>()).Which.StatusCode.Should().Be(409);
        Assert.True(token.IsActive);
        _uow.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RegisterPushToken_CreatesNewToken()
    {
        var userId = Guid.NewGuid();
        var repo = new Mock<IRepository<UserPushToken>>();
        var stored = new List<UserPushToken>();

        repo.Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<UserPushToken, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<UserPushToken, bool>> pred, CancellationToken _) =>
                stored.AsQueryable().Where(pred).ToList());
        repo.Setup(r => r.AddAsync(It.IsAny<UserPushToken>(), It.IsAny<CancellationToken>()))
            .Callback<UserPushToken, CancellationToken>((t, _) => stored.Add(t))
            .Returns(Task.CompletedTask);

        _uow.Setup(u => u.UserPushTokens).Returns(repo.Object);
        _uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        var result = await Create().RegisterPushTokenAsync(
            userId, new RegisterPushTokenRequest("fcm-token-abc", "android", "device-1"));

        result.Success.Should().BeTrue();
        stored.Should().ContainSingle(t => t.Token == "fcm-token-abc" && t.IsActive);
    }
    [Theory]
    [InlineData("false", "Khu 1 đã hoàn thành thả cua")]
    [InlineData("true", "Lô LOT-01 đã phân hộp xong")]
    public async Task Notify_StockingCompletionUsesTheCorrectTitle(string lotCompleted, string expected)
    {
        var manager = new AppUser { Id = Guid.NewGuid(), Role = UserRole.FarmManager, IsActive = true };
        var h = new Harness();
        var service = WithRule(h, new NotificationRule
        {
            TypeCode = NotificationTypeCodes.CrabLotStockingCompleted,
            IsEnabled = true,
            RecipientRoles = "FarmManager",
            ChannelCodes = "in_app",
            TitleTemplate = "Lô {lotCode} đã phân hộp xong",
            BodyTemplate = "{message}"
        }, manager);

        await service.NotifyAsync(NotificationTypeCodes.CrabLotStockingCompleted,
            "Đã hoàn thành công việc.", tokens: new Dictionary<string, string?>
            {
                ["lotCode"] = "LOT-01",
                ["areaName"] = "Khu 1",
                ["lotCompleted"] = lotCompleted,
                ["targetType"] = "crab_lot_stocking",
                ["targetId"] = Guid.NewGuid().ToString()
            }, recipientUserIds: [manager.Id]);

        Assert.Equal(expected, Assert.Single(h.Created).Title);
    }

    [Fact]
    public async Task Notify_WithRecipientUserIds_SendsOnlyToRequestedStaffInArea()
    {
        var areaId = Guid.NewGuid();
        var assignedStaff = new AppUser
        {
            Id = Guid.NewGuid(),
            Role = UserRole.FarmStaff,
            IsActive = true
        };
        var anotherStaffInSameArea = new AppUser
        {
            Id = Guid.NewGuid(),
            Role = UserRole.FarmStaff,
            IsActive = true
        };

        var h = new Harness();
        var service = WithRule(h, new NotificationRule
        {
            TypeCode = NotificationTypeCodes.AssignmentAssigned,
            IsEnabled = true,
            ScopeByArea = true,
            RecipientRoles = "FarmStaff",
            ChannelCodes = "in_app",
            BodyTemplate = "{message}"
        }, assignedStaff, anotherStaffInSameArea);

        var areas = new Mock<IRepository<FarmingArea>>();
        areas.Setup(r => r.Query())
            .Returns(Array.Empty<FarmingArea>().AsQueryable());

        var managers = new Mock<IRepository<FarmManagerAssignment>>();
        managers.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<FarmManagerAssignment, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FarmManagerAssignment>());

        var staffAssignments = new Mock<IRepository<FarmStaffAssignment>>();
        staffAssignments.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<FarmStaffAssignment, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
            new FarmStaffAssignment
            {
                StaffUserId = assignedStaff.Id,
                FarmingAreaId = areaId
            },
            new FarmStaffAssignment
            {
                StaffUserId = anotherStaffInSameArea.Id,
                FarmingAreaId = areaId
            }
            });

        _uow.Setup(u => u.FarmingAreas).Returns(areas.Object);
        _uow.Setup(u => u.FarmManagerAssignments).Returns(managers.Object);
        _uow.Setup(u => u.FarmStaffAssignments).Returns(staffAssignments.Object);

        await service.NotifyAsync(
            NotificationTypeCodes.AssignmentAssigned,
            "Bạn được giao Assignment HA-001.",
            areaId: areaId,
            recipientUserIds: [assignedStaff.Id]);

        h.Created.Should().ContainSingle();
        h.Created[0].UserId.Should().Be(assignedStaff.Id);
    }
}
