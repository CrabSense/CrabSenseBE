using CrabSenseBE.Api.Controllers;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace CrabSenseBE.UnitTests.Application;

public sealed class DashboardMoltingReviewTests
{
    private static readonly DateTime Now = new(2026, 12, 28, 18, 0, 0, DateTimeKind.Utc); // 01:00 in Vietnam
    private static AppDbContext Create() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static (Crab Crab, Box Box, Alert Alert, CrabBoxAllocation Allocation) AddReview(
        AppDbContext db, FarmingArea area, int age, string code)
    {
        var row = new FarmingRow { FarmingAreaId = area.Id, Code = "D1" };
        var box = new Box { FarmingRowId = row.Id, Code = code, IsOccupied = true, TierNumber = 2, ColumnNumber = 4 };
        var crab = new Crab { BoxId = box.Id, Code = "C" + code, StockedAt = Now.AddDays(-2) };
        var allocation = new CrabBoxAllocation { BoxId = box.Id, CrabId = crab.Id, StartTime = crab.StockedAt };
        var alert = new Alert { IncidentType = "crab_molting", SourceType = "Box", SourceId = box.Id.ToString("D"),
            FarmingAreaId = area.Id, ReviewCrabId = crab.Id, CreatedAt = Now.AddMinutes(-age) };
        db.AddRange(row, box, crab, allocation, alert);
        return (crab, box, alert, allocation);
    }

    [Fact]
    public async Task Overview_preserves_open_totals_but_separates_cycles_from_attention_and_successful_molts()
    {
        await using var db = Create();
        var area = new FarmingArea { Code = "A" };
        var other = new FarmingArea { Code = "B" };
        db.AddRange(area, other);
        var first = AddReview(db, area, 170, "01");
        first.Alert.LastOccurredAt = Now.AddMinutes(-1);
        first.Alert.OccurrenceCount = 7;
        first.Alert.SourceId = first.Box.Id.ToString("N");
        foreach (var age in new[] { 30, 50, 120, 140, 150 }) AddReview(db, area, age, age.ToString());
        AddReview(db, other, 179, "outside");
        db.AddRange(new Alert { FarmingAreaId = area.Id, IncidentType = "observation" },
            new AiDetection { FarmingAreaId = area.Id, Status = "completed", DetectionType = "molt", DetectedAt = Now });
        await db.SaveChangesAsync();
        var uow = new UnitOfWork(db);
        var cards = new DashboardCards(uow, [area.Id], Now);
        var overview = await cards.OverviewAsync(UserRole.FarmAdministrator, new(null,null,null,null,0,0,null), default);
        Assert.Equal((7, 1, 0), (overview.OpenAlerts, overview.AcknowledgeableAlerts, overview.MoltedToday));
        Assert.Equal("other", Assert.Single(overview.AlertGroups).Kind);
        var preview = overview.MoltingReview!;
        Assert.True(preview.HasDetectionData);
        Assert.Equal((6, 2, 5, true), (preview.PendingCount, preview.UrgentCount, preview.Items.Count, preview.HasMore));
        var item = preview.Items[0];
        Assert.Equal((first.Alert.Id, Now.AddMinutes(10), 7), (item.AlertId, item.ReviewExpiresAt, item.OccurrenceCount));
        Assert.Equal(first.Box.Id, item.BoxId);
        Assert.Equal(2, item.TierNumber);
        var reviews = new DashboardMoltingReviews(uow, [area.Id], Now);
        var page = await reviews.ReadAsync(2, 5, default);
        Assert.Equal(6, page.PendingCount);
        Assert.False(page.HasMore);
        Assert.Equal("30", Assert.Single(page.Items).BoxCode);
        var manager = await cards.OverviewAsync(UserRole.FarmManager, new(null,null,null,null,0,0,null), default);
        Assert.Null(manager.MoltingReview);
    }

    [Fact]
    public async Task Expiry_uses_Vietnam_deadline_once_even_if_worker_is_late_and_ignores_closed_reviews()
    {
        await using var db = Create();
        var area = new FarmingArea();
        db.Add(area);
        var due = AddReview(db, area, 180, "due");
        var midnight = AddReview(db, area, 240, "midnight");
        var older = AddReview(db, area, 241, "yesterday");
        foreach (var expired in new[] { midnight.Alert, older.Alert })
        {
            expired.Status = AlertStatus.Resolved;
            expired.ResolutionReason = "Molting confirmation window expired";
            expired.ResolvedAt = Now;
        }
        foreach (var reason in new[] { "Molt confirmed", "AI false positive", "Box emptied after harvest or crab removal" })
        {
            var closed = AddReview(db, area, 190, reason).Alert;
            closed.Status = AlertStatus.Resolved;
            closed.ResolutionReason = reason;
        }
        await db.SaveChangesAsync();
        var reviews = new DashboardMoltingReviews(new UnitOfWork(db), [area.Id], Now);
        var result = await reviews.ReadAsync(1, 20, default);
        Assert.Equal((0, 0, 2), (result.PendingCount, result.UrgentCount, result.ExpiredTodayCount));
        Assert.Equal(AlertStatus.Active, due.Alert.Status);
        Assert.False(db.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task Rejects_changed_occupants_invalid_links_and_duplicate_cycles_without_exposing_another_farm()
    {
        await using var db = Create();
        var area = new FarmingArea();
        var other = new FarmingArea();
        db.AddRange(area, other);
        AddReview(db, area, 10, "missing").Alert.ReviewCrabId = null;
        AddReview(db, area, 20, "moved").Crab.BoxId = null;
        AddReview(db, area, 30, "return").Allocation.StartTime = Now.AddMinutes(-1);
        AddReview(db, area, 50, "harvest").Crab.Status = CrabStatus.Harvested;
        AddReview(db, area, 60, "wrong").Alert.SourceId = "invalid";
        AddReview(db, other, 120, "private").Alert.FarmingAreaId = area.Id;
        var keep = AddReview(db, area, 160, "one");
        db.Add(new Alert { FarmingAreaId = area.Id, IncidentType = "crab_molting", SourceType = "Box",
            SourceId = keep.Box.Id.ToString("N"), ReviewCrabId = keep.Crab.Id, CreatedAt = Now });
        db.Add(new AiDetection { FarmingAreaId = other.Id, Status = "completed", DetectionType = "molt" });
        await db.SaveChangesAsync();
        var reviews = new DashboardMoltingReviews(new UnitOfWork(db), [area.Id], Now);
        var result = await reviews.ReadAsync(1, 20, default);
        Assert.False(result.HasDetectionData);
        Assert.Equal((1, 6), (result.PendingCount, result.UnverifiedCount));
        Assert.Equal(keep.Alert.Id, Assert.Single(result.Items).AlertId);
        await Assert.ThrowsAsync<AppException>(() => reviews.ReadAsync(0, 20, default));
        await Assert.ThrowsAsync<AppException>(() => reviews.ReadAsync(1, 101, default));
    }

    [Fact]
    public async Task Filters_before_paging_and_separates_expiry_from_manager_decisions()
    {
        await using var db = Create();
        var area = new FarmingArea { Code = "A" };
        var manager = new AppUser { FullName = "Manager A", Role = UserRole.FarmManager, IsActive = true };
        db.AddRange(area, manager, new FarmManagerAssignment { ManagerUserId = manager.Id, FarmingAreaId = area.Id });
        var urgent = AddReview(db, area, 150, "urgent");
        AddReview(db, area, 45, "pending");
        var legacy = AddReview(db, area, 60, "old");
        legacy.Alert.ReviewCrabId = null;
        AddReview(db, area, 180, "expired");
        Alert Close(string reason, int minutes)
        {
            var alert = AddReview(db, area, 90, reason).Alert;
            alert.Status = AlertStatus.Resolved;
            alert.ResolutionReason = reason;
            alert.ResolvedBy = manager.Id;
            alert.ResolvedAt = Now.AddMinutes(-minutes);
            return alert;
        }
        var confirmed = Close("Molt confirmed", 1);
        confirmed.ResolutionAction = "Confirmed softshell";
        Close("AI false positive", 60);
        Close("AI false positive", 61);
        var empty = Close("Box emptied after harvest or crab removal", 1);
        await db.SaveChangesAsync();
        var service = new DashboardMoltingReviews(new UnitOfWork(db), [area.Id], Now);
        var first = await service.ReadAsync(1, 1, default, status: "reviewedToday");
        Assert.Equal((2, 1, 1, 2, 1), (first.PendingCount, first.UrgentCount,
            first.ExpiredTodayCount, first.ReviewedTodayCount, first.UnverifiedCount));
        Assert.True(first.HasMore);
        Assert.Equal(confirmed.Id, Assert.Single(first.Items).AlertId);
        var next = await service.ReadAsync(2, 1, default, status: "reviewedToday");
        Assert.Equal("Rejected", Assert.Single(next.Items).ReviewStatus);
        var detail = await service.DetailAsync(confirmed.Id, null, "v", default);
        Assert.Equal("softshell", detail.Item.ConfirmedCondition);
        Assert.Equal(manager.FullName, detail.ReviewedBy);
        Assert.Equal(manager.FullName, Assert.Single(detail.Managers));
        Assert.Equal("BoxEmptied", (await service.DetailAsync(empty.Id, null, "v", default)).Item.ReviewStatus);
        var row = await service.ReadAsync(1, 5, default, status: "urgent", rowId: urgent.Box.FarmingRowId);
        Assert.Equal(urgent.Crab.Id, Assert.Single(row.Items).CrabId);
        Assert.Equal(1, row.TotalCount);
        var expired = await service.ReadAsync(1, 5, default, status: "expiredToday");
        Assert.Equal("Expired", Assert.Single(expired.Items).ReviewStatus);
        var unknown = Assert.Single((await service.ReadAsync(1, 5, default, status: "unverified")).Items);
        Assert.Null(unknown.CrabId);
        Assert.False(unknown.CanViewCrab);
        await Assert.ThrowsAsync<AppException>(() => service.ReadAsync(1, 5, default, status: "bad"));
        await Assert.ThrowsAsync<AppException>(() => service.ReadAsync(1, 5, default, rowId: Guid.NewGuid()));
        Assert.False(db.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task Area_and_identity_are_rechecked_when_drilling_into_a_case_or_card()
    {
        await using var db = Create();
        var admin = new AppUser { Role = UserRole.FarmAdministrator };
        var manager = new AppUser { Role = UserRole.FarmManager };
        var area = new FarmingArea { Code = "A" };
        var outside = new FarmingArea { Code = "B" };
        area.Administrators.Add(admin);
        db.AddRange(area, outside, admin, manager);
        var first = AddReview(db, area, 10, "01");
        var other = AddReview(db, outside, 10, "02");
        await db.SaveChangesAsync();
        var uow = new UnitOfWork(db);
        DashboardService Service(AppUser user) => new(uow,
            Mock.Of<ICurrentUserService>(u => u.IsAuthenticated && u.UserId == user.Id));
        await Assert.ThrowsAsync<AppException>(() => Service(manager).GetMoltingReviewAsync(first.Alert.Id, area.Id));
        var hidden = await Assert.ThrowsAsync<AppException>(() => Service(admin).GetMoltingReviewAsync(other.Alert.Id, null));
        Assert.Equal(404, hidden.StatusCode);
        var detail = (await Service(admin).GetMoltingReviewAsync(first.Alert.Id, area.Id)).Data!;
        Assert.Empty(detail.Managers);
        var cards = new DashboardCards(uow, [area.Id], Now);
        var visible = await cards.PageAsync("crabs", 1, default, filters: new() { ItemId = first.Crab.Id });
        Assert.Equal(first.Crab.Id, Assert.Single(visible.Items).Id);
        Assert.Empty((await cards.PageAsync("boxes", 1, default, filters: new() { ItemId = other.Box.Id })).Items);
    }

    [Fact]
    public async Task Evidence_requires_the_same_area_crab_box_and_cycle()
    {
        await using var db = Create();
        var area = new FarmingArea();
        db.Add(area);
        var review = AddReview(db, area, 10, "01");
        AiDetection Detection(int age) => new() { FarmingAreaId = area.Id, BoxId = review.Box.Id, CrabId = review.Crab.Id,
            DetectedAt = Now.AddMinutes(-age), Status = "completed", DetectionType = "molt",
            ImagePath = "annotation", ResultJson = """{"annotatedImageUrl":"image"}""" };
        var valid = Detection(9);
        var replacement = Detection(1);
        replacement.CrabId = Guid.NewGuid();
        var moved = Detection(2);
        moved.FarmingAreaId = Guid.NewGuid();
        db.AddRange(valid, replacement, moved, Detection(12), Detection(-200));
        await db.SaveChangesAsync();
        var uow = new UnitOfWork(db);
        var urls = await MoltingEvidence.ForAlertsAsync(uow, [review.Alert], default);
        Assert.Equal($"/ai/detections/{valid.Id}/image", urls[review.Alert.Id]);
        review.Alert.ReviewCrabId = null;
        Assert.Empty(await MoltingEvidence.ForAlertsAsync(uow, [review.Alert], default));
    }

    [Fact]
    public async Task Only_the_scoped_administrator_can_read_the_page_and_uncertain_images_never_create_pending_cases()
    {
        await using var db = Create();
        var admin = new AppUser { Role = UserRole.FarmAdministrator };
        var manager = new AppUser { Role = UserRole.FarmManager };
        var area = new FarmingArea();
        var other = new FarmingArea();
        area.Administrators.Add(admin);
        db.AddRange(admin, manager, area, other, new AiDetection
            { FarmingAreaId = area.Id, Status = "completed", DetectionType = "uncertain", DetectedAt = Now });
        await db.SaveChangesAsync();
        DashboardService Service(AppUser user) => new(new UnitOfWork(db),
            Mock.Of<ICurrentUserService>(u => u.IsAuthenticated && u.UserId == user.Id));
        var reviews = (await Service(admin).GetMoltingReviewsAsync(null, 1, 20)).Data!;
        Assert.True(reviews.HasDetectionData);
        Assert.Equal(0, reviews.PendingCount);
        await Assert.ThrowsAsync<AppException>(() => Service(admin).GetMoltingReviewsAsync(other.Id, 1, 20));
        var denied = await Assert.ThrowsAsync<AppException>(() => Service(manager).GetMoltingReviewsAsync(area.Id, 1, 20));
        Assert.Equal(403, denied.StatusCode);
        var action = typeof(DashboardController).GetMethod(nameof(DashboardController.MoltingReviews))!;
        Assert.Contains(action.GetCustomAttributes(typeof(AuthorizeAttribute), false).Cast<AuthorizeAttribute>(),
            auth => auth.Roles == AppRoles.FarmAdministrator);
    }
}
