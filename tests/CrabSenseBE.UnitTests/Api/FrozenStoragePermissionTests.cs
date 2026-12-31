using System.Text;
using System.Text.Json;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.DTOs.FrozenStorage;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using System.Linq.Expressions;

namespace CrabSenseBE.UnitTests.Api;

public sealed partial class FrozenStoragePermissionTests : IAsyncLifetime
{
    private readonly Mock<INotificationService> _notificationService = new();
    private static readonly Guid AreaA = Guid.Parse("99999999-0000-0000-0000-00000000000a");
    private static readonly Guid AreaB = Guid.Parse("99999999-0000-0000-0000-00000000000b");
    private static readonly Guid LotA = Guid.Parse("99999999-0000-0000-0000-0000000000a1");
    private static readonly Guid LotB = Guid.Parse("99999999-0000-0000-0000-0000000000b1");
    private static readonly Guid ManagerA = Guid.Parse("99999999-0000-0000-0000-0000000000f1");
    private static readonly Guid StaffA = Guid.Parse("99999999-0000-0000-0000-0000000000f2");
    private static readonly Guid SystemId = Guid.Parse("99999999-0000-0000-0000-0000000000f3");
    private static readonly Guid AdminA = Guid.Parse("99999999-0000-0000-0000-0000000000f4");

    private readonly List<FrozenStorageTransaction> _transactions = new();
    private readonly List<FrozenInventoryAdjustment> _adjustments = new();
    private readonly List<FrozenCrabItem> _items = new();
    private readonly List<HarvestVoucher> _vouchers = new();
    private readonly List<FrozenInventoryOpeningBalance> _openingBalances = new();
    [Fact]
    public async Task Inbound_requires_location_and_keeps_it_on_the_transaction()
    {
        _lotA.IsOpenForInbound = true;
        _lotA.CapacityKg = 0.1m;
        var failures = new List<string>();
        const string url = "/api/frozen-storage-transactions";
        string Body(string? location) => JsonSerializer.Serialize(new
        {
            frozenLotId = LotA,
            type = "Inbound",
            requestedQuantity = 1,
            requestedWeightKg = 1m,
            storageLocation = location
        });

        await Expect(failures, "Thiếu vị trí lưu kho", 400, AppRoles.FarmStaff, StaffA,
            HttpMethod.Post, url, Body(" "));
        await Expect(failures, "Lưu vị trí", 200, AppRoles.FarmStaff, StaffA,
            HttpMethod.Post, url, Body("  Tủ A - Ngăn 1  "));

        Assert.Empty(failures);
        Assert.Equal("Tủ A - Ngăn 1", Assert.Single(_transactions).StorageLocation);
    }

    private FrozenLot _lotA = null!;
    private int _saves;
    private Exception? _saveFailure;
    private PermissionApiFactory _api = null!;

    public Task InitializeAsync()
    {

        var manager = new AppUser
        {
            Id = ManagerA,
            Role = UserRole.FarmManager,
            Username = "fm-a",
            IsActive = true,
            OwningFarmAdministratorId = AdminA
        };

        var staff = new AppUser
        {
            Id = StaffA,
            Role = UserRole.FarmStaff,
            Username = "fs-a",
            IsActive = true,
            OwningFarmAdministratorId = AdminA
        };

        var admin = new AppUser
        {
            Id = AdminA,
            Role = UserRole.FarmAdministrator,
            Username = "fa-a",
            IsActive = true
        };

        var users = new Dictionary<Guid, AppUser>
        {
            [ManagerA] = manager,
            [StaffA] = staff,
            [AdminA] = admin,
            [OtherStaffA] = new()
            {
                Id = OtherStaffA, Username = "fs-other-a", Role = UserRole.FarmStaff,
                IsActive = true, OwningFarmAdministratorId = AdminA
            },
            [UnassignedStaff] = new()
            {
                Id = UnassignedStaff, Username = "fs-unassigned", Role = UserRole.FarmStaff,
                IsActive = true, OwningFarmAdministratorId = AdminA
            }
        };
        var areaA = new FarmingArea
        {
            Id = AreaA,
            Code = "AREA-A",
            Name = "Khu A",
            Administrators = { admin }
        };
        var areaB = new FarmingArea { Id = AreaB, Code = "AREA-B", Name = "Khu B" };
        _lotA = new FrozenLot
        {
            Id = LotA,
            LotCode = "FZ-A",
            FarmingAreaId = AreaA,
            FrozenDate = DateTime.UtcNow,
            ExpiryDate = DateTime.UtcNow.AddMonths(6)
        };
        var lotB = _otherLot = new FrozenLot
        {
            Id = LotB,
            LotCode = "FZ-B",
            FarmingAreaId = AreaB,
            FrozenDate = DateTime.UtcNow,
            ExpiryDate = DateTime.UtcNow.AddMonths(6)
        };

        var userRepo = new Mock<IRepository<AppUser>>();
        userRepo.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => users.GetValueOrDefault(id));

        var managerAssignmentRows =
            new List<FarmManagerAssignment>
            {
        new()
        {
            Id = Guid.NewGuid(),
            ManagerUserId = ManagerA,
            FarmingAreaId = AreaA,
            AssignedByUserId = AdminA
        }
            };

        var managers =
            new Mock<IRepository<FarmManagerAssignment>>();

        managers.Setup(r => r.FindAsync(
                It.IsAny<Expression<Func<FarmManagerAssignment, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((
                Expression<Func<FarmManagerAssignment, bool>> predicate,
                CancellationToken _) =>
                managerAssignmentRows
                    .Where(predicate.Compile())
                    .ToList());

        managers.Setup(r => r.AnyAsync(
                It.IsAny<Expression<Func<FarmManagerAssignment, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((
                Expression<Func<FarmManagerAssignment, bool>> predicate,
                CancellationToken _) =>
                managerAssignmentRows.Any(predicate.Compile()));

        managers.Setup(r => r.FirstOrDefaultAsync(
                It.IsAny<Expression<Func<FarmManagerAssignment, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((
                Expression<Func<FarmManagerAssignment, bool>> predicate,
                CancellationToken _) =>
                managerAssignmentRows.FirstOrDefault(predicate.Compile()));

        managers.Setup(r => r.Query())
            .Returns(() => managerAssignmentRows.AsQueryable());


        var staffAssignmentRows =
            new List<FarmStaffAssignment>
            {
        new()
        {
            Id = Guid.NewGuid(),
            StaffUserId = StaffA,
            ManagerUserId = ManagerA,
            FarmingAreaId = AreaA,
            AssignedByUserId = AdminA
        },
        new()
        {
            StaffUserId = OtherStaffA,
            ManagerUserId = ManagerA,
            FarmingAreaId = AreaA,
            AssignedByUserId = AdminA
        }
            };

        var staffAssignments =
            new Mock<IRepository<FarmStaffAssignment>>();

        staffAssignments.Setup(r => r.FindAsync(
                It.IsAny<Expression<Func<FarmStaffAssignment, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((
                Expression<Func<FarmStaffAssignment, bool>> predicate,
                CancellationToken _) =>
                staffAssignmentRows
                    .Where(predicate.Compile())
                    .ToList());

        staffAssignments.Setup(r => r.FirstOrDefaultAsync(
                It.IsAny<Expression<Func<FarmStaffAssignment, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((
                Expression<Func<FarmStaffAssignment, bool>> predicate,
                CancellationToken _) =>
                staffAssignmentRows.FirstOrDefault(predicate.Compile()));

        staffAssignments.Setup(r => r.AnyAsync(
                It.IsAny<Expression<Func<FarmStaffAssignment, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((
                Expression<Func<FarmStaffAssignment, bool>> predicate,
                CancellationToken _) =>
                staffAssignmentRows.Any(predicate.Compile()));

        staffAssignments.Setup(r => r.Query())
            .Returns(() => staffAssignmentRows.AsQueryable());


        var transactionRepo = Repo(_transactions, item => item.Id);
        transactionRepo.Setup(r => r.AddAsync(
                It.IsAny<FrozenStorageTransaction>(), It.IsAny<CancellationToken>()))
            .Callback<FrozenStorageTransaction, CancellationToken>((item, _) => _transactions.Add(item))
            .Returns(Task.CompletedTask);
        transactionRepo.Setup(r => r.Update(It.IsAny<FrozenStorageTransaction>()));
        transactionRepo.Setup(r => r.AnyAsync(
                It.IsAny<Expression<Func<FrozenStorageTransaction, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Expression<Func<FrozenStorageTransaction, bool>> predicate, CancellationToken _) =>
                _transactions.Any(predicate.Compile()));
        transactionRepo.Setup(r => r.FindAsync(
                It.IsAny<Expression<Func<FrozenStorageTransaction, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Expression<Func<FrozenStorageTransaction, bool>> predicate, CancellationToken _) =>
                _transactions.Where(predicate.Compile()).ToList());

        var adjustmentRepo = Repo(_adjustments, item => item.Id);
        adjustmentRepo.Setup(r => r.AddAsync(
                It.IsAny<FrozenInventoryAdjustment>(), It.IsAny<CancellationToken>()))
            .Callback<FrozenInventoryAdjustment, CancellationToken>((item, _) => _adjustments.Add(item))
            .Returns(Task.CompletedTask);
        adjustmentRepo.Setup(r => r.AnyAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<FrozenInventoryAdjustment, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((
                System.Linq.Expressions.Expression<Func<FrozenInventoryAdjustment, bool>> predicate,
                CancellationToken _) => _adjustments.Any(predicate.Compile()));
        adjustmentRepo.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<FrozenInventoryAdjustment, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((
                System.Linq.Expressions.Expression<Func<FrozenInventoryAdjustment, bool>> predicate,
                CancellationToken _) => _adjustments.Where(predicate.Compile()).ToList());
        var openingRepo = Repo(_openingBalances, item => item.Id);
        openingRepo.Setup(r => r.Update(It.IsAny<FrozenInventoryOpeningBalance>()));
        _openingBalances.Add(new FrozenInventoryOpeningBalance
        {
            Id = Guid.NewGuid(),
            FrozenLotId = LotA,
            FarmingAreaId = AreaA,
            OpeningQuantity = 0,
            OpeningWeightKg = 0,
            OpeningDate = DateTime.UtcNow,
            Source = "LegacyFrozenLotReconciliation",
            VerificationStatus = FrozenOpeningBalanceVerificationStatus.PendingReview
        });

        var uow = new Mock<IUnitOfWork>();
        uow.SetupGet(x => x.HasSerializableTransaction).Returns(() => _hasHarvestTransaction);
        uow.SetupSerializableExecution<ApiResponse<Guid>>();
        uow.SetupSerializableExecution<ApiResponse>();
        uow.Setup(x => x.ExecuteSerializableAsync(
            It.IsAny<Func<CancellationToken, Task<ApiResponse<FrozenStorageTransactionDto>>>>(),
            It.IsAny<CancellationToken>())).Returns(
                (Func<CancellationToken, Task<ApiResponse<FrozenStorageTransactionDto>>> action, CancellationToken ct) =>
                    _hasHarvestTransaction ? throw new InvalidOperationException("Giao dịch lồng nhau") : action(ct));
        uow.Setup(x => x.FrozenCabinets).Returns(CabinetRepository(_cabinets, x => x.Id).Object);
        uow.Setup(x => x.FrozenBins).Returns(CabinetRepository(_bins, x => x.Id).Object);
        uow.Setup(x => x.Users).Returns(userRepo.Object);
        uow.Setup(x => x.FarmManagerAssignments).Returns(managers.Object);
        uow.Setup(x => x.FarmStaffAssignments).Returns(staffAssignments.Object);
        var areaRepo = Repo(new List<FarmingArea> { areaA, areaB }, item => item.Id);
        areaRepo.Setup(repo => repo.Query())
            .Returns(() => new[] { areaA, areaB }.AsQueryable());
        uow.Setup(x => x.FarmingAreas).Returns(areaRepo.Object);
        var lotRepo = Repo(new List<FrozenLot> { _lotA, lotB }, item => item.Id);
        lotRepo.Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<FrozenLot, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<FrozenLot, bool>> predicate, CancellationToken _) =>
                new[] { _lotA, lotB }.Where(predicate.Compile()).ToList());
        uow.Setup(x => x.FrozenLots).Returns(lotRepo.Object);
        var voucherRepo = Repo(_vouchers, item => item.Id);
        voucherRepo.Setup(r => r.FindAsync(It.IsAny<Expression<Func<HarvestVoucher, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((Expression<Func<HarvestVoucher, bool>> predicate, CancellationToken _) =>
                _vouchers.Where(predicate.Compile()).ToList());
        uow.Setup(x => x.HarvestVouchers).Returns(voucherRepo.Object);
        uow.Setup(x => x.FrozenStorageTransactions).Returns(transactionRepo.Object);
        var itemRepo = Repo(_items, item => item.Id);
        itemRepo.Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<FrozenCrabItem, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<FrozenCrabItem, bool>> predicate, CancellationToken _) => _items.Where(predicate.Compile()).ToList());
        uow.Setup(x => x.FrozenCrabItems).Returns(itemRepo.Object);
        var harvestLineRepo = new Mock<IRepository<HarvestLine>>();
        harvestLineRepo.Setup(r => r.FindAsync(
                It.IsAny<Expression<Func<HarvestLine, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Expression<Func<HarvestLine, bool>> predicate, CancellationToken _) =>
                _harvestLines.Where(predicate.Compile()).ToArray());
        uow.Setup(x => x.HarvestLines).Returns(harvestLineRepo.Object);
        var notificationRepo = new Mock<IRepository<Notification>>();
        notificationRepo.Setup(r => r.AddAsync(It.IsAny<Notification>(), It.IsAny<CancellationToken>()))
            .Callback<Notification, CancellationToken>((notification, _) => _dispatchNotifications.Add(notification))
            .Returns(Task.CompletedTask);
        uow.Setup(x => x.Notifications).Returns(notificationRepo.Object);
        uow.Setup(x => x.FrozenInventoryAdjustments).Returns(adjustmentRepo.Object);
        uow.Setup(x => x.FrozenInventoryOpeningBalances).Returns(openingRepo.Object);
        uow.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns((CancellationToken _) =>
            {
                _saves++;
                if (_saveFailure is not null)
                    throw _saveFailure;
                return Task.FromResult(1);
            });

        _api = PermissionApiFactory.Create(services =>
{
    services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase("FrozenPermission"));
    services.AddSingleton(uow.Object);
    services.AddSingleton(_notificationService.Object);
    services.AddScoped<IFrozenStorageService, FrozenStorageService>();
});
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task Create_frozen_lot_requires_manager_assigned_to_requested_area()
    {
        var failures = new List<string>();
        var areaAJson = $$"""{"farmingAreaId":"{{AreaA}}","storageLocation":"Kho thử nghiệm"}""";
        var areaBJson = $$"""{"farmingAreaId":"{{AreaB}}"}""";

        await Expect(failures, "Manager outside assigned area", 403, AppRoles.FarmManager,
            ManagerA, HttpMethod.Post, "/api/frozen-lots", areaBJson);
        await Expect(failures, "Staff in assigned area", 403, AppRoles.FarmStaff,
            StaffA, HttpMethod.Post, "/api/frozen-lots", areaAJson);
        await Expect(failures, "Administrator in assigned area", 403, AppRoles.FarmAdministrator,
            AdminA, HttpMethod.Post, "/api/frozen-lots", areaAJson);
        Assert.Equal(0, _saves);

        await Expect(failures, "Manager in assigned area", 201, AppRoles.FarmManager,
            ManagerA, HttpMethod.Post, "/api/frozen-lots", areaAJson);

        Assert.Empty(failures);
        Assert.Equal(1, _saves);
    }

    [Fact]
    public async Task Linked_inbound_cannot_exceed_confirmed_harvest_even_after_outbound()
    {
        var voucher = new HarvestVoucher
        {
            Id = Guid.NewGuid(),
            FarmingAreaId = AreaA,
            Status = HarvestStatus.Completed,
            TotalQuantity = 3,
            TotalWeightKg = 0.6m
        };
        _vouchers.Add(voucher);
        _lotA.HarvestVoucherId = voucher.Id;
        _lotA.Quantity = 1; _lotA.WeightKg = 0.2m;
        _adjustments.Add(new FrozenInventoryAdjustment { FrozenLotId = LotA, QuantityDelta = -2, WeightDeltaKg = -0.4m });
        var transaction = ApprovedTransaction(FrozenStorageTransactionType.Inbound, 1, 0.2m);
        _transactions.Add(transaction); // persist approved fixture before API lookup
        using var response = await _api.SendAsync(AppRoles.FarmStaff, StaffA, HttpMethod.Post,
            $"/api/frozen-storage-transactions/{transaction.Id}/execute",
            new StringContent("{\"actualQuantity\":1,\"actualWeightKg\":0.2}", Encoding.UTF8, "application/json"));
        Assert.Equal(409, (int)response.StatusCode);
        Assert.Equal(1, _lotA.Quantity);
        Assert.Equal(0.2m, _lotA.WeightKg);
        Assert.Equal(FrozenStorageTransactionStatus.Approved, transaction.Status);
        Assert.Equal((uint)0, voucher.ConcurrencyVersion);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Inbound_history_only_matches_legacy_crabs_when_inventory_time_is_unambiguous(bool overlaps)
    {
        var performedAt = new DateTime(2026, 12, 19, 7, 30, 0, DateTimeKind.Utc);
        var transaction = new FrozenStorageTransaction
        {
            FrozenLotId = LotA, FarmingAreaId = AreaA, Type = FrozenStorageTransactionType.Inbound,
            Status = FrozenStorageTransactionStatus.Completed, PerformedAt = performedAt
        };
        _transactions.Add(transaction);
        _adjustments.Add(new FrozenInventoryAdjustment
        {
            FrozenLotId = LotA, FarmingAreaId = AreaA, FrozenStorageTransactionId = transaction.Id,
            QuantityDelta = 1, WeightDeltaKg = 0.123m
        });
        if (overlaps)
        {
            var other = new FrozenStorageTransaction
            {
                FrozenLotId = LotA, FarmingAreaId = AreaA, Type = FrozenStorageTransactionType.Inbound,
                Status = FrozenStorageTransactionStatus.Completed, PerformedAt = performedAt.AddSeconds(3)
            };
            _transactions.Add(other);
            _adjustments.Add(new FrozenInventoryAdjustment
            {
                FrozenLotId = LotA, FarmingAreaId = AreaA, FrozenStorageTransactionId = other.Id,
                QuantityDelta = 1, WeightDeltaKg = 0.123m
            });
        }
        _items.AddRange([
            new FrozenCrabItem { FrozenLotId = LotA, CrabCode = "CRAB-LEGACY-MATCH",
                FrozenDate = performedAt.AddMilliseconds(150), StockState = "Dispatched", WeightGram = 123 },
            new FrozenCrabItem { FrozenLotId = LotA, CrabCode = "CRAB-OLDER",
                FrozenDate = performedAt.AddDays(-1), StockState = "Available", WeightGram = 123 }
        ]);

        using var response = await _api.SendAsync(AppRoles.FarmManager, ManagerA, HttpMethod.Get,
            $"/api/frozen-inventory-adjustments?frozenLotId={LotA}");
        Assert.Equal(200, (int)response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        Assert.Equal(!overlaps, json.Contains("CRAB-LEGACY-MATCH", StringComparison.Ordinal));
        Assert.DoesNotContain("CRAB-OLDER", json);
    }

    [Theory]
    [InlineData(1, 200)]
    [InlineData(2, 500)]
    public async Task Outbound_rejects_partial_dispatch_even_with_reason(
        int approvedQuantity, int approvedWeightGrams)
    {
        _lotA.Quantity = 2;
        _lotA.WeightKg = 0.5m;
        _lotA.Status = FrozenLotStatus.Reserved;
        var a = new FrozenCrabItem { Id = Guid.NewGuid(), FrozenLotId = LotA, WeightGram = 200, StockState = "Available" };
        var b = new FrozenCrabItem { Id = Guid.NewGuid(), FrozenLotId = LotA, WeightGram = 300, StockState = "Available" };
        _items.AddRange(new[] { a, b });
        var transaction = ApprovedTransaction(
            FrozenStorageTransactionType.Outbound, approvedQuantity, approvedWeightGrams / 1000m);
        _transactions.Add(transaction);
        var route = $"/api/frozen-storage-transactions/{transaction.Id}/execute";
        var json = JsonSerializer.Serialize(new
        {
            actualQuantity = 1,
            actualWeightKg = 0.2m,
            varianceReason = "Hàng lỗi khi kiểm đếm",
            frozenCrabItemIds = new[] { a.Id }
        });
        using var response = await _api.SendAsync(AppRoles.FarmStaff, StaffA, HttpMethod.Post, route,
            new StringContent(json, Encoding.UTF8, "application/json"));

        Assert.Equal(409, (int)response.StatusCode);
        Assert.Equal(FrozenStorageTransactionStatus.Approved, transaction.Status);
        Assert.Null(transaction.PerformedAt);
        Assert.Equal(FrozenLotStatus.Reserved, _lotA.Status);
        Assert.Equal(2, _lotA.Quantity);
        Assert.Equal(0.5m, _lotA.WeightKg);
        Assert.All(_items, item =>
        {
            Assert.Equal("Available", item.StockState);
            Assert.Null(item.OutboundTransactionId);
            Assert.Null(item.DispatchedAt);
        });
        Assert.Empty(_adjustments);
    }

    [Fact]
    public async Task Outbound_requires_all_barcodes_and_prevents_replay()
    {
        _lotA.Quantity = 2;
        _lotA.WeightKg = 0.5m;
        _lotA.Status = FrozenLotStatus.Reserved;
        var a = new FrozenCrabItem { Id = Guid.NewGuid(), FrozenLotId = LotA, WeightGram = 200, StockState = "Available" };
        var b = new FrozenCrabItem { Id = Guid.NewGuid(), FrozenLotId = LotA, WeightGram = 300, StockState = "Available" };
        _items.AddRange(new[] { a, b });
        var transaction = ApprovedTransaction(FrozenStorageTransactionType.Outbound, 2, 0.5m);
        _transactions.Add(transaction); // persist approved fixture before API lookup
        var route = $"/api/frozen-storage-transactions/{transaction.Id}/execute";
        using (var missing = await _api.SendAsync(AppRoles.FarmStaff, StaffA, HttpMethod.Post, route,
            new StringContent("{\"actualQuantity\":2,\"actualWeightKg\":0.5}", Encoding.UTF8, "application/json")))
            Assert.Equal(400, (int)missing.StatusCode);
        Assert.Equal(2, _lotA.Quantity);
        var partial = System.Text.Json.JsonSerializer.Serialize(new { actualQuantity = 1, actualWeightKg = 0.2m, varianceReason = "partial", frozenCrabItemIds = new[] { a.Id } });
        using (var denied = await _api.SendAsync(AppRoles.FarmStaff, StaffA, HttpMethod.Post, route,
            new StringContent(partial, Encoding.UTF8, "application/json")))
            Assert.Equal(409, (int)denied.StatusCode);
        Assert.Empty(_adjustments);
        Assert.Equal("Available", a.StockState);
        var json = System.Text.Json.JsonSerializer.Serialize(new { actualQuantity = 2, actualWeightKg = 0.5m, frozenCrabItemIds = new[] { a.Id, b.Id } });
        using (var executed = await _api.SendAsync(AppRoles.FarmStaff, StaffA, HttpMethod.Post, route,
            new StringContent(json, Encoding.UTF8, "application/json")))
            Assert.Equal(200, (int)executed.StatusCode);
        Assert.Equal("Dispatched", a.StockState);
        Assert.Equal(transaction.Id, a.OutboundTransactionId);
        Assert.NotNull(a.DispatchedAt);
        Assert.Equal("Dispatched", b.StockState);
        Assert.Equal(0, _lotA.Quantity);
        Assert.Equal(0m, _lotA.WeightKg);
        using (var replay = await _api.SendAsync(AppRoles.FarmStaff, StaffA, HttpMethod.Post, route,
            new StringContent(json, Encoding.UTF8, "application/json")))
            Assert.Equal(409, (int)replay.StatusCode);
        Assert.Single(_adjustments);
    }

    [Fact]
    public async Task Outbound_lifecycle_requires_staff_create_manager_approval_and_staff_execution()
    {
        _lotA.Status = FrozenLotStatus.Available;
        _lotA.Quantity = 2;
        _lotA.WeightKg = 0.5m;
        var a = new FrozenCrabItem
        {
            Id = Guid.NewGuid(),
            FrozenLotId = LotA,
            BarcodeValue = "FC-A",
            CrabCode = "CRAB-OUT-A",
            WeightGram = 200,
            StockState = "Available"
        };
        var b = new FrozenCrabItem
        {
            Id = Guid.NewGuid(),
            FrozenLotId = LotA,
            BarcodeValue = "FC-B",
            CrabCode = "CRAB-OUT-B",
            WeightGram = 300,
            StockState = "Available"
        };
        _items.AddRange([a, b]);

        var createJson = System.Text.Json.JsonSerializer.Serialize(new
        {
            frozenLotId = LotA,
            type = "Outbound",
            requestedQuantity = 2,
            requestedWeightKg = 0.5m,
            notes = "Xuất kho giao hàng"
        });
        using var created = await _api.SendAsync(
            AppRoles.FarmStaff,
            StaffA,
            HttpMethod.Post,
            "/api/frozen-storage-transactions",
            new StringContent(createJson, Encoding.UTF8, "application/json"));

        Assert.Equal(200, (int)created.StatusCode);
        Assert.Single(_transactions);
        var transaction = Assert.Single(_transactions);
        Assert.EndsWith($"[Frozen item snapshot] {string.Join(",", new[] { a.Id, b.Id }.Order())}", transaction.Notes);
        Assert.Equal(FrozenStorageTransactionStatus.PendingApproval, transaction.Status);
        Assert.False(_lotA.IsOpenForInbound);
        Assert.Equal(2, _lotA.Quantity);

        using var approved = await _api.SendAsync(
            AppRoles.FarmManager,
            ManagerA,
            HttpMethod.Post,
            $"/api/frozen-storage-transactions/{transaction.Id}/approve",
            new StringContent("{}", Encoding.UTF8, "application/json"));

        Assert.Equal(200, (int)approved.StatusCode);
        Assert.Equal(FrozenStorageTransactionStatus.Approved, transaction.Status);
        Assert.Equal(FrozenLotStatus.Reserved, _lotA.Status);
        Assert.Equal(2, _lotA.Quantity);

        var executeJson = System.Text.Json.JsonSerializer.Serialize(new
        {
            actualQuantity = 2,
            actualWeightKg = 0.5m,
            frozenCrabItemIds = new[] { a.Id, b.Id }
        });
        var executePath = $"/api/frozen-storage-transactions/{transaction.Id}/execute";
        using var missingBarcodes = await _api.SendAsync(
            AppRoles.FarmStaff, StaffA, HttpMethod.Post, executePath,
            new StringContent("""{"actualQuantity":2,"actualWeightKg":0.5}""", Encoding.UTF8, "application/json"));
        Assert.Equal(400, (int)missingBarcodes.StatusCode);
        Assert.Equal(2, _lotA.Quantity);
        Assert.Empty(_adjustments);

        var originalSnapshot = transaction.Notes;
        transaction.Notes = $"[Frozen item snapshot] {Guid.NewGuid()}";
        using (var stale = await _api.SendAsync(AppRoles.FarmStaff, StaffA, HttpMethod.Post,
            $"/api/frozen-storage-transactions/{transaction.Id}/execute",
            new StringContent(executeJson, Encoding.UTF8, "application/json")))
            Assert.Equal(409, (int)stale.StatusCode);
        transaction.Notes = originalSnapshot;
        b.BarcodeValue = "FC-CHANGED";
        using var executed = await _api.SendAsync(
            AppRoles.FarmStaff,
            StaffA,
            HttpMethod.Post,
            executePath,
            new StringContent(executeJson, Encoding.UTF8, "application/json"));

        Assert.Equal(200, (int)executed.StatusCode);
        Assert.Equal(FrozenStorageTransactionStatus.Completed, transaction.Status);
        Assert.Equal(FrozenLotStatus.Shipped, _lotA.Status);
        Assert.Equal(0, _lotA.Quantity);
        Assert.Equal(0m, _lotA.WeightKg);
        Assert.All(_items, item =>
        {
            Assert.Equal("Dispatched", item.StockState);
            Assert.Equal(transaction.Id, item.OutboundTransactionId);
            Assert.NotNull(item.DispatchedAt);
        });
        using var replay = await _api.SendAsync(
            AppRoles.FarmStaff, StaffA, HttpMethod.Post, executePath,
            new StringContent(executeJson, Encoding.UTF8, "application/json"));
        Assert.Equal(409, (int)replay.StatusCode);
        Assert.Single(_adjustments);
        using var history = await _api.SendAsync(AppRoles.FarmManager, ManagerA, HttpMethod.Get,
            $"/api/frozen-inventory-adjustments?frozenLotId={LotA}");
        Assert.Equal(200, (int)history.StatusCode);
        var historyJson = await history.Content.ReadAsStringAsync();
        Assert.Contains("CRAB-OUT-A", historyJson);
        Assert.Contains("CRAB-OUT-B", historyJson);
        Assert.DoesNotContain("FC-CHANGED", historyJson);
        Assert.DoesNotContain("Frozen item snapshot", historyJson);
    }

    [Theory]
    [InlineData(FrozenStorageTransactionStatus.PendingApproval, FrozenLotStatus.Available)]
    [InlineData(FrozenStorageTransactionStatus.Approved, FrozenLotStatus.Available)]
    [InlineData(FrozenStorageTransactionStatus.Approved, FrozenLotStatus.Reserved)]
    public async Task Active_outbound_blocks_new_and_existing_inbound_transactions(
        FrozenStorageTransactionStatus outboundStatus, FrozenLotStatus lotStatus)
    {
        _lotA.Status = lotStatus;
        _lotA.Quantity = 2;
        _lotA.WeightKg = 0.4m;
        _lotA.IsOpenForInbound = false;
        var outbound = ApprovedTransaction(FrozenStorageTransactionType.Outbound, 2, 0.4m);
        outbound.Status = outboundStatus;
        _transactions.Add(outbound);
        var voucher = new HarvestVoucher { FarmingAreaId = AreaA, Status = HarvestStatus.Completed };
        _vouchers.Add(voucher);

        // Phiếu nhập cũ có thể đã tồn tại trước khi lô được khóa để xuất.
        var inbound = ApprovedTransaction(FrozenStorageTransactionType.Inbound, 1, 0.2m);
        inbound.Status = FrozenStorageTransactionStatus.PendingApproval;
        _transactions.Add(inbound);
        var voucherInbound = ApprovedTransaction(FrozenStorageTransactionType.Inbound, 1, 0.2m);
        voucherInbound.Status = FrozenStorageTransactionStatus.PendingApproval;
        voucherInbound.HarvestVoucherId = voucher.Id;
        var failures = new List<string>();
        const string root = "/api/frozen-storage-transactions";
        var create = JsonSerializer.Serialize(new
        {
            frozenLotId = LotA,
            type = "Inbound",
            requestedQuantity = 1,
            requestedWeightKg = 0.2m,
            storageLocation = "Tủ A"
        });
        var confirm = JsonSerializer.Serialize(new { frozenLotId = LotA, harvestVoucherId = voucher.Id, storageLocation = "Tủ A" });
        var reopen = JsonSerializer.Serialize(new
        {
            frozenDate = _lotA.FrozenDate,
            expiryDate = _lotA.ExpiryDate,
            quantity = _lotA.Quantity,
            weightKg = _lotA.WeightKg,
            status = _lotA.Status.ToString(),
            isOpenForInbound = true
        });

        await Expect(failures, "Chặn lập phiếu nhập thường", 409, AppRoles.FarmStaff, StaffA,
            HttpMethod.Post, root, create);
        await Expect(failures, "Chặn lập phiếu nhập từ voucher", 409, AppRoles.FarmStaff, StaffA,
            HttpMethod.Post, $"{root}/confirm-harvest-voucher", confirm);
        await Expect(failures, "Chặn mở lại lô", 409, AppRoles.FarmManager, ManagerA,
            HttpMethod.Put, $"/api/frozen-lots/{LotA}", reopen);
        _transactions.Add(voucherInbound);

        foreach (var pending in new[] { inbound, voucherInbound })
        {
            await Expect(failures, "Chặn duyệt phiếu nhập cũ", 409, AppRoles.FarmManager, ManagerA,
                HttpMethod.Post, $"{root}/{pending.Id}/approve", "{}");
            Assert.Equal(FrozenStorageTransactionStatus.PendingApproval, pending.Status);
        }

        inbound.Status = FrozenStorageTransactionStatus.Approved;
        await Expect(failures, "Chặn thực hiện phiếu nhập cũ", 409, AppRoles.FarmStaff, StaffA,
            HttpMethod.Post, $"{root}/{inbound.Id}/execute",
            "{\"actualQuantity\":1,\"actualWeightKg\":0.2}");

        Assert.Empty(failures);
        Assert.Equal(0, _saves);
        Assert.Equal(3, _transactions.Count);
        Assert.Empty(_adjustments);
        Assert.Equal(2, _lotA.Quantity);
        Assert.Equal(0.4m, _lotA.WeightKg);
        Assert.Equal(lotStatus, _lotA.Status);
        Assert.False(_lotA.IsOpenForInbound);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Rejecting_outbound_reopens_only_if_no_other_outbound_is_active(bool otherOutboundIsActive)
    {
        _lotA.Status = FrozenLotStatus.Available;
        _lotA.IsOpenForInbound = false;
        var rejected = ApprovedTransaction(FrozenStorageTransactionType.Outbound, 1, 0.2m);
        rejected.Status = FrozenStorageTransactionStatus.PendingApproval;
        _transactions.Add(rejected);
        var other = ApprovedTransaction(FrozenStorageTransactionType.Outbound, 1, 0.2m);
        other.Status = otherOutboundIsActive
            ? FrozenStorageTransactionStatus.PendingApproval
            : FrozenStorageTransactionStatus.Cancelled;
        _transactions.Add(other);

        using var response = await _api.SendAsync(
            AppRoles.FarmManager, ManagerA, HttpMethod.Post,
            $"/api/frozen-storage-transactions/{rejected.Id}/reject",
            new StringContent("{\"reason\":\"Đổi lịch giao\"}", Encoding.UTF8, "application/json"));

        Assert.Equal(200, (int)response.StatusCode);
        Assert.Equal(FrozenStorageTransactionStatus.Rejected, rejected.Status);
        Assert.Equal(!otherOutboundIsActive, _lotA.IsOpenForInbound);
    }

    [Fact]
    public async Task Cancelled_outbound_returns_audit_without_overwriting_approval()
    {
        _lotA.Status = FrozenLotStatus.Reserved;
        var transaction = ApprovedTransaction(FrozenStorageTransactionType.Outbound, 1, 0.2m);
        var approvedAt = transaction.ApprovedAt;
        _transactions.Add(transaction);
        const string reason = "Điều chỉnh phiếu xuất";
        var request = JsonSerializer.Serialize(new { reason, confirmedNotDispatched = true });

        using var response = await _api.SendAsync(
            AppRoles.FarmManager, ManagerA, HttpMethod.Post,
            $"/api/frozen-storage-transactions/{transaction.Id}/cancel",
            new StringContent(request, Encoding.UTF8, "application/json"));

        Assert.Equal(200, (int)response.StatusCode);
        using var payload = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var data = payload.RootElement.GetProperty("data");
        Assert.Equal("Cancelled", data.GetProperty("status").GetString());
        Assert.Equal(ManagerA, data.GetProperty("cancelledByUserId").GetGuid());
        Assert.NotNull(transaction.CancelledAt);
        Assert.Equal(transaction.CancelledAt.Value, data.GetProperty("cancelledAt").GetDateTime());
        Assert.Equal(reason, data.GetProperty("cancellationReason").GetString());
        Assert.Equal(reason, transaction.CancellationReason);
        Assert.Equal(approvedAt, transaction.ApprovedAt);
        Assert.Empty(_adjustments);
    }

    [Theory]
    [InlineData(FrozenStorageTransactionType.Inbound)]
    [InlineData(FrozenStorageTransactionType.Outbound)]
    public async Task Overdue_lot_rejects_create_approval_and_execution_before_worker(
        FrozenStorageTransactionType type)
    {
        _lotA.Status = FrozenLotStatus.Available;
        _lotA.ExpiryDate = DateTime.UtcNow.AddDays(-2);
        const int quantity = 1;
        const decimal weight = 0.2m;
        _lotA.Quantity = quantity;
        _lotA.WeightKg = weight;
        var create = JsonSerializer.Serialize(new
        {
            frozenLotId = LotA, type = type.ToString(),
            requestedQuantity = quantity, requestedWeightKg = weight
        });
        using var created = await _api.SendAsync(
            AppRoles.FarmStaff, StaffA, HttpMethod.Post, "/api/frozen-storage-transactions",
            new StringContent(create, Encoding.UTF8, "application/json"));
        Assert.Equal(409, (int)created.StatusCode);
        Assert.Empty(_transactions);

        var transaction = ApprovedTransaction(type, quantity, weight);
        _transactions.Add(transaction);
        var path = $"/api/frozen-storage-transactions/{transaction.Id}";
        transaction.Status = FrozenStorageTransactionStatus.PendingApproval;
        using var approved = await _api.SendAsync(
            AppRoles.FarmManager, ManagerA, HttpMethod.Post, $"{path}/approve");
        Assert.Equal(409, (int)approved.StatusCode);

        transaction.Status = FrozenStorageTransactionStatus.Approved;
        if (type == FrozenStorageTransactionType.Outbound)
            _lotA.Status = FrozenLotStatus.Reserved;

        var execute = JsonSerializer.Serialize(new { actualQuantity = quantity, actualWeightKg = weight });
        using var executed = await _api.SendAsync(
            AppRoles.FarmStaff, StaffA, HttpMethod.Post, $"{path}/execute",
            new StringContent(execute, Encoding.UTF8, "application/json"));
        Assert.Equal(409, (int)executed.StatusCode);
        Assert.Equal(quantity, _lotA.Quantity);
        Assert.Equal(weight, _lotA.WeightKg);
        Assert.Empty(_adjustments);

        if (type == FrozenStorageTransactionType.Outbound)
        {
            var cancel = JsonSerializer.Serialize(new { reason = "Lô đã quá hạn", confirmedNotDispatched = true });
            using var cancelled = await _api.SendAsync(
                AppRoles.FarmManager, ManagerA, HttpMethod.Post, $"{path}/cancel",
                new StringContent(cancel, Encoding.UTF8, "application/json"));
            Assert.Equal(200, (int)cancelled.StatusCode);
            Assert.Equal(FrozenLotStatus.Expired, _lotA.Status);
            Assert.False(_lotA.IsOpenForInbound);
            Assert.Equal(FrozenStorageTransactionStatus.Cancelled, transaction.Status);
            Assert.Empty(_adjustments);
        }
    }

    [Fact]
    public async Task Legacy_barcode_requires_manager_reconciliation_and_preserves_unknown_dispatch_date()
    {
        _lotA.Quantity = 1;
        _lotA.WeightKg = 0.2m;
        var a = new FrozenCrabItem { Id = Guid.NewGuid(), FrozenLotId = LotA, WeightGram = 200 };
        var b = new FrozenCrabItem { Id = Guid.NewGuid(), FrozenLotId = LotA, WeightGram = 300 };
        _items.AddRange(new[] { a, b });
        var route = $"/api/frozen-lots/{LotA}/crab-items/reconcile";
        var json = System.Text.Json.JsonSerializer.Serialize(new { availableItemIds = new[] { a.Id }, reason = "Physical inventory count" });
        using (var denied = await _api.SendAsync(AppRoles.FarmStaff, StaffA, HttpMethod.Post, route,
            new StringContent(json, Encoding.UTF8, "application/json")))
            Assert.Equal(403, (int)denied.StatusCode);
        using (var ok = await _api.SendAsync(AppRoles.FarmManager, ManagerA, HttpMethod.Post, route,
            new StringContent(json, Encoding.UTF8, "application/json")))
            Assert.Equal(200, (int)ok.StatusCode);
        Assert.Equal("Available", a.StockState);
        Assert.Equal("Dispatched", b.StockState);
        Assert.Null(b.DispatchedAt);
        Assert.Null(b.OutboundTransactionId);
        Assert.Equal(1, _lotA.Quantity);
        Assert.Equal(0.2m, _lotA.WeightKg);
    }

    [Fact]
    public async Task Staff_creates_but_cannot_approve_manager_cannot_execute_and_other_area_is_denied()
    {
        var failures = new List<string>();
        var inboundA =
            $"{{\"frozenLotId\":\"{LotA}\",\"type\":\"Inbound\",\"requestedQuantity\":5,\"requestedWeightKg\":1.25,\"storageLocation\":\"Tủ A\"}}";
        var inboundB =
            $"{{\"frozenLotId\":\"{LotB}\",\"type\":\"Inbound\",\"requestedQuantity\":2,\"requestedWeightKg\":0.5}}";

        await Expect(failures, "FA xem giao dịch", 200, AppRoles.FarmAdministrator, AdminA,
            HttpMethod.Get, "/api/frozen-storage-transactions", "{}");
        await Expect(failures, "FA lập phiếu", 403, AppRoles.FarmAdministrator, AdminA,
            HttpMethod.Post, "/api/frozen-storage-transactions", inboundA);
        await Expect(failures, "SA xem giao dịch", 403, AppRoles.SystemAdministrator, SystemId,
            HttpMethod.Get, "/api/frozen-storage-transactions", "{}");
        await Expect(failures, "FS lập phiếu", 200, AppRoles.FarmStaff, StaffA,
            HttpMethod.Post, "/api/frozen-storage-transactions", inboundA);
        var transaction = _transactions.SingleOrDefault();
        if (transaction is null)
            failures.Add("FS lập phiếu nhưng không lưu phiếu chờ duyệt.");
        else
        {
            await Expect(failures, "FS tự duyệt", 403, AppRoles.FarmStaff, StaffA,
                HttpMethod.Post, $"/api/frozen-storage-transactions/{transaction.Id}/approve", "{}");
            await Expect(failures, "FM duyệt", 200, AppRoles.FarmManager, ManagerA,
                HttpMethod.Post, $"/api/frozen-storage-transactions/{transaction.Id}/approve", "{}");
            await Expect(failures, "FM tự thực hiện", 403, AppRoles.FarmManager, ManagerA,
                HttpMethod.Post, $"/api/frozen-storage-transactions/{transaction.Id}/execute",
                "{\"actualQuantity\":5,\"actualWeightKg\":1.2}");
            await Expect(failures, "FS thực hiện", 200, AppRoles.FarmStaff, StaffA,
                HttpMethod.Post, $"/api/frozen-storage-transactions/{transaction.Id}/execute",
                "{\"actualQuantity\":5,\"actualWeightKg\":1.2," +
                "\"varianceReason\":\"Sai số cân thực tế\"}");
            if (_lotA.Quantity != 5 || _lotA.WeightKg != 1.2m || _adjustments.Count != 1)
                failures.Add("Thực hiện nhập kho không cập nhật đúng số thực tế hoặc không ghi nhật ký.");
            if (transaction.ApprovedQuantity != 5
                || transaction.ApprovedWeightKg != 1.25m
                || transaction.QuantityVariance != 0
                || transaction.WeightVarianceKg != -0.05m
                || transaction.VarianceReason != "Sai số cân thực tế")
                failures.Add("Phiếu không giữ đúng snapshot duyệt hoặc chênh lệch thực tế.");

            await Expect(failures, "FS thực hiện lặp", 409, AppRoles.FarmStaff, StaffA,
                HttpMethod.Post, $"/api/frozen-storage-transactions/{transaction.Id}/execute",
                "{\"actualQuantity\":5,\"actualWeightKg\":1.2}");
            if (_lotA.Quantity != 5 || _lotA.WeightKg != 1.2m || _adjustments.Count != 1)
                failures.Add("Thực hiện lặp đã cộng tồn kho lần thứ hai.");
        }

        var pending = new FrozenStorageTransaction
        {
            Id = Guid.NewGuid(),
            FrozenLotId = LotA,
            FarmingAreaId = AreaA,
            Type = FrozenStorageTransactionType.Inbound,
            Status = FrozenStorageTransactionStatus.PendingApproval,
            RequestedQuantity = 2,
            RequestedWeightKg = 0.5m,
            CreatedByUserId = StaffA
        };
        _transactions.Add(pending);
        var quantityBeforeReject = _lotA.Quantity;
        var weightBeforeReject = _lotA.WeightKg;
        var adjustmentsBeforeReject = _adjustments.Count;
        await Expect(failures, "FS thực hiện phiếu chưa duyệt", 409, AppRoles.FarmStaff, StaffA,
            HttpMethod.Post, $"/api/frozen-storage-transactions/{pending.Id}/execute",
            "{\"actualQuantity\":2,\"actualWeightKg\":0.5}");
        await Expect(failures, "FM từ chối phiếu", 200, AppRoles.FarmManager, ManagerA,
            HttpMethod.Post, $"/api/frozen-storage-transactions/{pending.Id}/reject",
            "{\"reason\":\"Không đạt yêu cầu\"}");
        _notificationService.Verify(service => service.NotifyAsync(
            NotificationTypeCodes.HarvestInboundRejected,
            It.Is<string>(message => message.Contains("Không đạt yêu cầu")),
            null, AreaA, null,
            It.Is<IReadOnlyDictionary<string, string?>?>(tokens => tokens != null
                && tokens["targetType"] == "frozen_inbound" && tokens["targetId"] == pending.Id.ToString()),
            It.IsAny<CancellationToken>(),
            It.Is<IReadOnlyCollection<Guid>?>(recipients => recipients != null
                && recipients.Count == 1 && recipients.Contains(StaffA))), Times.Once);
        if (pending.Status != FrozenStorageTransactionStatus.Rejected
            || _lotA.Quantity != quantityBeforeReject
            || _lotA.WeightKg != weightBeforeReject
            || _adjustments.Count != adjustmentsBeforeReject)
            failures.Add("Từ chối phiếu đã làm thay đổi tồn kho hoặc không lưu trạng thái Rejected.");
        await Expect(failures, "FS thực hiện phiếu bị từ chối", 409, AppRoles.FarmStaff, StaffA,
            HttpMethod.Post, $"/api/frozen-storage-transactions/{pending.Id}/execute",
            "{\"actualQuantity\":2,\"actualWeightKg\":0.5}");

        var selfApproval = new FrozenStorageTransaction
        {
            Id = Guid.NewGuid(),
            FrozenLotId = LotA,
            FarmingAreaId = AreaA,
            Type = FrozenStorageTransactionType.Inbound,
            Status = FrozenStorageTransactionStatus.PendingApproval,
            RequestedQuantity = 1,
            RequestedWeightKg = 0.2m,
            CreatedByUserId = ManagerA
        };
        _transactions.Add(selfApproval);
        var savesBeforeSelfApproval = _saves;
        await Expect(failures, "FM tự duyệt phiếu mình lập", 403, AppRoles.FarmManager, ManagerA,
            HttpMethod.Post, $"/api/frozen-storage-transactions/{selfApproval.Id}/approve", "{}");
        if (selfApproval.Status != FrozenStorageTransactionStatus.PendingApproval
            || _saves != savesBeforeSelfApproval)
            failures.Add("Phiếu kho bị thay đổi dù yêu cầu tự duyệt bị từ chối.");

        var foreign = new FrozenStorageTransaction
        {
            Id = Guid.NewGuid(),
            FrozenLotId = LotB,
            FarmingAreaId = AreaB,
            Type = FrozenStorageTransactionType.Inbound,
            Status = FrozenStorageTransactionStatus.PendingApproval,
            RequestedQuantity = 1,
            RequestedWeightKg = 0.2m,
            CreatedByUserId = Guid.NewGuid()
        };
        _transactions.Add(foreign);
        var savesBeforeForeign = _saves;
        await Expect(failures, "FM duyệt phiếu ngoài khu", 403, AppRoles.FarmManager, ManagerA,
            HttpMethod.Post, $"/api/frozen-storage-transactions/{foreign.Id}/approve", "{}");
        if (foreign.Status != FrozenStorageTransactionStatus.PendingApproval
            || _saves != savesBeforeForeign)
            failures.Add("Phiếu ngoài khu bị thay đổi dù request bị từ chối.");

        await Expect(failures, "FS lập phiếu ngoài khu", 403, AppRoles.FarmStaff, StaffA,
            HttpMethod.Post, "/api/frozen-storage-transactions", inboundB);
        await Expect(failures, "SA ghi kho", 403, AppRoles.SystemAdministrator, SystemId,
            HttpMethod.Post, "/api/frozen-storage-transactions", inboundA);

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public async Task Execution_respects_approved_limits_stock_and_variance_policy()
    {
        var failures = new List<string>();
        var exact = ApprovedTransaction(
            FrozenStorageTransactionType.Inbound, 10, 2m);
        _transactions.Add(exact);

        await Expect(failures, "Thực hiện đúng mức duyệt", 200,
            AppRoles.FarmStaff, StaffA, HttpMethod.Post,
            $"/api/frozen-storage-transactions/{exact.Id}/execute",
            "{\"actualQuantity\":10,\"actualWeightKg\":2}");
        if (_lotA.Quantity != 10 || _lotA.WeightKg != 2m
            || exact.RequestedQuantity != 10 || exact.RequestedWeightKg != 2m)
            failures.Add("Thực hiện đúng mức không cập nhật tồn hoặc đã sửa dữ liệu đề nghị.");

        var over = ApprovedTransaction(
            FrozenStorageTransactionType.Inbound, 10, 2m);
        _transactions.Add(over);
        var adjustmentCount = _adjustments.Count;
        await Expect(failures, "Thực hiện vượt mức duyệt", 409,
            AppRoles.FarmStaff, StaffA, HttpMethod.Post,
            $"/api/frozen-storage-transactions/{over.Id}/execute",
            "{\"actualQuantity\":20,\"actualWeightKg\":4}");
        if (_lotA.Quantity != 10 || _lotA.WeightKg != 2m
            || _adjustments.Count != adjustmentCount
            || over.Status != FrozenStorageTransactionStatus.Approved)
            failures.Add("Request vượt mức duyệt đã làm thay đổi dữ liệu.");

        var under = ApprovedTransaction(
            FrozenStorageTransactionType.Inbound, 10, 2m);
        _transactions.Add(under);
        await Expect(failures, "Thiếu thực tế nhưng không ghi lý do", 400,
            AppRoles.FarmStaff, StaffA, HttpMethod.Post,
            $"/api/frozen-storage-transactions/{under.Id}/execute",
            "{\"actualQuantity\":8,\"actualWeightKg\":1.5}");
        if (_lotA.Quantity != 10 || _lotA.WeightKg != 2m
            || _adjustments.Count != adjustmentCount)
            failures.Add("Request thiếu lý do chênh lệch đã làm thay đổi dữ liệu.");

        await Expect(failures, "Thiếu thực tế có lý do", 200,
            AppRoles.FarmStaff, StaffA, HttpMethod.Post,
            $"/api/frozen-storage-transactions/{under.Id}/execute",
            "{\"actualQuantity\":8,\"actualWeightKg\":1.5," +
            "\"varianceReason\":\"Hàng lỗi khi kiểm đếm\"}");
        if (_lotA.Quantity != 18 || _lotA.WeightKg != 3.5m
            || under.QuantityVariance != -2 || under.WeightVarianceKg != -0.5m
            || under.VarianceReason != "Hàng lỗi khi kiểm đếm"
            || _adjustments.Count != adjustmentCount + 1)
            failures.Add("Chênh lệch thực tế hợp lệ không được lưu nhất quán.");

        var insufficient = ApprovedTransaction(
            FrozenStorageTransactionType.Outbound, 20, 4m);
        _transactions.Add(insufficient);
        adjustmentCount = _adjustments.Count;
        await Expect(failures, "Xuất vượt tồn", 409,
            AppRoles.FarmStaff, StaffA, HttpMethod.Post,
            $"/api/frozen-storage-transactions/{insufficient.Id}/execute",
            "{\"actualQuantity\":20,\"actualWeightKg\":4}");
        if (_lotA.Quantity != 18 || _lotA.WeightKg != 3.5m
            || _adjustments.Count != adjustmentCount
            || insufficient.Status != FrozenStorageTransactionStatus.Approved)
            failures.Add("Request xuất vượt tồn đã làm thay đổi dữ liệu.");

        var mismatchedArea = ApprovedTransaction(
            FrozenStorageTransactionType.Inbound, 1, 0.1m);
        mismatchedArea.FrozenLotId = LotB;
        _transactions.Add(mismatchedArea);
        await Expect(failures, "Phiếu và lô khác khu", 403,
            AppRoles.FarmStaff, StaffA, HttpMethod.Post,
            $"/api/frozen-storage-transactions/{mismatchedArea.Id}/execute",
            "{\"actualQuantity\":1,\"actualWeightKg\":0.1}");
        if (_lotA.Quantity != 18 || _lotA.WeightKg != 3.5m
            || _adjustments.Count != adjustmentCount)
            failures.Add("Request sai khu đã làm thay đổi dữ liệu.");

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public async Task Concurrent_inventory_update_is_returned_as_conflict()
    {
        var transaction = ApprovedTransaction(
            FrozenStorageTransactionType.Inbound, 1, 0.1m);
        _transactions.Add(transaction);
        _saveFailure = new DbUpdateConcurrencyException("simulated concurrent update");
        var failures = new List<string>();

        await Expect(failures, "Xung đột optimistic concurrency", 409,
            AppRoles.FarmStaff, StaffA, HttpMethod.Post,
            $"/api/frozen-storage-transactions/{transaction.Id}/execute",
            "{\"actualQuantity\":1,\"actualWeightKg\":0.1}");

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public async Task Only_manager_can_verify_opening_balance_without_changing_inventory()
    {
        var balance = _openingBalances.Single();
        var failures = new List<string>();
        const string payload =
            "{\"openingQuantity\":0,\"openingWeightKg\":0,\"reason\":\"Đã đối chiếu sổ kho\"}";

        await Expect(failures, "FS xác nhận số dư đầu kỳ", 403,
            AppRoles.FarmStaff, StaffA, HttpMethod.Post,
            $"/api/frozen-opening-balances/{balance.Id}/verify", payload);
        await Expect(failures, "SA xác nhận số dư đầu kỳ", 403,
            AppRoles.SystemAdministrator, SystemId, HttpMethod.Post,
            $"/api/frozen-opening-balances/{balance.Id}/verify", payload);
        await Expect(failures, "FM xác nhận số dư đầu kỳ", 200,
            AppRoles.FarmManager, ManagerA, HttpMethod.Post,
            $"/api/frozen-opening-balances/{balance.Id}/verify", payload);

        if (balance.VerificationStatus != FrozenOpeningBalanceVerificationStatus.Verified
            || balance.VerifiedByUserId != ManagerA
            || balance.VerifiedAt is null
            || _lotA.Quantity != 0
            || _lotA.WeightKg != 0)
        {
            failures.Add("Xác nhận số dư đầu kỳ sai quyền hoặc làm thay đổi tồn hiện tại.");
        }

        await Expect(failures, "FM xác nhận số dư lần hai", 409,
            AppRoles.FarmManager, ManagerA, HttpMethod.Post,
            $"/api/frozen-opening-balances/{balance.Id}/verify", payload);

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void Frozen_lot_and_transaction_are_optimistic_concurrency_entities()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=localhost;Database=metadata_only")
            .Options;
        using var context = new AppDbContext(options);

        Assert.True(context.Model.FindEntityType(typeof(FrozenLot))!
            .FindProperty(nameof(FrozenLot.ConcurrencyVersion))!.IsConcurrencyToken);
        Assert.True(context.Model.FindEntityType(typeof(FrozenStorageTransaction))!
            .FindProperty(nameof(FrozenStorageTransaction.ConcurrencyVersion))!.IsConcurrencyToken);
        Assert.True(context.Model.FindEntityType(typeof(FrozenInventoryAdjustment))!
            .GetIndexes()
            .Single(index => index.Properties.Count == 1
                && index.Properties[0].Name
                    == nameof(FrozenInventoryAdjustment.FrozenStorageTransactionId))
            .IsUnique);
    }

    private static FrozenStorageTransaction ApprovedTransaction(
        FrozenStorageTransactionType type,
        int quantity,
        decimal weight) => new()
        {
            Id = Guid.NewGuid(),
            FrozenLotId = LotA,
            FarmingAreaId = AreaA,
            Type = type,
            Status = FrozenStorageTransactionStatus.Approved,
            RequestedQuantity = quantity,
            RequestedWeightKg = weight,
            ApprovedQuantity = quantity,
            ApprovedWeightKg = weight,
            CreatedByUserId = Guid.NewGuid(),
            ApprovedByUserId = ManagerA,
            ApprovedAt = DateTime.UtcNow
        };

    private static Mock<IRepository<T>> Repo<T>(IList<T> items, Func<T, Guid> id) where T : class
    {
        var repo = new Mock<IRepository<T>>();
        repo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => items.ToList());
        repo.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid key, CancellationToken _) => items.FirstOrDefault(item => id(item) == key));
        return repo;
    }

    private async Task Expect(
        List<string> failures,
        string name,
        int expected,
        string role,
        Guid userId,
        HttpMethod method,
        string path,
        string json)
    {
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = await _api.SendAsync(role, userId, method, path, content);
        if ((int)response.StatusCode != expected)
            failures.Add(
                $"{name}: mong đợi {expected}, nhận {(int)response.StatusCode}. " +
                await response.Content.ReadAsStringAsync());
    }
}
