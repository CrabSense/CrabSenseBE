namespace CrabSenseBE.Application.DTOs.Dashboard;

public sealed record DashboardWaterDto(Guid FarmingAreaId, string Range, DateTime FromUtc, DateTime ToUtc,
    string StationStatus, DateTime? LastContactUtc, DateTime? FreshUntilUtc,
    IReadOnlyList<DashboardWaterMetric> Metrics, IReadOnlyList<DashboardWaterSample> Samples)
{
    public int ValidMetricCount => Metrics.Count(m => m.Current != null);
    public int EvaluatedMetricCount => Metrics.Count(m => m.Assessment != "unknown");
    public int? OutOfRangeCount => EvaluatedMetricCount == 0 ? null
        : Metrics.Count(m => m.Assessment is "above" or "below");
    public DateTime AsOfUtc => ToUtc;
    public string ScopeVersion => $"area:{FarmingAreaId:D}";
    public DateTime? SourceUpdatedAtUtc => Metrics.Max(metric => metric.LastValidMeasuredAt);
    public IReadOnlyList<string> MissingFields => Metrics.Where(m => m.Current == null).Select(m => m.Kind).ToArray();
    public string DataStatus => Metrics.All(m => m.Current != null) ? "ready"
        : Metrics.Any(m => m.Current != null) ? "partial"
        : Metrics.Any(m => m.Status == "stale") ? "stale" : "empty";
}

public sealed record DashboardWaterMetric(string Kind, string Unit, string Source, string Status,
    decimal? Current, DateTime? MeasuredAt, decimal? Change, decimal? Minimum, decimal? Maximum,
    decimal? Lower, decimal? Upper, IReadOnlyList<DashboardWaterPoint> Points)
{
    public bool IsFieldEstimate { get; init; }
    public DateTime? ReferenceAtUtc { get; init; }
    public Guid? SourceId { get; init; }
    public string? SensorCode { get; init; }
    public string ConnectionStatus { get; init; } = "unknown";
    public string? ReasonCode { get; init; }
    public DateTime? LastValidMeasuredAt { get; init; }
    public DateTime? LastReceivedAt { get; init; }
    public DateTime? FreshUntilUtc { get; init; }
    public string ThresholdStatus { get; init; } = "missing";
    public string? ThresholdSource { get; init; }
    public string Assessment => IsFieldEstimate || Current == null || ThresholdStatus != "configured" ? "unknown"
        : Current < Lower ? "below" : Current > Upper ? "above" : "within";
    public IReadOnlyList<Guid> RelatedAlertIds { get; init; } = [];
    public int RelatedAlertCount => RelatedAlertIds.Count;
}

public sealed record DashboardWaterPoint(DateTime At, decimal? Value);
public sealed record DashboardWaterPublication(decimal Value, string Unit, DateTime PublishedAt);
public sealed record DashboardWaterSample(string Analyte, string Status, DateTime? ReceivedAt = null,
    decimal? Value = null, string? Unit = null, DateTime? PublishedAt = null)
{
    // Kiosk receipt and firmware uptime cannot establish a wall-clock collection time.
    public DateTime? SampleAt { get; init; }
    public string? SampleSource { get; init; }
    public string? SessionId { get; init; }
    public string? BatchKey { get; init; }
    public string? Reason { get; init; }
    public DashboardWaterPublication? PreviousPublication { get; init; }
}
