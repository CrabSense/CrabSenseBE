using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Common;

internal static class FrozenInboundDeadline
{
    public static DateTime Calculate(HarvestVoucher voucher, IEnumerable<HarvestLine> lines,
        IReadOnlyDictionary<Guid, DateTime?> assignmentDeadlines) =>
        lines.Select(line =>
                (line.HarvestAssignmentLineId is Guid id ? assignmentDeadlines.GetValueOrDefault(id) : null)
                ?? (line.HarvestedAt ?? voucher.HarvestDate).Add(AiMoltingCycle.Window))
            .DefaultIfEmpty(voucher.HarvestDate.Add(AiMoltingCycle.Window)).Min();

    public static bool IsLate(DateTime submittedAt, DateTime deadline) => submittedAt > deadline;

    public static async Task<Dictionary<Guid, DateTime?>> AssignmentDeadlinesAsync(
        IUnitOfWork uow, IEnumerable<HarvestLine> lines, CancellationToken ct)
    {
        var ids = lines.Select(line => line.HarvestAssignmentLineId).OfType<Guid>().Distinct().ToArray();
        if (ids.Length == 0) return [];
        return (await uow.HarvestAssignmentLines.FindAsync(line => ids.Contains(line.Id), ct))
            .ToDictionary(line => line.Id, line => line.MoltDeadlineUtc);
    }
}
