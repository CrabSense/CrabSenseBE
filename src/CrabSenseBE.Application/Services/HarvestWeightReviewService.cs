using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Services;

public sealed record CheckHarvestWeightRequest(Guid CrabId, Guid FarmingAreaId, decimal WeightGram,
    Guid? AssignmentLineId = null, decimal? ReweighedGram = null, string? Note = null);

public sealed record HarvestWeightCheck(string Status, decimal WeightGram, decimal? ReferenceWeightGram = null,
    string? ReviewNote = null);

public sealed record DecideHarvestWeightRequest(bool Approved, string? Note = null);

public sealed record HarvestWeightReviewDto(Guid Id, Guid FarmingAreaId, string CrabCode, bool FromAssignment,
    string? SubmittedBy, decimal ReferenceWeightGram, decimal FirstWeightGram, decimal ReweighedGram,
    string Note, DateTime CreatedAt);

public sealed class HarvestWeightReviewService(IUnitOfWork uow, ICurrentUserService user)
{
    private readonly FarmAreaScope _areas = new(uow, user);
    private const string Pending = "Pending";
    private const string Approved = "Approved";
    private const string Reweigh = "Reweigh";
    private const string Ready = "Ready";
    private const string Superseded = "Superseded";

    public static bool IsOutsideRange(decimal reference, decimal measured) =>
        measured > reference * 1.50m || measured < reference * 0.70m;

    private static void ValidateWeight(decimal weight)
    {
        if (weight is <= 0 or > 10_000)
            throw AppException.BadRequest("Cân nặng phải lớn hơn 0 và không quá 10.000 g.");
    }

    private async Task<(decimal? Weight, Guid? MeasurementId)> ReferenceAsync(Crab crab, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var rows = await uow.CrabWeightHistories.FindAsync(x => x.CrabId == crab.Id
            && x.MeasuredAt >= crab.StockedAt && x.MeasuredAt <= now
            && x.WeightGram > 0 && x.WeightGram <= 10_000, ct);
        var latest = rows.OrderByDescending(x => x.MeasuredAt)
            .ThenByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).FirstOrDefault();
        return latest is null
            ? (crab.InitialWeightGram is > 0 and <= 10_000 ? crab.InitialWeightGram : null, null)
            : (latest.WeightGram, latest.Id);
    }

    private async Task<HarvestWeightReview?> LatestAsync(Guid areaId, Guid crabId, Guid? lineId, Guid staffId,
        CancellationToken ct)
    {
        var rows = await uow.HarvestWeightReviews.FindAsync(x => x.FarmingAreaId == areaId && x.CrabId == crabId
            && x.AssignmentLineId == lineId && x.SubmittedByUserId == staffId, ct);
        return rows.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).FirstOrDefault();
    }

    private static bool Matches(HarvestWeightReview? review, Crab crab, decimal weight,
        (decimal? Weight, Guid? MeasurementId) reference) =>
        review is not null && review.BoxId == crab.BoxId && review.ReweighedGram == weight &&
        review.ReferenceWeightGram == reference.Weight && review.ReferenceMeasurementId == reference.MeasurementId;

    private async Task<Crab> GetCrabAsync(Guid id, Guid area, CancellationToken ct)
    {
        var crab = await uow.Crabs.GetByIdAsync(id, ct) ?? throw AppException.NotFound("Crab");
        if (crab.BoxId is not Guid boxId || crab.Status is not (CrabStatus.Alive or CrabStatus.Molting))
            throw AppException.Conflict("Cua không còn trong hộp hoặc không còn đủ điều kiện thu hoạch.");
        var box = await uow.Boxes.GetByIdAsync(boxId, ct);
        var row = box is null ? null : await uow.FarmingRows.GetByIdAsync(box.FarmingRowId, ct);
        if (row?.FarmingAreaId != area) throw AppException.Forbidden("Cua không thuộc khu đang chọn.");
        return crab;
    }

    private async Task EnsureAssignmentAsync(Guid? lineId, Guid crabId, Guid areaId, Guid staffId, CancellationToken ct)
    {
        if (lineId is not Guid id) return;
        var line = await uow.HarvestAssignmentLines.GetByIdAsync(id, ct);
        var task = line is null ? null : await uow.HarvestAssignments.GetByIdAsync(line.HarvestAssignmentId, ct);
        if (line?.CrabId != crabId || task?.FarmingAreaId != areaId || task.AssignedToUserId != staffId)
            throw AppException.Forbidden("Cua không thuộc nhiệm vụ của Staff.");
        if (task.Status != HarvestAssignmentStatus.InProgress ||
            line.Status != HarvestAssignmentLineStatus.InProgress || line.MoltDeadlineUtc <= DateTime.UtcNow)
            throw AppException.Conflict("Dòng cua không còn được xử lý trong nhiệm vụ.");
    }

    public async Task<HarvestWeightCheck> CheckAsync(CheckHarvestWeightRequest request, CancellationToken ct)
    {
        ValidateWeight(request.WeightGram);
        if (request.ReweighedGram is decimal reweighed) ValidateWeight(reweighed);
        var actor = await _areas.CurrentUserAsync(ct) ?? throw AppException.Unauthorized();
        await _areas.EnsureAsync(request.FarmingAreaId, manage: false, ct);
        await EnsureAssignmentAsync(request.AssignmentLineId, request.CrabId, request.FarmingAreaId, actor.Id, ct);
        var crab = await GetCrabAsync(request.CrabId, request.FarmingAreaId, ct);
        var finalWeight = request.ReweighedGram ?? request.WeightGram;
        if (actor.Role == UserRole.FarmManager) return new(Ready, finalWeight);
        var reference = await ReferenceAsync(crab, ct);
        if (reference.Weight is not decimal initial || !IsOutsideRange(initial, finalWeight))
            return new(Ready, finalWeight, reference.Weight);

        var existing = await LatestAsync(request.FarmingAreaId, crab.Id, request.AssignmentLineId, actor.Id, ct);
        if (Matches(existing, crab, finalWeight, reference) && existing!.Status is Pending or Approved)
            return new(existing.Status, finalWeight, initial);
        if (request.ReweighedGram is null)
            return new(Reweigh, finalWeight, initial, existing?.Status == Reweigh ? existing.ReviewNote : null);

        var note = request.Note?.Trim();
        if (string.IsNullOrWhiteSpace(note) || note.Length > 1000)
            throw AppException.BadRequest("Cần ghi chú từ 1 đến 1.000 ký tự khi cân lại vẫn vượt ngưỡng.");
        await uow.HarvestWeightReviews.AddAsync(new HarvestWeightReview
        {
            FarmingAreaId = request.FarmingAreaId, CrabId = crab.Id, BoxId = crab.BoxId!.Value,
            CrabCode = crab.Code, AssignmentLineId = request.AssignmentLineId, SubmittedByUserId = actor.Id,
            ReferenceMeasurementId = reference.MeasurementId, ReferenceWeightGram = initial,
            FirstWeightGram = request.WeightGram, ReweighedGram = finalWeight, Note = note
        }, ct);
        await uow.SaveChangesAsync(ct);
        return new(Pending, finalWeight, initial);
    }

    public async Task RequireApprovedAsync(Guid areaId, Crab crab, Guid? lineId, Guid staffId,
        decimal weight, CancellationToken ct)
    {
        ValidateWeight(weight);
        var reference = await ReferenceAsync(crab, ct);
        var review = await LatestAsync(areaId, crab.Id, lineId, staffId, ct);
        if (reference.Weight is not decimal initial || !IsOutsideRange(initial, weight))
        {
            if (review?.Status is Pending or Approved && !Matches(review, crab, weight, reference))
            {
                // Kết quả mới đã thay thế số cân chờ duyệt hoặc đã duyệt trước đó.
                review.Status = Superseded;
                review.UpdatedAt = DateTime.UtcNow;
                uow.HarvestWeightReviews.Update(review);
            }
            return;
        }
        if (!Matches(review, crab, weight, reference) || review!.Status != Approved)
            throw AppException.Conflict($"Cân nặng cua {crab.Code} vượt ngưỡng. Cần cân lại và được Manager duyệt trước khi chốt.");
    }

    public async Task<IReadOnlyList<HarvestWeightReviewDto>> ListAsync(Guid? area, CancellationToken ct)
    {
        var allowed = await _areas.SelectionAsync(area, ct);
        var pending = (await uow.HarvestWeightReviews.FindAsync(x => x.Status == Pending &&
            (allowed == null || allowed.Contains(x.FarmingAreaId)), ct)).ToList();
        if (pending.Count == 0) return [];
        var staffIds = pending.Select(x => x.SubmittedByUserId).Distinct().ToArray();
        var staff = (await uow.Users.FindAsync(x => staffIds.Contains(x.Id), ct)).ToDictionary(x => x.Id);
        var crabIds = pending.Select(x => x.CrabId).Distinct().ToArray();
        var reviews = (await uow.HarvestWeightReviews.FindAsync(x => crabIds.Contains(x.CrabId)
            && (allowed == null || allowed.Contains(x.FarmingAreaId)), ct))
            .GroupBy(x => (x.FarmingAreaId, x.CrabId, x.AssignmentLineId, x.SubmittedByUserId))
            .Select(g => g.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).First())
            .Where(x => x.Status == Pending).OrderByDescending(x => x.CreatedAt);
        return reviews.Select(x => new HarvestWeightReviewDto(x.Id, x.FarmingAreaId, x.CrabCode,
            x.AssignmentLineId.HasValue, staff.GetValueOrDefault(x.SubmittedByUserId)?.FullName,
            x.ReferenceWeightGram, x.FirstWeightGram, x.ReweighedGram, x.Note, x.CreatedAt)).ToArray();
    }

    public async Task DecideAsync(Guid id, DecideHarvestWeightRequest request, CancellationToken ct)
    {
        var actor = await _areas.CurrentUserAsync(ct) ?? throw AppException.Unauthorized();
        if (actor.Role != UserRole.FarmManager) throw AppException.Forbidden("Chỉ Manager được duyệt cân nặng.");
        var review = await uow.HarvestWeightReviews.GetByIdAsync(id, ct) ?? throw AppException.NotFound("Yêu cầu duyệt");
        await _areas.EnsureAsync(review.FarmingAreaId, manage: false, ct);
        if (review.SubmittedByUserId == actor.Id)
            throw AppException.Forbidden("Không được tự duyệt số cân do chính mình gửi.");
        if (review.Status != Pending ||
            (await LatestAsync(review.FarmingAreaId, review.CrabId, review.AssignmentLineId, review.SubmittedByUserId, ct))?.Id != id)
            throw AppException.Conflict("Yêu cầu đã được xử lý hoặc có số cân mới.");
        var note = request.Note?.Trim();
        if (note?.Length > 1000 || !request.Approved && string.IsNullOrWhiteSpace(note))
            throw AppException.BadRequest("Cần ghi lý do yêu cầu cân lại (tối đa 1.000 ký tự).");
        if (request.Approved)
        {
            var crab = await GetCrabAsync(review.CrabId, review.FarmingAreaId, ct);
            await EnsureAssignmentAsync(review.AssignmentLineId, crab.Id, review.FarmingAreaId, review.SubmittedByUserId, ct);
            if (!Matches(review, crab, review.ReweighedGram, await ReferenceAsync(crab, ct)))
                throw AppException.Conflict("Hộp hoặc cân nặng tham chiếu đã thay đổi. Staff cần gửi lại kết quả.");
        }
        review.Status = request.Approved ? Approved : Reweigh;
        review.ReviewedByUserId = actor.Id;
        review.ReviewedAt = DateTime.UtcNow;
        review.ReviewNote = string.IsNullOrEmpty(note) ? null : note;
        uow.HarvestWeightReviews.Update(review);
        await uow.SaveChangesAsync(ct);
    }
}
