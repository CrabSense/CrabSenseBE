using System.Text.Json;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Dashboard;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Api.Services;

internal static class DashboardWaterSamples
{
    private static readonly string[] Channels = ["NO2", "NO3", "NH3"];

    internal static async Task<DashboardWaterSample[]> LatestAsync(AppDbContext db, Guid? stationId,
        DateTime now, CancellationToken ct)
    {
        if (stationId == null) return Channels.Select(kind => new DashboardWaterSample(kind, "missing")).ToArray();
        // Latest session per channel, independent of the selected chart range.
        var sessions = await db.WaterBenchEvidence.AsNoTracking()
            .Where(e => e.StationId == stationId && e.Kind == "session" && Channels.Contains(e.Analyte!) &&
                e.CreatedAt <= now && e.KioskReceivedAt <= now)
            .GroupBy(e => e.Analyte)
            .Select(g => g.OrderByDescending(e => e.KioskReceivedAt).ThenByDescending(e => e.Id)
                .Select(e => new { e.Id, e.Analyte, e.KioskReceivedAt, e.BootId, e.FirmwareBatchId, e.FirmwareSessionId }).First()).ToListAsync(ct);
        var ids = sessions.Select(s => s.Id).ToArray();
        var assessments = ids.Length == 0 ? [] : await db.WaterBenchResultAssessments.AsNoTracking()
            .Where(a => ids.Contains(a.SessionEvidenceId) && a.CreatedAt <= now).ToListAsync(ct);
        // Query older reviewed records only for channels whose newest session has no public result.
        var result = Channels.Select(kind =>
        {
            var session = sessions.SingleOrDefault(s => s.Analyte == kind);
            if (session == null) return new DashboardWaterSample(kind, "missing");
            var row = assessments.SingleOrDefault(a => a.SessionEvidenceId == session.Id);
            var item = Sample(kind, session.KioskReceivedAt!.Value, row, now);
            var batch = session.BootId != null && session.FirmwareBatchId != null
                ? $"{stationId}:{session.BootId}:{session.FirmwareBatchId}" : null;
            return item with { SessionId = session.FirmwareSessionId, BatchKey = batch,
                Reason = item.Status == "needs_retest" ? row?.Reason : item.Reason };
        }).ToArray();
        var pending = result.Where(r => r.ReceivedAt.HasValue && r.Status != "published")
            .Select(r => r.Analyte).ToHashSet();
        if (pending.Count == 0) return result;
        var kinds = pending.ToArray();
        var older = from e in db.WaterBenchEvidence.AsNoTracking()
                    join a in db.WaterBenchResultAssessments.AsNoTracking() on e.Id equals a.SessionEvidenceId
                    where e.StationId == stationId && e.Kind == "session" && !ids.Contains(e.Id) &&
                        kinds.Contains(e.Analyte!) && e.KioskReceivedAt <= now && e.CreatedAt <= now &&
                        a.CreatedAt <= now && a.EvidenceJson.Contains("\"publication\"")
                    orderby e.KioskReceivedAt descending, e.Id descending
                    select new { e.Analyte, e.KioskReceivedAt, Row = a };
        await foreach (var prior in older.AsAsyncEnumerable().WithCancellation(ct))
        {
            var kind = prior.Analyte!;
            if (!pending.Contains(kind)) continue;
            var sample = Sample(kind, prior.KioskReceivedAt!.Value, prior.Row, now);
            if (sample.Status != "published") continue;
            var index = Array.IndexOf(Channels, kind);
            result[index] = result[index] with { PreviousPublication =
                new(sample.Value!.Value, sample.Unit!, sample.PublishedAt!.Value) };
            pending.Remove(kind);
            if (pending.Count == 0) break;
        }
        return result;
    }

    // A candidate estimate (even one approved for review) is never a published water result.
    internal static DashboardWaterSample Sample(string kind, DateTime at, WaterBenchResultAssessment? row, DateTime now)
    {
        if (row == null) return new(kind, "pending", at);
        if (row.Status == "needs_retest") return new(kind, "needs_retest", at);
        try
        {
            using var evidence = JsonDocument.Parse(row.EvidenceJson);
            var source = evidence.RootElement.TryGetProperty("source", out var field) ? field.GetString() : null;
            var review = WaterBenchReviewPolicy.Read(row.EvidenceJson, "review");
            var publication = WaterBenchReviewPolicy.Read(row.EvidenceJson, "publication");
            if (review is not { } r) return new(kind, publication == null ? "pending_review" : "unverified", at) { SampleSource = source };
            if (r.GetProperty("assessmentId").GetGuid() != row.Id) return new(kind, "unverified", at);
            var decision = r.GetProperty("decision").GetString();
            if (publication is not { } p)
                return new(kind, decision is "rejected" or "approved" ? decision : "unverified", at)
                {
                    SampleSource = source,
                    Reason = decision == "rejected" && r.TryGetProperty("reason", out var reason) ? reason.GetString() : null
                };
            var unit = p.GetProperty("unit").GetString();
            var value = p.GetProperty("value").GetDecimal();
            var publishedAt = p.GetProperty("publishedAt").GetDateTimeOffset().UtcDateTime;
            if (decision != "approved" || p.GetProperty("assessmentId").GetGuid() != row.Id ||
                p.GetProperty("contract").GetString() != "water-bench-reviewed-publication-v1" ||
                p.GetProperty("reviewSha256").GetString() != WaterBenchAiEvidence.Hash(r.GetRawText()) ||
                p.GetProperty("publicationScope").GetString() != "water_bench_reviewed_record" ||
                p.GetProperty("source").GetString() != "operator_attested_independent_reference" ||
                p.GetProperty("productionSensorPublished").GetBoolean() ||
                value is < 0 or > 10000 || value != r.GetProperty("referenceValue").GetDecimal() ||
                unit != r.GetProperty("referenceUnit").GetString() || unit != row.Unit ||
                !WaterBenchResultPolicy.ValidUnit(kind, unit ?? "") || publishedAt > now || publishedAt < at)
                return new(kind, "unverified", at);
            return new(kind, "published", at, value, unit, publishedAt) { SampleSource = source };
        }
        catch (Exception ex) when (ex is AppException or JsonException or InvalidOperationException
            or FormatException or KeyNotFoundException or OverflowException)
        {
            return new(kind, "unverified", at);
        }
    }
}
