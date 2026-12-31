using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Application.Services;

internal sealed partial class DashboardActivities
{
    private sealed class VoucherItem
    {
        public Guid VoucherId { get; init; }
        public Guid AreaId { get; init; }
        public Guid BoxId { get; init; }
        public string BoxCode { get; init; } = "";
        public string? CrabCode { get; init; }
        public string? LotCode { get; init; }
        public decimal WeightGram { get; init; }
    }

    // Search and detail both use the voucher's historical box, never the crab's current one.
    private IQueryable<VoucherItem> HarvestItems(DashboardCards cards) =>
        from line in uow.HarvestLines.Query()
        join box in cards.Boxes() on line.BoxId equals (Guid?)box.Id
        where line.Result == "passed"
        select new VoucherItem
        {
            VoucherId = line.HarvestVoucherId, AreaId = box.AreaId, BoxId = box.Id,
            BoxCode = line.BoxCode ?? box.Code, CrabCode = line.CrabCode,
            LotCode = line.LotCode, WeightGram = line.WeightGram
        };

    public async Task<DashboardActivityDetailDto> DetailAsync(Guid? areaId, string category, Guid eventId,
        CancellationToken ct)
    {
        if (!Categories.Contains(category) || eventId == Guid.Empty)
            throw AppException.BadRequest("Hoạt động không hợp lệ.");
        // Apply the feed's complete authorization and eligibility rules before resolving any related data.
        var page = await QueryAsync(areaId, category, 1, null, "all", null, eventId, ct);
        var item = page.Items.SingleOrDefault() ?? throw AppException.NotFound("Activity");
        var detail = new DashboardActivityDetailDto(areaId, item, now);
        switch (category)
        {
            case "devices":
                var device = item.DeviceId!.Value.ToString("N");
                var alerts = await AlertService.Open(uow.Alerts.Query())
                    .Where(a => a.FarmingAreaId == item.AreaId && a.IncidentType == "device_disconnect"
                        && a.SourceType == "Device" && a.SourceId != null &&
                        a.SourceId.ToLower().Replace("-", "") == device)
                    .OrderByDescending(a => a.CreatedAt).Select(a => a.Id).ToListAsync(ct);
                return detail with { Source = "system", RelatedAlertIds = alerts };
            case "care":
                var op = await uow.FarmOperations.Query().Where(o => o.Id == eventId && o.Timestamp == item.OccurredAt)
                    .Select(o => new { o.OperatorId, o.Quantity, o.Unit, o.Source, o.CreatedAt })
                    .SingleOrDefaultAsync(ct) ?? throw AppException.NotFound("Activity");
                return detail with { Source = op.Source, ActorName = await NameAsync(op.OperatorId, ct),
                    Quantity = op.Quantity, Unit = op.Unit, RecordedAt = op.CreatedAt };
            case "stocking":
                var stocking = await (from allocation in uow.CrabBoxAllocations.Query()
                    join crab in uow.Crabs.Query() on allocation.CrabId equals crab.Id
                    where allocation.Id == eventId && allocation.BoxId == item.BoxId && crab.Id == item.CrabId
                    select new { crab.InitialWeightGram, allocation.CreatedAt }).SingleOrDefaultAsync(ct)
                    ?? throw AppException.NotFound("Activity");
                return detail with { Source = "allocation", RecordedAt = stocking.CreatedAt,
                    WeightGram = stocking.InitialWeightGram };
            case "molting":
                var molt = await uow.MoltingRecords.Query()
                    .Where(m => m.Id == eventId && m.CrabId == item.CrabId && !m.IsVoided && m.Result.ToLower() == "success")
                    .Select(m => new { m.Source, m.WeightBeforeGram, m.WeightAfterGram, m.CreatedAt })
                    .SingleOrDefaultAsync(ct) ?? throw AppException.NotFound("Activity");
                return detail with { Source = molt.Source, RecordedAt = molt.CreatedAt,
                    WeightBeforeGram = molt.WeightBeforeGram, WeightAfterGram = molt.WeightAfterGram };
            case "mortality":
                var death = await uow.CrabMortalityRecords.Query()
                    .Where(m => m.Id == eventId && m.CrabId == item.CrabId && m.ConfirmationStatus == "Confirmed")
                    .Select(m => new { m.CreatedAt, m.MortalityDate, m.Cause, m.WeightGram, m.RecordedBy, m.ConfirmedBy, m.ConfirmedAt })
                    .SingleOrDefaultAsync(ct) ?? throw AppException.NotFound("Activity");
                return detail with { Source = "mortality", MortalityDate = death.MortalityDate,
                    Cause = death.Cause.ToString(), WeightGram = death.WeightGram, RecordedAt = death.CreatedAt,
                    ActorName = await NameAsync(death.RecordedBy, ct), ConfirmedAt = death.ConfirmedAt,
                    ConfirmedByName = await NameAsync(death.ConfirmedBy, ct) };
            case "harvest":
                var voucher = await uow.HarvestVouchers.Query()
                    .Where(v => v.Id == eventId && v.FarmingAreaId == item.AreaId && v.Status == HarvestStatus.Completed)
                    .Select(v => new { v.PerformedByUserId, v.ConfirmedByUserId, v.ConfirmedAt, v.CreatedAt, v.HarvestAssignmentId })
                    .SingleOrDefaultAsync(ct) ?? throw AppException.NotFound("Activity");
                var rows = await HarvestItems(new DashboardCards(uow, allowed, now))
                    .Where(l => l.VoucherId == eventId && l.AreaId == item.AreaId)
                    .OrderBy(l => l.BoxCode).ThenBy(l => l.CrabCode)
                    .Select(l => new DashboardHarvestItemDto(l.CrabCode, l.LotCode, l.BoxId, l.BoxCode, l.WeightGram))
                    .ToListAsync(ct);
                return detail with { Source = voucher.HarvestAssignmentId.HasValue ? "harvest-assignment" : "voucher",
                    ActorName = await NameAsync(voucher.PerformedByUserId, ct),
                    ConfirmedByName = await NameAsync(voucher.ConfirmedByUserId, ct),
                    RecordedAt = voucher.CreatedAt, ConfirmedAt = voucher.ConfirmedAt,
                    HarvestItems = rows, ReasonCode = rows.Count == item.CrabCount ? null : "incomplete_lines" };
            default:
                throw AppException.BadRequest("Nhóm hoạt động không hợp lệ.");
        }
    }

    private async Task<string?> NameAsync(Guid? id, CancellationToken ct)
    {
        if (id is null || id == Guid.Empty) return null;
        return await uow.Users.Query().Where(u => u.Id == id)
            .Select(u => u.FullName).SingleOrDefaultAsync(ct);
    }
}
