using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.BoxInspections;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Services;

// 2026-12-01 10:03 (+07): giao việc kiểm tra hộp (UC-19). Quản lý trại giao và hủy trong khu của mình; nhân viên chỉ thấy,
// nhận và ghi kết quả việc của chính mình. Quản lý trại được ghi kết quả thay trong khu của mình.
public sealed class BoxInspectionService : IBoxInspectionService
{
    private const int MaxText = 500;
    private const int MaxClosedRows = 200;

    private readonly IUnitOfWork _uow;
    private readonly FarmAreaScope _areas;

    public BoxInspectionService(IUnitOfWork uow, ICurrentUserService currentUser)
    {
        _uow = uow;
        _areas = new FarmAreaScope(uow, currentUser);
    }

    public async Task<ApiResponse<BoxInspectionDto>> CreateAsync(
        CreateBoxInspectionRequest request, CancellationToken ct = default)
    {
        var actor = await ActorAsync(ct);
        if (actor.Role != UserRole.FarmManager)
            throw AppException.Forbidden("Chỉ quản lý trại được giao việc kiểm tra hộp.");
        if (request.BoxId == Guid.Empty)
            throw AppException.BadRequest("Cần chọn hộp.");
        if (request.AssignedToUserId == Guid.Empty)
            throw AppException.BadRequest("Cần chọn nhân viên.");
        var instructions = Required(request.Instructions, "Cần ghi hướng dẫn kiểm tra.");

        var dueAt = request.DueAt.Kind switch
        {
            DateTimeKind.Utc => request.DueAt,
            DateTimeKind.Local => request.DueAt.ToUniversalTime(),
            _ => DateTime.SpecifyKind(request.DueAt, DateTimeKind.Utc)
        };
        if (dueAt <= DateTime.UtcNow.AddMinutes(-1))
            throw AppException.BadRequest("Hạn kiểm tra phải ở sau thời điểm hiện tại.");

        var box = await _uow.Boxes.GetByIdAsync(request.BoxId, ct) ?? throw AppException.NotFound("Box");
        var row = await _uow.FarmingRows.GetByIdAsync(box.FarmingRowId, ct)
            ?? throw AppException.NotFound("FarmingRow");
        await _areas.EnsureAsync(row.FarmingAreaId, manage: false, ct);

        var staff = await _uow.Users.GetByIdAsync(request.AssignedToUserId, ct);
        if (staff is null || !staff.IsActive || staff.Role != UserRole.FarmStaff)
            throw AppException.BadRequest("Nhân viên không tồn tại, đã khóa hoặc không phải nhân viên trại.");
        if (!await _uow.FarmStaffAssignments.AnyAsync(
                x => x.StaffUserId == staff.Id && x.ManagerUserId == actor.Id
                    && x.FarmingAreaId == row.FarmingAreaId, ct))
            throw AppException.Forbidden("Nhân viên này không do bạn quản lý trong khu của hộp.");

        if (await _uow.BoxInspectionAssignments.AnyAsync(
                x => x.BoxId == box.Id && x.AssignedToUserId == staff.Id
                    && x.Status == BoxInspectionStatus.Assigned, ct))
            throw AppException.Conflict("Nhân viên này đang có việc kiểm tra hộp này chưa xong.");

        var item = new BoxInspectionAssignment
        {
            FarmingAreaId = row.FarmingAreaId,
            BoxId = box.Id,
            AssignedToUserId = staff.Id,
            AssignedByUserId = actor.Id,
            DueAt = dueAt,
            Instructions = instructions
        };
        await _uow.BoxInspectionAssignments.AddAsync(item, ct);
        await _uow.SaveChangesAsync(ct);
        return await OkAsync(item, "Đã giao việc kiểm tra hộp.", ct);
    }

    public async Task<ApiResponse<IReadOnlyList<BoxInspectionDto>>> ListAsync(
        Guid? farmingAreaId, Guid? boxId, string? status, CancellationToken ct = default)
    {
        var actor = await ActorAsync(ct);
        BoxInspectionStatus? wanted = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<BoxInspectionStatus>(status.Trim(), true, out var parsed)
                || !Enum.IsDefined(parsed))
                throw AppException.BadRequest("Trạng thái không hợp lệ.");
            wanted = parsed;
        }

        // Khu luôn lấy theo phân công trong database, không tin mã khu do máy gửi.
        var areaIds = await _areas.SelectionAsync(farmingAreaId, ct) ?? new HashSet<Guid>();
        var ownOnly = actor.Role == UserRole.FarmStaff;
        var rows = await _uow.BoxInspectionAssignments.FindAsync(
            x => areaIds.Contains(x.FarmingAreaId) && (!ownOnly || x.AssignedToUserId == actor.Id), ct);
        var matched = rows
            .Where(x => (boxId is null || x.BoxId == boxId) && (wanted is null || x.Status == wanted))
            .ToList();
        var ordered = matched.Where(x => x.Status == BoxInspectionStatus.Assigned)
            .OrderBy(x => x.DueAt)
            .Concat(matched.Where(x => x.Status != BoxInspectionStatus.Assigned)
                .OrderByDescending(x => x.CompletedAt ?? x.CancelledAt ?? x.CreatedAt)
                .Take(MaxClosedRows))
            .ToList();
        return ApiResponse<IReadOnlyList<BoxInspectionDto>>.Ok(await MapAsync(ordered, ct));
    }

    public async Task<ApiResponse<BoxInspectionDto>> AcceptAsync(Guid id, CancellationToken ct = default)
    {
        var (actor, item) = await OpenItemAsync(id, ct);
        if (item.AssignedToUserId != actor.Id)
            throw AppException.Forbidden("Chỉ người được giao mới nhận được việc này.");
        if (item.AcceptedAt is null)
        {
            item.AcceptedAt = DateTime.UtcNow;
            _uow.BoxInspectionAssignments.Update(item);
            await _uow.SaveChangesAsync(ct);
        }
        return await OkAsync(item, "Đã nhận việc.", ct);
    }

    public async Task<ApiResponse<BoxInspectionDto>> CompleteAsync(
        Guid id, CompleteBoxInspectionRequest request, CancellationToken ct = default)
    {
        var (actor, item) = await OpenItemAsync(id, ct);
        if (actor.Role == UserRole.FarmStaff && item.AcceptedAt is null)
            throw AppException.Conflict("Hãy nhận việc trước khi ghi kết quả.");
        var note = Required(request.ResultNote, "Cần ghi kết quả kiểm tra.");
        item.Status = BoxInspectionStatus.Completed;
        item.CompletedAt = DateTime.UtcNow;
        item.CompletedByUserId = actor.Id;
        item.ResultNote = note;
        _uow.BoxInspectionAssignments.Update(item);
        await _uow.SaveChangesAsync(ct);
        return await OkAsync(item, "Đã ghi kết quả kiểm tra.", ct);
    }

    public async Task<ApiResponse<BoxInspectionDto>> CancelAsync(
        Guid id, CancelBoxInspectionRequest request, CancellationToken ct = default)
    {
        var (actor, item) = await OpenItemAsync(id, ct);
        if (actor.Role != UserRole.FarmManager)
            throw AppException.Forbidden("Chỉ quản lý trại được hủy việc kiểm tra hộp.");
        var reason = Required(request.Reason, "Cần ghi lý do hủy.");
        item.Status = BoxInspectionStatus.Cancelled;
        item.CancelledAt = DateTime.UtcNow;
        item.CancelledByUserId = actor.Id;
        item.CancelReason = reason;
        _uow.BoxInspectionAssignments.Update(item);
        await _uow.SaveChangesAsync(ct);
        return await OkAsync(item, "Đã hủy việc kiểm tra.", ct);
    }

    private async Task<AppUser> ActorAsync(CancellationToken ct)
    {
        var actor = await _areas.CurrentUserAsync(ct)
            ?? throw AppException.Unauthorized("Không xác định được người dùng.");
        if (actor.Role is not (UserRole.FarmManager or UserRole.FarmStaff))
            throw AppException.Forbidden("Việc kiểm tra hộp chỉ dành cho quản lý trại và nhân viên trại.");
        return actor;
    }

    private async Task<(AppUser Actor, BoxInspectionAssignment Item)> OpenItemAsync(Guid id, CancellationToken ct)
    {
        var actor = await ActorAsync(ct);
        var item = await _uow.BoxInspectionAssignments.GetByIdAsync(id, ct)
            ?? throw AppException.NotFound("BoxInspectionAssignment");
        await _areas.EnsureAsync(item.FarmingAreaId, manage: false, ct);
        if (actor.Role == UserRole.FarmStaff && item.AssignedToUserId != actor.Id)
            throw AppException.Forbidden("Việc kiểm tra này không giao cho bạn.");
        if (item.Status != BoxInspectionStatus.Assigned)
            throw AppException.Conflict("Việc kiểm tra này đã kết thúc.");
        return (actor, item);
    }

    private static string Required(string? value, string message)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
            throw AppException.BadRequest(message);
        if (text.Length > MaxText)
            throw AppException.BadRequest($"Nội dung tối đa {MaxText} ký tự.");
        return text;
    }

    private async Task<ApiResponse<BoxInspectionDto>> OkAsync(
        BoxInspectionAssignment item, string message, CancellationToken ct)
        => ApiResponse<BoxInspectionDto>.Ok((await MapAsync([item], ct))[0], message);

    private async Task<IReadOnlyList<BoxInspectionDto>> MapAsync(
        IReadOnlyList<BoxInspectionAssignment> items, CancellationToken ct)
    {
        if (items.Count == 0) return [];
        var boxIds = items.Select(x => x.BoxId).ToHashSet();
        var areaIds = items.Select(x => x.FarmingAreaId).ToHashSet();
        var userIds = items
            .SelectMany(x => new[] { x.AssignedToUserId, x.AssignedByUserId, x.CompletedByUserId ?? Guid.Empty })
            .ToHashSet();

        var boxes = (await _uow.Boxes.FindAsync(x => boxIds.Contains(x.Id), ct)).ToDictionary(x => x.Id);
        var rowIds = boxes.Values.Select(x => x.FarmingRowId).ToHashSet();
        var rows = (await _uow.FarmingRows.FindAsync(x => rowIds.Contains(x.Id), ct)).ToDictionary(x => x.Id);
        var areas = (await _uow.FarmingAreas.FindAsync(x => areaIds.Contains(x.Id), ct)).ToDictionary(x => x.Id);
        var users = (await _uow.Users.FindAsync(x => userIds.Contains(x.Id), ct)).ToDictionary(x => x.Id);
        var crabs = (await _uow.Crabs.FindAsync(
                x => x.BoxId != null && boxIds.Contains(x.BoxId.Value)
                    && (x.Status == CrabStatus.Alive || x.Status == CrabStatus.Molting
                        || x.Status == CrabStatus.Quarantined || x.Status == CrabStatus.PendingDeath), ct))
            .ToLookup(x => x.BoxId!.Value, x => x.Code);

        string Name(Guid id) => users.TryGetValue(id, out var user) ? user.FullName : "Không rõ";

        var now = DateTime.UtcNow;
        return items.Select(x =>
        {
            boxes.TryGetValue(x.BoxId, out var box);
            var row = box is null ? null : rows.GetValueOrDefault(box.FarmingRowId);
            return new BoxInspectionDto(
                x.Id,
                x.FarmingAreaId,
                areas.TryGetValue(x.FarmingAreaId, out var area) ? area.Name : string.Empty,
                x.BoxId,
                box?.Code ?? string.Empty,
                row?.Code,
                crabs[x.BoxId].OrderBy(code => code, StringComparer.Ordinal).ToList(),
                x.AssignedToUserId,
                Name(x.AssignedToUserId),
                x.AssignedByUserId,
                Name(x.AssignedByUserId),
                x.DueAt,
                x.Instructions,
                x.Status.ToString(),
                x.Status == BoxInspectionStatus.Assigned && x.DueAt < now,
                x.CreatedAt,
                x.AcceptedAt,
                x.CompletedAt,
                x.CompletedByUserId is Guid done ? Name(done) : null,
                x.ResultNote,
                x.CancelledAt,
                x.CancelReason);
        }).ToList();
    }
}
