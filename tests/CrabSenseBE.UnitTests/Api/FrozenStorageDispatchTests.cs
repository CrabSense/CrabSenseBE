using System.Net;
using System.Text;
using System.Text.Json;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.UnitTests.Api;

public sealed partial class FrozenStoragePermissionTests
{
    private const string DispatchUrl = "/api/frozen-dispatches";
    private const string ConfirmInboundUrl = "/api/frozen-storage-transactions/confirm-harvest-voucher";
    private static readonly Guid OtherStaffA = Guid.Parse("99999999-0000-0000-0000-0000000000f5");
    private static readonly Guid UnassignedStaff = Guid.Parse("99999999-0000-0000-0000-0000000000f6");
    private readonly List<HarvestLine> _harvestLines = [];
    private readonly List<Notification> _dispatchNotifications = [];
    private FrozenLot _otherLot = null!;

    [Fact]
    public async Task Expired_dispatch_is_blocked_and_disposal_records_stock_once()
    {
        var item = AddStock(_lotA, true, "Ngăn A");
        var dispatchId = await AssignAsync((LotA, 1));
        var line = Assert.Single(_transactions);
        var disposePath = $"/api/frozen-lots/{LotA}/dispose-expired";
        var disposal = new { quantity = 1, weightKg = 0.2m, reason = "Hàng hết hạn" };
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(AppRoles.FarmManager, ManagerA,
            disposePath, disposal)).Status);

        _lotA.ExpiryDate = DateTime.UtcNow.Date.AddDays(-2);
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(AppRoles.FarmStaff, StaffA,
            $"{DispatchUrl}/{dispatchId}/confirm", new { lines = new[] {
                new { transactionId = line.Id, groupChecked = true, barcodes = Array.Empty<string>() }
            } })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(AppRoles.FarmStaff, StaffA,
            disposePath, disposal)).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(AppRoles.FarmManager, ManagerA,
            disposePath, disposal)).Status);
        Assert.Empty(_adjustments);

        Assert.Equal(HttpStatusCode.OK, (await PostAsync(AppRoles.FarmManager, ManagerA,
            $"{DispatchUrl}/{dispatchId}/cancel",
            new { expectedStaffId = StaffA, reason = "Hết hạn", confirmedNotDispatched = true })).Status);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(AppRoles.FarmManager, ManagerA,
            disposePath, disposal)).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(AppRoles.FarmManager, ManagerA,
            disposePath, disposal)).Status);

        Assert.Equal((0, 0m), (_lotA.Quantity, _lotA.WeightKg));
        Assert.Equal(FrozenLotStatus.Expired, _lotA.Status);
        Assert.Equal("Disposed", item.StockState);
        var adjustment = Assert.Single(_adjustments);
        Assert.Equal((-1, -0.2m), (adjustment.QuantityDelta, adjustment.WeightDeltaKg));
        Assert.Equal(ManagerA, adjustment.PerformedByUserId);
        Assert.Equal(disposal.reason, adjustment.Reason);
    }

    [Fact]
    public async Task Cancel_dispatch_releases_both_lots_without_moving_stock()
    {
        _otherLot.FarmingAreaId = AreaA;
        var first = AddStock(_lotA, true, "Ngăn A");
        var second = AddStock(_otherLot, true, "Ngăn B");
        var id = await AssignAsync((LotA, 1), (LotB, 1));
        var path = $"{DispatchUrl}/{id}/cancel";

        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(AppRoles.FarmManager, ManagerA,
            path, new { expectedStaffId = StaffA, reason = "Hủy chuyến", confirmedNotDispatched = false })).Status);
        Assert.NotNull(first.OutboundTransactionId);
        var request = new { expectedStaffId = StaffA, reason = "Hủy chuyến", confirmedNotDispatched = true };
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(AppRoles.FarmStaff, StaffA, path, request)).Status);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(AppRoles.FarmManager, ManagerA, path, request)).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(AppRoles.FarmManager, ManagerA, path, request)).Status);

        Assert.All(_transactions, line =>
        {
            Assert.Equal(FrozenStorageTransactionStatus.Cancelled, line.Status);
            Assert.Equal("Hủy chuyến", line.CancellationReason);
        });
        Assert.Null(first.OutboundTransactionId);
        Assert.Null(second.OutboundTransactionId);
        Assert.Equal((1, 0.2m), (_lotA.Quantity, _lotA.WeightKg));
        Assert.Equal((1, 0.2m), (_otherLot.Quantity, _otherLot.WeightKg));
        Assert.Empty(_adjustments);
        Assert.Equal(StaffA, Assert.Single(_dispatchNotifications,
            n => n.TypeCode == "frozen_dispatch_cancelled").UserId);
    }

    [Fact]
    public async Task Reassign_dispatch_keeps_reservations_and_only_new_staff_can_confirm()
    {
        var item = AddStock(_lotA, true, "Ngăn A");
        var id = await AssignAsync((LotA, 1));
        var path = $"{DispatchUrl}/{id}/reassign";
        var line = Assert.Single(_transactions);
        var payload = new { lines = new[] {
            new { transactionId = line.Id, groupChecked = true, barcodes = Array.Empty<string>() }
        } };

        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(AppRoles.FarmManager, ManagerA, path,
            new { expectedStaffId = StaffA, staffId = UnassignedStaff })).Status);
        var change = new { expectedStaffId = StaffA, staffId = OtherStaffA };
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(AppRoles.FarmManager, ManagerA, path, change)).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(AppRoles.FarmManager, ManagerA, path, change)).Status);
        Assert.Equal(OtherStaffA, line.AssignedStaffId);
        Assert.Equal(line.Id, item.OutboundTransactionId);
        Assert.Empty(_adjustments);
        Assert.Equal(StaffA, Assert.Single(_dispatchNotifications,
            n => n.TypeCode == "frozen_dispatch_reassigned").UserId);
        Assert.Contains(_dispatchNotifications, n => n.TypeCode == "frozen_dispatch_assigned" && n.UserId == OtherStaffA);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(AppRoles.FarmStaff, StaffA,
            $"{DispatchUrl}/{id}/confirm", payload)).Status);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(AppRoles.FarmStaff, OtherStaffA,
            $"{DispatchUrl}/{id}/confirm", payload)).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(AppRoles.FarmManager, ManagerA,
            $"{DispatchUrl}/{id}/cancel",
            new { expectedStaffId = OtherStaffA, reason = "Đã xuất", confirmedNotDispatched = true })).Status);
    }

    [Fact]
    public async Task Dispatch_assignment_requires_a_manager_and_staff_in_their_scope()
    {
        AddStock(_lotA, true, "Tủ A");
        var line = new { frozenLotId = LotA, quantity = 1 };
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(
            AppRoles.FarmStaff, StaffA, DispatchUrl, Assignment(StaffA, true, line))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(
            AppRoles.FarmManager, ManagerA, DispatchUrl, Assignment(UnassignedStaff, true, line))).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(
            AppRoles.FarmManager, ManagerA, DispatchUrl,
            Assignment(StaffA, true, new { frozenLotId = LotB, quantity = 1 }))).Status);
        Assert.Empty(_transactions);
        Assert.Empty(_dispatchNotifications);
        Assert.Null(Assert.Single(_items).OutboundTransactionId);
    }

    [Fact]
    public async Task Only_assigned_staff_can_view_or_confirm_their_dispatch()
    {
        AddStock(_lotA, true, "Ngăn 1");
        var id = await AssignAsync((LotA, 1));
        var line = Assert.Single(_transactions);
        using var list = await _api.SendAsync(AppRoles.FarmStaff, OtherStaffA, HttpMethod.Get,
            $"{DispatchUrl}?farmingAreaId={AreaA}");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        using var body = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
        Assert.Equal(0, body.RootElement.GetProperty("data").GetArrayLength());

        var payload = Confirmation(line.Id, group: true);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(
            AppRoles.FarmStaff, OtherStaffA, $"{DispatchUrl}/{id}/confirm", payload)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(
            AppRoles.FarmManager, ManagerA, $"{DispatchUrl}/{id}/confirm", payload)).Status);
        Assert.Equal(1, _lotA.Quantity);
        Assert.Empty(_adjustments);
    }

    [Fact]
    public async Task Dispatch_across_two_lots_preserves_other_type_and_notifies_once_on_retry()
    {
        _otherLot.FarmingAreaId = AreaA;
        var whole = AddStock(_lotA, true, "Ngăn lột");
        var meat = AddStock(_lotA, false, "Ngăn thịt");
        var partial = AddStock(_otherLot, true, "Tủ B");
        partial.HarvestDate = DateTime.UtcNow.AddDays(-3);
        var remaining = AddStock(_otherLot, true, "Tủ B");
        var id = await AssignAsync((LotA, 1), (LotB, 1));

        Assert.Equal(2, _lotA.Quantity);
        Assert.Equal(2, _otherLot.Quantity);
        Assert.Equal("frozen_dispatch_assigned", Assert.Single(_dispatchNotifications).TypeCode);
        Assert.Equal(StaffA, _dispatchNotifications[0].UserId);
        Assert.Equal(id, _dispatchNotifications[0].TargetId);
        var fullLine = Assert.Single(_transactions, x => x.FrozenLotId == LotA);
        var partialLine = Assert.Single(_transactions, x => x.FrozenLotId == LotB);
        Assert.True(fullLine.DispatchWholeTypeGroup);
        Assert.False(partialLine.DispatchWholeTypeGroup);
        Assert.Equal(fullLine.Id, whole.OutboundTransactionId);
        Assert.Equal(partialLine.Id, partial.OutboundTransactionId);
        Assert.Null(remaining.OutboundTransactionId);
        Assert.Null(meat.OutboundTransactionId);

        var payload = new
        {
            lines = new[]
            {
                new { transactionId = fullLine.Id, groupChecked = true, barcodes = Array.Empty<string>() },
                new { transactionId = partialLine.Id, groupChecked = false, barcodes = new[] { partial.BarcodeValue } }
            }
        };
        for (var attempt = 0; attempt < 2; attempt++)
            Assert.Equal(HttpStatusCode.OK, (await PostAsync(
                AppRoles.FarmStaff, StaffA, $"{DispatchUrl}/{id}/confirm", payload)).Status);

        Assert.Equal((1, 0.2m), (_lotA.Quantity, _lotA.WeightKg));
        Assert.Equal((1, 0.2m), (_otherLot.Quantity, _otherLot.WeightKg));
        Assert.Equal("Dispatched", whole.StockState);
        Assert.Equal("Dispatched", partial.StockState);
        Assert.Equal("Available", meat.StockState);
        Assert.Equal("Available", remaining.StockState);
        Assert.Equal(2, _adjustments.Count);
        Assert.All(_adjustments, x =>
        {
            Assert.Equal(-1, x.QuantityDelta);
            Assert.Equal(-0.2m, x.WeightDeltaKg);
        });
        var notice = Assert.Single(_dispatchNotifications, x => x.TypeCode == "frozen_dispatch_completed");
        Assert.Equal(ManagerA, notice.UserId);
        Assert.Equal(id, notice.TargetId);
    }

    [Fact]
    public async Task Partial_dispatch_rejects_group_duplicate_foreign_and_missing_scans()
    {
        var first = AddStock(_lotA, true, "Ngăn A");
        first.HarvestDate = DateTime.UtcNow.AddDays(-3);
        var second = AddStock(_lotA, true, "Ngăn A");
        var id = await AssignAsync((LotA, 1));
        var line = Assert.Single(_transactions);
        var rejected = new[]
        {
            Confirmation(line.Id, group: true),
            Confirmation(line.Id, group: false),
            Confirmation(line.Id, false, first.BarcodeValue, first.BarcodeValue),
            Confirmation(line.Id, false, second.BarcodeValue)
        };
        foreach (var payload in rejected)
            Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(
                AppRoles.FarmStaff, StaffA, $"{DispatchUrl}/{id}/confirm", payload)).Status);

        Assert.Empty(_adjustments);
        Assert.Equal(2, _lotA.Quantity);
        Assert.Single(_dispatchNotifications);
        // Yêu cầu thứ hai không được giữ lại chính con đã giữ cho yêu cầu đầu.
        await AssignAsync((LotA, 1));
        Assert.NotEqual(first.OutboundTransactionId, second.OutboundTransactionId);
    }

    [Fact]
    public async Task Dispatch_rejects_insufficient_type_and_expiry_before_delivery()
    {
        var item = AddStock(_lotA, true, "Ngăn lột");
        AddStock(_lotA, false, "Ngăn thịt");
        var unavailable = Assignment(StaffA, true, new { frozenLotId = LotA, quantity = 2 });
        Assert.Equal(HttpStatusCode.Conflict,
            (await PostAsync(AppRoles.FarmManager, ManagerA, DispatchUrl, unavailable)).Status);
        Assert.Empty(_transactions);
        Assert.Null(item.OutboundTransactionId);

        var id = await AssignAsync((LotA, 1));
        var line = Assert.Single(_transactions);
        _lotA.ExpiryDate = DateTime.UtcNow.AddDays(-2);
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(AppRoles.FarmStaff, StaffA,
            $"{DispatchUrl}/{id}/confirm", Confirmation(line.Id, group: true))).Status);
        Assert.Empty(_adjustments);
        Assert.Equal("Available", item.StockState);
        Assert.Equal(2, _lotA.Quantity);
        Assert.DoesNotContain(_dispatchNotifications, x => x.TypeCode == "frozen_dispatch_completed");
    }

    [Theory]
    [InlineData("Tủ riêng", HttpStatusCode.OK)]
    [InlineData(" ngăn  1 ", HttpStatusCode.Conflict)]
    [InlineData(null, HttpStatusCode.Conflict)]
    public async Task Whole_group_rechecks_the_physical_position_at_confirmation(
        string? incomingLocation, HttpStatusCode expected)
    {
        var held = AddStock(_lotA, true, "Ngăn 1");
        var id = await AssignAsync((LotA, 1));
        var line = Assert.Single(_transactions);
        var incoming = AddStock(_lotA, true, incomingLocation);

        Assert.Equal(expected, (await PostAsync(AppRoles.FarmStaff, StaffA,
            $"{DispatchUrl}/{id}/confirm", Confirmation(line.Id, group: true))).Status);
        if (expected == HttpStatusCode.Conflict)
        {
            Assert.Equal(2, _lotA.Quantity);
            Assert.Empty(_adjustments);
            Assert.Equal(HttpStatusCode.OK, (await PostAsync(AppRoles.FarmStaff, StaffA,
                $"{DispatchUrl}/{id}/confirm", Confirmation(line.Id, false, held.BarcodeValue))).Status);
        }
        Assert.Equal(1, _lotA.Quantity);
        Assert.Equal("Available", incoming.StockState);
    }

    [Theory]
    [InlineData(" ngăn  1 ", HttpStatusCode.BadRequest)]
    [InlineData(null, HttpStatusCode.BadRequest)]
    [InlineData("Ngăn 2", HttpStatusCode.OK)]
    public async Task Mixed_inbound_requires_separate_positions_and_approval_records_each_crab(
        string? meatLocation, HttpStatusCode expected)
    {
        _lotA.IsOpenForInbound = true;
        var voucher = new HarvestVoucher { FarmingAreaId = AreaA, Status = HarvestStatus.Completed };
        _vouchers.Add(voucher);
        var soft = AddCrab(_lotA, true, null, voucher.Id);
        var meat = AddCrab(_lotA, false, null, voucher.Id);

        var submitted = await PostAsync(AppRoles.FarmStaff, StaffA, ConfirmInboundUrl, new
        {
            harvestVoucherId = voucher.Id, frozenLotId = LotA,
            softshellStorageLocation = "Ngăn 1", hardshellStorageLocation = meatLocation
        });
        Assert.Equal(expected, submitted.Status);
        Assert.Equal(0, _lotA.Quantity);
        Assert.All(_items, x => Assert.Null(x.InboundStorageLocation));
        if (expected != HttpStatusCode.OK)
        {
            Assert.Empty(_transactions);
            return;
        }

        var transaction = Assert.Single(_transactions);
        Assert.Equal("Ngăn 1", transaction.SoftshellStorageLocation);
        Assert.Equal("Ngăn 2", transaction.HardshellStorageLocation);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(AppRoles.FarmManager, ManagerA,
            $"/api/frozen-storage-transactions/{transaction.Id}/approve", new { })).Status);
        Assert.Equal((2, 0.4m), (_lotA.Quantity, _lotA.WeightKg));
        Assert.Equal("Ngăn 1", soft.InboundStorageLocation);
        Assert.Equal("Ngăn 2", meat.InboundStorageLocation);
        Assert.All(_items, x => Assert.Equal("Available", x.StockState));
    }

    [Fact]
    public async Task Late_inbound_is_accepted_and_reported_late()
    {
        _lotA.IsOpenForInbound = true;
        var harvest = DateTime.UtcNow.AddHours(-4);
        var voucher = new HarvestVoucher
        {
            FarmingAreaId = AreaA, Status = HarvestStatus.Completed, HarvestDate = harvest
        };
        _vouchers.Add(voucher);
        AddCrab(_lotA, true, null, voucher.Id);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(AppRoles.FarmStaff, StaffA,
            ConfirmInboundUrl, new
            {
                harvestVoucherId = voucher.Id, frozenLotId = LotA, softshellStorageLocation = "Tủ A"
            })).Status);
        var transaction = Assert.Single(_transactions);
        Assert.Equal(FrozenStorageTransactionStatus.PendingApproval, transaction.Status);
        using var response = await _api.SendAsync(AppRoles.FarmManager, ManagerA, HttpMethod.Get,
            $"/api/frozen-storage-transactions/{transaction.Id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var data = json.RootElement.GetProperty("data");
        Assert.True(data.GetProperty("inboundSubmittedLate").GetBoolean());
        Assert.Equal(harvest.AddHours(3), data.GetProperty("inboundDeadlineUtc").GetDateTime());
    }

    [Fact]
    public async Task Inbound_approval_rejects_position_now_occupied_by_the_other_type()
    {
        _lotA.IsOpenForInbound = true;
        var voucher = new HarvestVoucher { FarmingAreaId = AreaA, Status = HarvestStatus.Completed };
        _vouchers.Add(voucher);
        var pending = AddCrab(_lotA, true, null, voucher.Id);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(AppRoles.FarmStaff, StaffA,
            ConfirmInboundUrl, new
            {
                harvestVoucherId = voucher.Id, frozenLotId = LotA, softshellStorageLocation = "Tủ A"
            })).Status);

        // Vị trí được một phiếu khác sử dụng sau khi Staff gửi yêu cầu.
        AddStock(_lotA, false, " tủ a ");
        var transaction = Assert.Single(_transactions);
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(AppRoles.FarmManager, ManagerA,
            $"/api/frozen-storage-transactions/{transaction.Id}/approve", new { })).Status);
        Assert.Equal(FrozenStorageTransactionStatus.PendingApproval, transaction.Status);
        Assert.Equal("PendingInbound", pending.StockState);
        Assert.Null(pending.InboundStorageLocation);
        Assert.Equal(1, _lotA.Quantity);
        Assert.Empty(_adjustments);
    }

    private FrozenCrabItem AddStock(FrozenLot lot, bool softshell, string? location)
    {
        var item = AddCrab(lot, softshell, location);
        lot.Quantity++;
        lot.WeightKg += 0.2m;
        return item;
    }

    private FrozenCrabItem AddCrab(FrozenLot lot, bool softshell, string? location, Guid? voucher = null)
    {
        var line = new HarvestLine { HarvestVoucherId = voucher ?? Guid.NewGuid(), IsSoftshell = softshell };
        _harvestLines.Add(line);
        var item = new FrozenCrabItem
        {
            FrozenLotId = lot.Id, LotCode = lot.LotCode, HarvestLineId = line.Id,
            BarcodeValue = $"FC-TEST-{_items.Count + 1}", HarvestDate = DateTime.UtcNow.AddDays(-1),
            WeightGram = 200m, InboundStorageLocation = location,
            StockState = voucher.HasValue ? "PendingInbound" : "Available"
        };
        _items.Add(item);
        return item;
    }

    [Fact]
    public async Task Rescheduling_updates_every_lot_audits_and_notifies_once()
    {
        var a = AddStock(_lotA, true, "Ngăn A");
        _otherLot.FarmingAreaId = AreaA;
        AddStock(_otherLot, true, "Ngăn B");
        var id = await AssignAsync((LotA, 1), (LotB, 1));
        var previous = _transactions[0].DispatchScheduledAt!.Value;
        var next = previous.AddHours(-2);
        var reservation = a.OutboundTransactionId;
        var change = new { expectedStaffId = StaffA, expectedScheduledAt = previous, scheduledAt = next };
        var path = $"{DispatchUrl}/{id}/reschedule";

        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(AppRoles.FarmStaff, StaffA, path, change)).Status);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(AppRoles.FarmManager, ManagerA, path, change)).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(AppRoles.FarmManager, ManagerA, path, change)).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(AppRoles.FarmManager, ManagerA, path,
            new { expectedStaffId = StaffA, expectedScheduledAt = next, scheduledAt = DateTimeOffset.UtcNow.AddHours(-1) })).Status);
        Assert.All(_transactions, line =>
        {
            Assert.Equal(next, line.DispatchScheduledAt);
            Assert.Contains(ManagerA.ToString(), line.DispatchScheduleHistory);
        });
        Assert.Equal(reservation, a.OutboundTransactionId);
        Assert.Empty(_adjustments);
        Assert.Equal(StaffA, Assert.Single(_dispatchNotifications,
            n => n.TypeCode == "frozen_dispatch_rescheduled").UserId);
    }

    [Fact]
    public async Task Manager_can_assign_to_self_and_confirm_using_the_same_stock_checks()
    {
        var item = AddStock(_lotA, true, "Ngăn A");
        var assignment = await PostAsync(AppRoles.FarmManager, ManagerA, DispatchUrl,
            Assignment(ManagerA, true, new { frozenLotId = LotA, quantity = 1 }));
        Assert.Equal(HttpStatusCode.OK, assignment.Status);
        var line = Assert.Single(_transactions);
        var path = $"{DispatchUrl}/{line.DispatchRequestId}/confirm";
        var payload = Confirmation(line.Id, true);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await PostAsync(AppRoles.FarmStaff, StaffA, path, payload)).Status);
        Assert.Equal(HttpStatusCode.OK,
            (await PostAsync(AppRoles.FarmManager, ManagerA, path, payload)).Status);
        Assert.Equal(ManagerA, line.PerformedByUserId);
        Assert.Equal("Dispatched", item.StockState);
        Assert.Single(_adjustments);
    }

    private async Task<Guid> AssignAsync(params (Guid LotId, int Quantity)[] lines)
    {
        var result = await PostAsync(AppRoles.FarmManager, ManagerA, DispatchUrl,
            Assignment(StaffA, true, lines.Select(x => new { frozenLotId = x.LotId, quantity = x.Quantity }).ToArray()));
        Assert.Equal(HttpStatusCode.OK, result.Status);
        using var json = JsonDocument.Parse(result.Body);
        return json.RootElement.GetProperty("data").GetGuid();
    }

    private static object Assignment(Guid staff, bool softshell, params object[] lines) =>
        new { farmingAreaId = AreaA, staffId = staff, isSoftshell = softshell, lines };

    private static object Confirmation(Guid id, bool group, params string[] scans) =>
        new { lines = new[] { new { transactionId = id, groupChecked = group, barcodes = scans } } };

    private async Task<(HttpStatusCode Status, string Body)> PostAsync(
        string role, Guid actor, string url, object body)
    {
        using var payload = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using var result = await _api.SendAsync(role, actor, HttpMethod.Post, url, payload);
        return (result.StatusCode, await result.Content.ReadAsStringAsync());
    }
}
