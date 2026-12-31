using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Services;

internal static class MoltingEvidence
{
    // A box can be reused. An unlinked historical alert cannot safely inherit its newest photo.
    public static async Task<Dictionary<Guid, string>> ForAlertsAsync(
        IUnitOfWork uow, IEnumerable<Alert> alerts, CancellationToken ct)
    {
        var cases = alerts.Where(a => a.IncidentType == "crab_molting" && a.SourceType == "Box"
            && a.FarmingAreaId.HasValue && a.ReviewCrabId.HasValue && a.ReviewCrabId != Guid.Empty
            && Guid.TryParse(a.SourceId, out var id) && id != Guid.Empty)
            .Select(a => (Alert: a, Box: Guid.Parse(a.SourceId!))).ToArray();
        if (cases.Length == 0) return [];
        var ids = cases.Select(x => x.Box).Distinct().ToArray();
        var from = cases.Min(x => x.Alert.CreatedAt);
        var until = cases.Max(x => x.Alert.CreatedAt) + AiMoltingCycle.Window;
        var detections = await uow.AiDetections.FindAsync(d => d.BoxId.HasValue && ids.Contains(d.BoxId.Value)
            && d.DetectionType == "molt" && d.Status == "completed"
            && d.DetectedAt >= from && d.DetectedAt < until, ct);
        var images = detections.Where(d => !string.IsNullOrWhiteSpace(d.ImagePath)
                && d.ResultJson?.Contains("annotatedImageUrl", StringComparison.Ordinal) == true)
            .ToLookup(d => (d.FarmingAreaId, d.BoxId, d.CrabId));
        Dictionary<Guid, string> urls = [];
        foreach (var (a, box) in cases)
        {
            var end = a.CreatedAt + AiMoltingCycle.Window;
            var match = images[(a.FarmingAreaId, box, a.ReviewCrabId)]
                .Where(d => d.DetectedAt >= a.CreatedAt && d.DetectedAt < end
                    && (!a.ResolvedAt.HasValue || d.DetectedAt <= a.ResolvedAt)
                    && (!a.LastOccurredAt.HasValue || d.DetectedAt <= a.LastOccurredAt))
                .OrderByDescending(d => d.DetectedAt).ThenBy(d => d.Id).FirstOrDefault();
            if (match != null) urls[a.Id] = $"/ai/detections/{match.Id}/image";
        }
        return urls;
    }
}
