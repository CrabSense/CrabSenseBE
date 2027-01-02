using System.Linq.Expressions;
using System.Net;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Moq;

namespace CrabSenseBE.UnitTests.Api;

public sealed partial class FrozenStoragePermissionTests
{
    private readonly List<FrozenCabinet> _cabinets = [];
    private readonly List<FrozenBin> _bins = [];

    private static Mock<IRepository<T>> CabinetRepository<T>(List<T> rows, Func<T, Guid> id) where T : class
    {
        var repo = Repo(rows, id);
        repo.Setup(r => r.FindAsync(It.IsAny<Expression<Func<T, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Expression<Func<T, bool>> predicate, CancellationToken _) => rows.Where(predicate.Compile()).ToArray());
        repo.Setup(r => r.AnyAsync(It.IsAny<Expression<Func<T, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Expression<Func<T, bool>> predicate, CancellationToken _) => rows.Any(predicate.Compile()));
        repo.Setup(r => r.AddAsync(It.IsAny<T>(), It.IsAny<CancellationToken>()))
            .Callback<T, CancellationToken>((row, _) => rows.Add(row)).Returns(Task.CompletedTask);
        repo.Setup(r => r.Remove(It.IsAny<T>())).Callback<T>(row => rows.Remove(row));
        return repo;
    }

    [Fact]
    public async Task Admin_can_delete_unused_bins_and_cabinet_in_own_area()
    {
        var cabinet = new FrozenCabinet { FarmingAreaId = AreaA, Name = "Tủ A" };
        var bin = new FrozenBin { CabinetId = cabinet.Id, Name = "A1" };
        _cabinets.Add(cabinet);
        _bins.AddRange([bin, new FrozenBin { CabinetId = cabinet.Id, Name = "A2" }]);
        var path = $"/api/frozen-cabinets/{cabinet.Id}";
        using var denied = await _api.SendAsync(AppRoles.FarmManager, ManagerA, HttpMethod.Delete,
            $"{path}/bins/{bin.Id}?farmingAreaId={AreaA}");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var wrongArea = await _api.SendAsync(AppRoles.FarmAdministrator, AdminA, HttpMethod.Delete,
            $"{path}?farmingAreaId={AreaB}");
        Assert.Equal(HttpStatusCode.Forbidden, wrongArea.StatusCode);
        using var deletedBin = await _api.SendAsync(AppRoles.FarmAdministrator, AdminA, HttpMethod.Delete,
            $"{path}/bins/{bin.Id}?farmingAreaId={AreaA}");
        Assert.Equal(HttpStatusCode.OK, deletedBin.StatusCode);
        Assert.DoesNotContain(bin, _bins);
        using var deletedCabinet = await _api.SendAsync(AppRoles.FarmAdministrator, AdminA, HttpMethod.Delete,
            $"{path}?farmingAreaId={AreaA}");
        Assert.Equal(HttpStatusCode.OK, deletedCabinet.StatusCode);
        Assert.Empty(_bins);
        Assert.Empty(_cabinets);
    }

    [Theory]
    [InlineData("Available")]
    [InlineData("PendingInbound")]
    [InlineData("Dispatched")]
    [InlineData("Outbound")]
    [InlineData("Inbound")]
    public async Task Deletion_preserves_occupied_bins_and_bin_history(string state)
    {
        var cabinet = new FrozenCabinet { FarmingAreaId = AreaA, Name = "Tủ A" };
        var bin = new FrozenBin { CabinetId = cabinet.Id, Name = "A1" };
        _cabinets.Add(cabinet);
        _bins.AddRange([new FrozenBin { CabinetId = cabinet.Id, Name = "A2" }, bin]);
        if (state == "Outbound")
            _transactions.Add(new FrozenStorageTransaction { FarmingAreaId = AreaA, DispatchBinId = bin.Id });
        else if (state == "Inbound")
            _transactions.Add(new FrozenStorageTransaction
            {
                FarmingAreaId = AreaA,
                StorageLocation = "Tủ B · B1; Tủ A · A1",
                Status = FrozenStorageTransactionStatus.Rejected
            });
        else
        {
            var item = AddCrab(_lotA, true, "Tủ A · A1");
            item.FrozenBinId = bin.Id;
            item.StockState = state;
        }

        var path = $"/api/frozen-cabinets/{cabinet.Id}";
        foreach (var target in new[] { path, $"{path}/bins/{bin.Id}" })
        {
            using var result = await _api.SendAsync(AppRoles.FarmAdministrator, AdminA, HttpMethod.Delete,
                $"{target}?farmingAreaId={AreaA}");
            Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
        }
        Assert.Equal(2, _bins.Count);
        Assert.Single(_cabinets);
    }
    [Theory]
    [InlineData("Available", true)]
    [InlineData("PendingInbound", true)]
    [InlineData("Dispatched", false)]
    public async Task Creating_lot_warns_owner_only_when_no_compatible_empty_bin(string state, bool shouldWarn)
    {
        var cabinet = new FrozenCabinet { FarmingAreaId = AreaA, Name = "Tủ A" };
        _cabinets.Add(cabinet);
        var bin = new FrozenBin { CabinetId = cabinet.Id, Name = "A1", Grade = "XL", Capacity = 10 };
        _bins.Add(bin);
        var item = AddCrab(_lotA, true, "Tủ A");
        item.FrozenBinId = bin.Id;
        item.Grade = "XL";
        item.StockState = state;

        var created = await PostAsync(AppRoles.FarmManager, ManagerA, "/api/frozen-lots",
            new { farmingAreaId = AreaA });
        Assert.Equal(HttpStatusCode.Created, created.Status);
        using var response = System.Text.Json.JsonDocument.Parse(created.Body);
        var data = response.RootElement.GetProperty("data");
        var warnings = _dispatchNotifications.Where(x => x.TypeCode == "frozen_bin_capacity_warning").ToArray();
        if (shouldWarn)
        {
            Assert.Contains("hết ngăn trống", data.GetProperty("capacityWarning").GetString());
            var notification = Assert.Single(warnings);
            Assert.Equal(AdminA, notification.UserId);
            Assert.Equal(AreaA, notification.TargetAreaId);
            Assert.Equal(data.GetProperty("id").GetGuid(), notification.TargetId);
        }
        else
        {
            Assert.Empty(warnings);
        }
        Assert.Equal(state, item.StockState);
    }

    [Fact]
    public async Task Creating_lot_without_cabinets_succeeds_and_notifies_farm_admin()
    {
        var created = await PostAsync(AppRoles.FarmManager, ManagerA, "/api/frozen-lots",
            new { farmingAreaId = AreaA });
        Assert.Equal(HttpStatusCode.Created, created.Status);
        using var response = System.Text.Json.JsonDocument.Parse(created.Body);
        Assert.Contains("chưa cấu hình tủ/ngăn", response.RootElement.GetProperty("data")
            .GetProperty("capacityWarning").GetString());
        var notice = Assert.Single(_dispatchNotifications);
        Assert.Equal(AdminA, notice.UserId);
        Assert.Equal(AreaA, notice.TargetAreaId);
        Assert.Equal("frozen_bin_capacity_warning", notice.TypeCode);
    }

    [Fact]
    public async Task Cabinet_and_bin_configuration_requires_farm_admin()
    {
        var endpoint = $"/api/frozen-cabinets?farmingAreaId={AreaA}";
        var cabinet = new { name = "Tủ A", priority = 1 };
        Assert.Equal(HttpStatusCode.Forbidden,
            (await PostAsync(AppRoles.FarmManager, ManagerA, endpoint, cabinet)).Status);
        Assert.Equal(HttpStatusCode.OK,
            (await PostAsync(AppRoles.FarmAdministrator, AdminA, endpoint, cabinet)).Status);
        var id = Assert.Single(_cabinets).Id;
        Assert.Equal(HttpStatusCode.OK,
            (await PostAsync(AppRoles.FarmAdministrator, AdminA, $"/api/frozen-cabinets/{id}/bins?farmingAreaId={AreaA}",
                new { name = "A1", grade = "XL", capacity = 10, priority = 1 })).Status);
        Assert.Equal(("", 10), (Assert.Single(_bins).Grade, _bins[0].Capacity));
    }

    [Fact]
    public async Task Admin_generates_dynamic_bins_and_reuses_empty_bin_after_dispatch()
    {
        var url = $"/api/frozen-cabinets?farmingAreaId={AreaA}";
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(AppRoles.FarmAdministrator, AdminA, url,
            new { name = "Tủ test", priority = 1, binCount = 2, binCapacity = 0 })).Status);
        Assert.Empty(_cabinets);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(AppRoles.FarmAdministrator, AdminA, url,
            new { name = "Tủ test", priority = 1, binCount = 2, binCapacity = 2 })).Status);
        Assert.Equal(new[] { "Ngăn 01", "Ngăn 02" }, _bins.Select(x => x.Name));
        Assert.All(_bins, b => Assert.Equal(2, b.Capacity));
        _lotA.IsOpenForInbound = true;
        var old = AddStock(_lotA, true, "Ngăn 01");
        old.Grade = "XL";
        old.FrozenBinId = _bins[0].Id;
        var voucher = new HarvestVoucher { FarmingAreaId = AreaA, Status = HarvestStatus.Completed };
        _vouchers.Add(voucher);
        var items = Enumerable.Range(0, 2).Select(_ => AddCrab(_lotA, true, null, voucher.Id)).ToArray();
        foreach (var item in items) item.Grade = "XL";
        var prepare = new { harvestVoucherId = voucher.Id, frozenLotId = LotA, preparePlacement = true };
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(AppRoles.FarmStaff, StaffA, ConfirmInboundUrl, prepare)).Status);
        Assert.Single(items, x => x.FrozenBinId == _bins[0].Id);
        Assert.Single(items, x => x.FrozenBinId == _bins[1].Id);

        // Ngăn còn chỗ nhưng khác loại, size thì không được trộn.
        var next = new HarvestVoucher { FarmingAreaId = AreaA, Status = HarvestStatus.Completed };
        _vouchers.Add(next);
        var meat = AddCrab(_lotA, false, null, next.Id);
        meat.Grade = "M";
        var retry = new { harvestVoucherId = next.Id, frozenLotId = LotA, preparePlacement = true };
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(AppRoles.FarmStaff, StaffA, ConfirmInboundUrl, retry)).Status);
        Assert.Null(meat.FrozenBinId);
        old.StockState = "Dispatched";
        items.Single(x => x.FrozenBinId == _bins[0].Id).StockState = "Dispatched";
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(AppRoles.FarmStaff, StaffA, ConfirmInboundUrl, retry)).Status);
        Assert.Equal(_bins[0].Id, meat.FrozenBinId);
        Assert.Equal(_bins[0].Id, old.FrozenBinId);
    }

    private bool _hasHarvestTransaction;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Managed_inbound_fills_matching_bin_and_keeps_types_and_grades_separate(bool inTransaction)
    {
        var method = typeof(CrabSenseBE.Api.Controllers.FrozenStorageController)
            .GetMethod("ConfirmHarvestVoucherInbound")!;
        Assert.True(Assert.Single(method.GetCustomAttributes(
            typeof(CrabSenseBE.Api.Controllers.HarvestMutationAttribute), false)
            .Cast<CrabSenseBE.Api.Controllers.HarvestMutationAttribute>()).Serializable);
        _hasHarvestTransaction = inTransaction;
        _lotA.IsOpenForInbound = true;
        var cabinet = new FrozenCabinet { FarmingAreaId = AreaA, Name = "Tủ A" };
        _cabinets.Add(cabinet);
        _bins.AddRange([
            new() { CabinetId = cabinet.Id, Name = "A1", Grade = "XL", Capacity = 1, Priority = 1 },
            new() { CabinetId = cabinet.Id, Name = "A2", Grade = "XL", Capacity = 1, Priority = 2 },
            new() { CabinetId = cabinet.Id, Name = "A3", Grade = "XL", Capacity = 2, Priority = 3 },
            new() { CabinetId = cabinet.Id, Name = "A4", Grade = "L", Capacity = 1, Priority = 4 }
        ]);
        var voucher = new HarvestVoucher { FarmingAreaId = AreaA, Status = HarvestStatus.Completed };
        _vouchers.Add(voucher);
        var soft = new[] { AddCrab(_lotA, true, null, voucher.Id), AddCrab(_lotA, true, null, voucher.Id) };
        var meat = AddCrab(_lotA, false, null, voucher.Id);
        var small = AddCrab(_lotA, true, null, voucher.Id);
        foreach (var item in soft.Append(meat)) item.Grade = "XL";
        small.Grade = "L";
        var send = new { harvestVoucherId = voucher.Id, frozenLotId = LotA };
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(AppRoles.FarmStaff, StaffA, ConfirmInboundUrl, send)).Status);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(AppRoles.FarmStaff, StaffA, ConfirmInboundUrl,
            new { harvestVoucherId = voucher.Id, frozenLotId = LotA, preparePlacement = true })).Status);
        Assert.Equal(3, _items.Select(x => x.FrozenBinId).Distinct().Count());
        Assert.Equal(_bins[0].Id, small.FrozenBinId);
        Assert.Equal(_bins[1].Id, meat.FrozenBinId);
        Assert.All(soft, crab => Assert.Equal(_bins[2].Id, crab.FrozenBinId));
        Assert.Empty(_transactions);
        Assert.Equal(0, _lotA.Quantity);

        Assert.Equal(HttpStatusCode.OK, (await PostAsync(AppRoles.FarmStaff, StaffA, ConfirmInboundUrl, send)).Status);
        var receipt = Assert.Single(_transactions);
        _hasHarvestTransaction = false;
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(AppRoles.FarmManager, ManagerA,
            $"/api/frozen-storage-transactions/{receipt.Id}/approve", new { })).Status);
        Assert.Equal(4, _lotA.Quantity);
        Assert.All(_items, item =>
        {
            Assert.NotNull(item.FrozenBinId);
            Assert.NotNull(item.StockedAt);
            Assert.Equal("Available", item.StockState);
        });
    }

    [Fact]
    public async Task Different_lot_skips_partially_occupied_bin_and_uses_next_cabinet()
    {
        _lotA.IsOpenForInbound = true;
        var first = new FrozenCabinet { FarmingAreaId = AreaA, Priority = 1 };
        var second = new FrozenCabinet { FarmingAreaId = AreaA, Priority = 2 };
        _cabinets.AddRange([second, first]);
        var busy = new FrozenBin { CabinetId = first.Id, Capacity = 10 };
        var empty = new FrozenBin { CabinetId = second.Id, Capacity = 1, Grade = "XS" };
        _bins.AddRange([busy, empty]);
        var existing = AddStock(_lotA, true, "Ngăn cũ");
        existing.Grade = "XL";
        existing.FrozenBinId = busy.Id;
        existing.FrozenLotId = Guid.NewGuid();
        var voucher = new HarvestVoucher { FarmingAreaId = AreaA, Status = HarvestStatus.Completed };
        _vouchers.Add(voucher);
        var crab = AddCrab(_lotA, true, null, voucher.Id);
        crab.Grade = "XL";
        var request = new { harvestVoucherId = voucher.Id, frozenLotId = LotA, preparePlacement = true };
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(AppRoles.FarmStaff, StaffA, ConfirmInboundUrl, request)).Status);
        Assert.Equal(empty.Id, crab.FrozenBinId);
        Assert.Equal(busy.Id, existing.FrozenBinId);
    }

    [Fact]
    public async Task Multi_type_dispatch_holds_quantity_then_accepts_any_matching_barcode_in_each_bin()
    {
        var cabinet = new FrozenCabinet { FarmingAreaId = AreaA, Name = "Tủ A" };
        _cabinets.Add(cabinet);
        var binA = new FrozenBin { CabinetId = cabinet.Id, Name = "A1", Grade = "XL", Capacity = 2 };
        var binB = new FrozenBin { CabinetId = cabinet.Id, Name = "A2", Grade = "", Capacity = 1 };
        _bins.AddRange([binA, binB]);
        var first = AddStock(_lotA, true, "A1");
        var later = AddStock(_lotA, true, "A1");
        later.HarvestDate = first.HarvestDate.AddHours(1);
        first.Grade = later.Grade = "XL";
        first.FrozenBinId = later.FrozenBinId = binA.Id;
        var hard = AddStock(_lotA, false, "A2");
        hard.Grade = "L";
        hard.FrozenBinId = binB.Id;

        var assigned = await PostAsync(AppRoles.FarmManager, ManagerA, DispatchUrl, new
        {
            farmingAreaId = AreaA, staffId = StaffA,
            lines = new[] {
                new { frozenLotId = LotA, binId = binA.Id, isSoftshell = true, grade = "XL", quantity = 1 },
                new { frozenLotId = LotA, binId = binB.Id, isSoftshell = false, grade = "L", quantity = 1 }
            }
        });
        Assert.Equal(HttpStatusCode.OK, assigned.Status);
        Assert.All(_items, item => Assert.Null(item.OutboundTransactionId));
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(AppRoles.FarmManager, ManagerA, DispatchUrl, new
        {
            farmingAreaId = AreaA, staffId = StaffA,
            lines = new[] { new { frozenLotId = LotA, binId = binA.Id, isSoftshell = true, grade = "XL", quantity = 2 } }
        })).Status);
        var a = _transactions.Single(x => x.DispatchBinId == binA.Id);
        var b = _transactions.Single(x => x.DispatchBinId == binB.Id);
        var path = $"{DispatchUrl}/{a.DispatchRequestId}";
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(AppRoles.FarmStaff, StaffA,
            $"{path}/scan", new { transactionId = a.Id, barcode = hard.BarcodeValue })).Status);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(AppRoles.FarmStaff, StaffA,
            $"{path}/scan", new { transactionId = a.Id, barcode = later.BarcodeValue })).Status);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(AppRoles.FarmStaff, StaffA,
            $"{path}/scan", new { transactionId = b.Id, barcode = hard.BarcodeValue })).Status);
        Assert.Equal(3, _lotA.Quantity);

        Assert.Equal(HttpStatusCode.OK, (await PostAsync(AppRoles.FarmStaff, StaffA, $"{path}/confirm", new
        {
            lines = new[] {
                new { transactionId = a.Id, groupChecked = false, barcodes = new[] { later.BarcodeValue } },
                new { transactionId = b.Id, groupChecked = false, barcodes = new[] { hard.BarcodeValue } }
            }
        })).Status);
        Assert.Equal((1, 0.2m), (_lotA.Quantity, _lotA.WeightKg));
        Assert.Equal("Available", first.StockState);
        Assert.Equal("Dispatched", later.StockState);
        Assert.Equal("Dispatched", hard.StockState);
    }
}
