using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.FrozenStorage;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.Services;

public partial class FrozenStorageService
{
    private const string FrozenCapacityWarningCode = "frozen_bin_capacity_warning";

    private async Task<string?> AddNewLotCapacityWarningAsync(FrozenLot lot, CancellationToken ct)
    {
        var areaId = lot.FarmingAreaId!.Value;
        var cabinets = (await _uow.FrozenCabinets.FindAsync(x => x.FarmingAreaId == areaId, ct)).ToArray();
        var bins = (await LoadBinsAsync(cabinets.Where(x => x.Active), ct))
            .Where(x => x.Active).ToArray();
        var occupied = (await LoadBinOccupancyAsync(bins, ct)).Select(x => x.FrozenBinId).ToHashSet();
        // Lô mới chỉ dùng được ngăn trống. Ngăn đang có cua hoặc giữ chỗ cho lô cũ
        // không thể nhận lô mới, dù ngăn đó còn sức chứa.
        if (bins.Any(bin => !occupied.Contains(bin.Id))) return null;

        var warning = bins.Length == 0
            ? (cabinets.Length == 0 ? "Khu chưa cấu hình tủ/ngăn đông. Chưa thể nhập vào lô mới." : "Kho chưa có ngăn đông đang hoạt động để nhập lô mới.")
            : "Kho hết ngăn trống để nhận lô mới. Vui lòng bổ sung ngăn.";
        var owners = _uow.FarmingAreas.Query()
            .Where(x => x.Id == areaId && x.Administrators.Count == 1)
            .SelectMany(x => x.Administrators)
            .Where(x => x.IsActive && x.Role == UserRole.FarmAdministrator)
            .Select(x => x.Id);
        var recipients = owners.Provider is Microsoft.EntityFrameworkCore.Query.IAsyncQueryProvider
            ? await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(owners, ct)
            : owners.ToList();
        foreach (var owner in recipients)
        {
            await _uow.Notifications.AddAsync(new Notification
            {
                UserId = owner, TargetAreaId = areaId, TargetId = lot.Id,
                TargetType = FrozenCapacityWarningCode, TypeCode = FrozenCapacityWarningCode, Channel = "in_app",
                Title = "Kho đông cần bổ sung ngăn",
                Body = $"Lô {lot.LotCode}: {warning} Vui lòng bổ sung ngăn phù hợp."
            }, ct);
        }
        return warning + (recipients.Count > 0
            ? " Đã gửi thông báo cho Farm Admin phụ trách khu."
            : " Chưa có Farm Admin đang hoạt động phụ trách khu để nhận thông báo.");
    }

    public async Task<ApiResponse<FrozenCabinetOverview>> GetCabinetsAsync(Guid area, CancellationToken ct)
    {
        await _areas.EnsureAsync(area, manage: false, ct);
        var cabinets = await _uow.FrozenCabinets.FindAsync(x => x.FarmingAreaId == area, ct);
        var bins = await LoadBinsAsync(cabinets, ct);
        var occupancy = await LoadBinOccupancyAsync(bins, ct);
        var counts = occupancy.ToLookup(x => x.FrozenBinId);
        var stock = occupancy.Where(x => x.StockState == "Available").ToArray();
        var lineIds = occupancy.Select(x => x.HarvestLineId).Distinct().ToArray();
        var harvest = (await _uow.HarvestLines.FindAsync(x => lineIds.Contains(x.Id), ct))
            .ToDictionary(x => x.Id);
        var lotIds = occupancy.Select(x => x.FrozenLotId).Distinct().ToArray();
        var lots = (await _uow.FrozenLots.FindAsync(x => lotIds.Contains(x.Id), ct)).ToDictionary(x => x.Id);
        var pending = await _uow.FrozenStorageTransactions.FindAsync(x => x.FarmingAreaId == area &&
            x.DispatchBinId.HasValue && x.Status == FrozenStorageTransactionStatus.Approved, ct);
        var held = pending.ToLookup(x => (x.DispatchBinId, x.FrozenLotId, x.DispatchIsSoftshell, x.DispatchGrade));
        var labels = cabinets.ToDictionary(x => x.Id, x => x.Name);
        var available = stock.GroupBy(x => (x.FrozenBinId, x.FrozenLotId,
                Softshell: harvest.GetValueOrDefault(x.HarvestLineId)?.IsSoftshell, x.Grade))
            .Where(g => g.Key.Softshell.HasValue && lots.TryGetValue(g.Key.FrozenLotId, out var lot) &&
                FrozenLotExpiry.EffectiveStatus(lot, FrozenLotExpiry.BusinessDate(DateTimeOffset.UtcNow)) == FrozenLotStatus.Available)
            .Select(g =>
            {
                var bin = bins.First(x => x.Id == g.Key.FrozenBinId);
                return new FrozenBinStock(bin.Id, BinLabel(labels[bin.CabinetId], bin.Name), g.Key.FrozenLotId,
                    lots[g.Key.FrozenLotId].LotCode, g.Key.Softshell!.Value, g.Key.Grade, g.Count(),
                    Math.Max(0, g.Count() - held[g.Key].Sum(x => x.RequestedQuantity)),
                    g.Min(x => x.StockedAt), g.Max(x => x.StockedAt), g.Min(x => x.HarvestDate));
            }).OrderBy(x => x.OldestHarvest).ThenBy(x => x.BinLabel).ToArray();
        var legacyLotIds = Array.Empty<Guid>();
        if (cabinets.Any())
        {
            var areaLots = (await _uow.FrozenLots.FindAsync(x => x.FarmingAreaId == area &&
                x.Status == FrozenLotStatus.Available, ct)).Select(x => x.Id).ToArray();
            legacyLotIds = (await _uow.FrozenCrabItems.FindAsync(x =>
                areaLots.Contains(x.FrozenLotId) && x.StockState == "Available" &&
                !x.FrozenBinId.HasValue && !x.OutboundTransactionId.HasValue, ct))
                .Select(x => x.FrozenLotId).Distinct().ToArray();
        }
        return ApiResponse<FrozenCabinetOverview>.Ok(new(
            cabinets.OrderBy(x => x.Priority).ThenBy(x => x.Name).Select(x => new FrozenCabinetDto(x.Id,
                x.Name, x.Priority, x.Active, bins.Where(b => b.CabinetId == x.Id)
                    .OrderBy(b => b.Priority).ThenBy(b => b.Name).Select(b =>
                    {
                        // Ngăn trống không mang ràng buộc của lần nhập trước.
                        var current = counts[b.Id].FirstOrDefault();
                        return new FrozenBinDto(b.Id, b.Name, current?.Grade ?? "", b.Capacity,
                            b.Priority, b.Active, counts[b.Id].Count(),
                            current == null ? null : lots.GetValueOrDefault(current.FrozenLotId)?.LotCode,
                            current == null ? null : harvest.GetValueOrDefault(current.HarvestLineId)?.IsSoftshell);
                    }).ToArray())).ToArray(),
            available, legacyLotIds));
    }

    public Task<ApiResponse<Guid>> SaveCabinetAsync(Guid area, Guid? id, SaveFrozenCabinet request, CancellationToken ct) =>
        _uow.ExecuteSerializableAsync(async token =>
        {
            await _areas.EnsureAsync(area, manage: true, token);
            var name = RequiredBinText(request.Name);
            var cabinet = id.HasValue ? await _uow.FrozenCabinets.GetByIdAsync(id.Value, token) : new FrozenCabinet();
            if (cabinet is null || id.HasValue && cabinet.FarmingAreaId != area)
                throw AppException.NotFound("Tủ đông");
            if (await _uow.FrozenCabinets.AnyAsync(x => x.FarmingAreaId == area && x.Name == name && x.Id != cabinet.Id, token))
                throw AppException.Conflict("Tên tủ đã có trong khu.");
            if (id.HasValue && (!request.Active || cabinet.Name != name))
            {
                var bins = await LoadBinsAsync([cabinet], token);
                if ((await LoadBinOccupancyAsync(bins, token)).Any())
                    throw AppException.Conflict("Tủ còn cua hoặc chỗ giữ cho phiếu nhập; chưa thể đổi tên hoặc ngừng sử dụng.");
            }
            cabinet.FarmingAreaId = area;
            cabinet.Name = name;
            cabinet.Priority = request.Priority;
            cabinet.Active = request.Active;
            if (id.HasValue) _uow.FrozenCabinets.Update(cabinet);
            else
            {
                // Tạo cả tủ và ngăn trong cùng giao dịch. Giữ tương thích với Web cũ chỉ tạo tủ.
                if ((request.BinCount.HasValue || request.BinCapacity.HasValue) &&
                    (request.BinCount is null or < 1 or > 1000 || request.BinCapacity is null or < 1))
                    throw AppException.BadRequest("Cần từ 1 đến 1000 ngăn và sức chứa mỗi ngăn lớn hơn 0.");
                await _uow.FrozenCabinets.AddAsync(cabinet, token);
                for (var i = 1; i <= (request.BinCount ?? 0); i++)
                    await _uow.FrozenBins.AddAsync(new FrozenBin
                    {
                        CabinetId = cabinet.Id, Name = $"Ngăn {i:D2}", Priority = i,
                        Capacity = request.BinCapacity!.Value
                    }, token);
            }
            await SaveInventoryChangesAsync(token);
            return ApiResponse<Guid>.Ok(cabinet.Id);
        }, ct);

    public Task<ApiResponse<Guid>> SaveBinAsync(Guid area, Guid cabinetId, Guid? id, SaveFrozenBin request, CancellationToken ct) =>
        _uow.ExecuteSerializableAsync(async token =>
        {
            await _areas.EnsureAsync(area, manage: true, token);
            var cabinet = await _uow.FrozenCabinets.GetByIdAsync(cabinetId, token);
            if (cabinet?.FarmingAreaId != area) throw AppException.NotFound("Tủ đông");
            var name = RequiredBinText(request.Name);
            if (request.Capacity < 1)
                throw AppException.BadRequest("Sức chứa phải lớn hơn 0.");
            var bin = id.HasValue ? await _uow.FrozenBins.GetByIdAsync(id.Value, token) : new FrozenBin();
            if (bin is null || id.HasValue && bin.CabinetId != cabinetId)
                throw AppException.NotFound("Ngăn đông");
            if (await _uow.FrozenBins.AnyAsync(x => x.CabinetId == cabinetId && x.Name == name && x.Id != bin.Id, token))
                throw AppException.Conflict("Tên ngăn đã có trong tủ.");
            var occupied = id.HasValue ? (await LoadBinOccupancyAsync([bin], token)).Count() : 0;
            if (occupied > request.Capacity || occupied > 0 && (!request.Active || bin.Name != name))
                throw AppException.Conflict("Ngăn đang có cua hoặc chỗ giữ. Không thể đổi tên, ngừng dùng hoặc giảm sức chứa dưới số đã chiếm.");
            bin.CabinetId = cabinetId;
            bin.Name = name;
            bin.Capacity = request.Capacity;
            bin.Priority = request.Priority;
            bin.Active = request.Active;
            if (id.HasValue) _uow.FrozenBins.Update(bin);
            else await _uow.FrozenBins.AddAsync(bin, token);
            await SaveInventoryChangesAsync(token);
            return ApiResponse<Guid>.Ok(bin.Id);
        }, ct);

    public Task<ApiResponse> DeleteCabinetAsync(Guid area, Guid cabinetId, CancellationToken ct) =>
        DeleteCabinetConfigurationAsync(area, cabinetId, null, ct);

    public Task<ApiResponse> DeleteBinAsync(Guid area, Guid cabinetId, Guid binId, CancellationToken ct) =>
        DeleteCabinetConfigurationAsync(area, cabinetId, binId, ct);

    private Task<ApiResponse> DeleteCabinetConfigurationAsync(Guid area, Guid cabinetId, Guid? binId, CancellationToken ct) =>
        _uow.ExecuteSerializableAsync(async token =>
        {
            await _areas.EnsureAsync(area, manage: true, token);
            var cabinet = await _uow.FrozenCabinets.GetByIdAsync(cabinetId, token);
            if (cabinet?.FarmingAreaId != area) throw AppException.NotFound("Tủ đông");

            var bins = (await LoadBinsAsync([cabinet], token)).ToArray();
            if (binId is Guid selected)
                bins = [bins.SingleOrDefault(bin => bin.Id == selected) ?? throw AppException.NotFound("Ngăn đông")];

            if (bins.Length > 0)
                await EnsureBinsCanBeDeletedAsync(cabinet, bins, token);

            foreach (var bin in bins)
                _uow.FrozenBins.Remove(bin);
            if (binId == null)
                _uow.FrozenCabinets.Remove(cabinet);

            await SaveInventoryChangesAsync(token);
            return ApiResponse.Ok(binId.HasValue ? "Đã xóa ngăn đông." : "Đã xóa tủ đông.");
        }, ct);

    private async Task EnsureBinsCanBeDeletedAsync(FrozenCabinet cabinet, FrozenBin[] bins, CancellationToken ct)
    {
        var ids = bins.Select(bin => bin.Id).ToArray();
        var items = await _uow.FrozenCrabItems.FindAsync(item =>
            item.FrozenBinId.HasValue && ids.Contains(item.FrozenBinId.Value), ct);
        if (items.Any(item => item.StockState is "Available" or "PendingInbound"))
            throw AppException.Conflict("Còn cua hoặc chỗ đã giữ trong ngăn. Không thể xóa.");

        if (items.Any() || await _uow.FrozenStorageTransactions.AnyAsync(transaction =>
            transaction.DispatchBinId.HasValue && ids.Contains(transaction.DispatchBinId.Value), ct))
            throw AppException.Conflict("Ngăn đã có lịch sử nhập/xuất. Không thể xóa.");

        // Phiếu nhập có thể chỉ còn tên vị trí sau khi Staff trả chỗ hoặc phân lại ngăn.
        var labels = bins.Select(bin => BinLabel(cabinet.Name, bin.Name)).ToArray();
        var receipts = await _uow.FrozenStorageTransactions.FindAsync(transaction =>
            transaction.FarmingAreaId == cabinet.FarmingAreaId &&
            (transaction.StorageLocation != null || transaction.SoftshellStorageLocation != null ||
             transaction.HardshellStorageLocation != null), ct);
        if (receipts.Any(receipt => labels.Any(label =>
            ContainsBinLocation(receipt.StorageLocation, label) ||
            ContainsBinLocation(receipt.SoftshellStorageLocation, label) ||
            ContainsBinLocation(receipt.HardshellStorageLocation, label))))
            throw AppException.Conflict("Ngăn đã có lịch sử nhập/xuất. Không thể xóa.");
    }

    private static bool ContainsBinLocation(string? locations, string label) =>
        locations != null && $"; {locations.Trim()}; ".Contains($"; {label}; ", StringComparison.OrdinalIgnoreCase);
    private Task<IEnumerable<FrozenBin>> LoadBinsAsync(IEnumerable<FrozenCabinet> cabinets, CancellationToken ct)
    {
        var ids = cabinets.Select(x => x.Id).ToArray();
        return _uow.FrozenBins.FindAsync(x => ids.Contains(x.CabinetId), ct);
    }

    private Task<IEnumerable<FrozenCrabItem>> LoadBinOccupancyAsync(IEnumerable<FrozenBin> bins, CancellationToken ct)
    {
        var ids = bins.Select(x => x.Id).ToArray();
        return _uow.FrozenCrabItems.FindAsync(x => x.FrozenBinId.HasValue && ids.Contains(x.FrozenBinId.Value)
            && (x.StockState == "Available" || x.StockState == "PendingInbound"), ct);
    }

    private static string RequiredBinText(string? text) =>
        text?.Trim() is { Length: > 0 and <= 80 } value ? value : throw AppException.BadRequest("Dữ liệu tủ/ngăn không hợp lệ.");

    private static FrozenPlacementItem[] PlacementItems(IEnumerable<FrozenCrabItem> items) =>
        items.Where(x => x.FrozenBinId.HasValue).Select(x =>
            new FrozenPlacementItem(x.FrozenBinId!.Value, x.InboundStorageLocation!, x.CrabCode, x.Grade)).ToArray();

    private static string BinLabel(string cabinet, string bin) => $"{cabinet} · {bin}";

    private async Task ReservePlacementAsync(IReadOnlyList<FrozenCrabItem> items,
        IReadOnlyList<HarvestLine> lines, IReadOnlyList<FrozenCabinet> cabinets, CancellationToken ct)
    {
        // Các cua chờ nhập đã được gắn ngăn tiếp tục chiếm chỗ tới khi duyệt hoặc trả chỗ.
        var enabled = cabinets.Where(x => x.Active).OrderBy(x => x.Priority).ThenBy(x => x.Id).ToArray();
        var order = enabled.Select((x, i) => (x.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var bins = (await LoadBinsAsync(enabled, ct)).Where(x => x.Active)
            .OrderBy(x => order[x.CabinetId]).ThenBy(x => x.Priority).ThenBy(x => x.Id).ToArray();
        var onHand = await LoadBinOccupancyAsync(bins, ct);
        var harvestIds = onHand.Select(x => x.HarvestLineId).Except(lines.Select(x => x.Id)).ToArray();
        var types = lines.Concat(await _uow.HarvestLines.FindAsync(x => harvestIds.Contains(x.Id), ct))
            .ToDictionary(x => x.Id, x => x.IsSoftshell);
        var labels = enabled.ToDictionary(x => x.Id, x => x.Name);
        var occupied = bins.ToDictionary(x => x.Id, x => onHand.Where(i => i.FrozenBinId == x.Id).ToList());
        var plan = new List<(FrozenCrabItem Item, FrozenBin Bin)>();
        foreach (var item in items.OrderBy(x => x.Grade, StringComparer.Ordinal).ThenBy(x => types.GetValueOrDefault(x.HarvestLineId)).ThenBy(x => x.Id))
        {
            if (item.FrozenBinId.HasValue) continue;
            if (string.IsNullOrWhiteSpace(item.Grade) || !types.TryGetValue(item.HarvestLineId, out var softshell))
                throw AppException.Conflict("Cua chưa có loại hoặc size để phân ngăn.");
            bool Fits(FrozenBin candidate) => occupied[candidate.Id].Count < candidate.Capacity;
            var bin = bins.FirstOrDefault(b => Fits(b) && occupied[b.Id].Count > 0 &&
                occupied[b.Id].All(i => i.FrozenLotId == item.FrozenLotId && i.Grade == item.Grade &&
                    types.TryGetValue(i.HarvestLineId, out var kind) && kind == softshell))
                ?? bins.FirstOrDefault(b => Fits(b) && occupied[b.Id].Count == 0)
                ?? throw AppException.Conflict($"Không còn ngăn phù hợp cho {(softshell ? "cua lột" : "cua thịt")} size {item.Grade}. Liên hệ Farm Admin để bổ sung ngăn.");
            occupied[bin.Id].Add(item);
            plan.Add((item, bin));
        }
        foreach (var (item, bin) in plan)
        {
            item.FrozenBinId = bin.Id;
            item.InboundStorageLocation = BinLabel(labels[bin.CabinetId], bin.Name);
            _uow.FrozenCrabItems.Update(item);
        }
    }

    public Task<ApiResponse> ReleasePlacementAsync(ReleaseFrozenPlacementRequest request, CancellationToken ct) =>
        _uow.ExecuteSerializableAsync(async token =>
        {
            if (!request.ConfirmedRemoved) throw AppException.BadRequest("Cần xác nhận đã lấy cua ra khỏi ngăn.");
            var voucher = await _uow.HarvestVouchers.GetByIdAsync(request.HarvestVoucherId, token)
                ?? throw AppException.NotFound("Phiếu thu hoạch");
            if (voucher.FarmingAreaId is not Guid area) throw AppException.Conflict("Phiếu chưa có khu nuôi.");
            await _areas.EnsureAsync(area, manage: false, token);
            if (await _uow.FrozenStorageTransactions.AnyAsync(x => x.HarvestVoucherId == voucher.Id &&
                (x.Status == FrozenStorageTransactionStatus.PendingApproval || x.Status == FrozenStorageTransactionStatus.Completed), token))
                throw AppException.Conflict("Phiếu đang chờ duyệt hoặc đã nhập kho.");
            var lines = await _uow.HarvestLines.FindAsync(x => x.HarvestVoucherId == voucher.Id, token);
            var ids = lines.Select(x => x.Id).ToArray();
            var items = await _uow.FrozenCrabItems.FindAsync(x => ids.Contains(x.HarvestLineId) &&
                x.FrozenLotId == request.FrozenLotId && x.StockState == "PendingInbound" && x.FrozenBinId.HasValue, token);
            foreach (var item in items)
            {
                item.FrozenBinId = null;
                item.InboundStorageLocation = null;
                _uow.FrozenCrabItems.Update(item);
            }
            await SaveInventoryChangesAsync(token);
            return ApiResponse.Ok("Đã trả chỗ ngăn đông.");
        }, ct);
}
