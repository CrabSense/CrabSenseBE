namespace CrabSenseBE.Application.Interfaces;

public sealed record CrabMoltingDetectionResult(
    string Label,
    string PredictedLabel,
    decimal Confidence,
    string ModelVersion,
    string AnnotatedImageUrl,
    int ObjectCount,
    decimal? ClassifierMoltProbability,
    decimal? FusedMoltProbability,
    IReadOnlyList<CrabMoltingObjectDetection> Detections);

public sealed record CrabMoltingObjectDetection(
    string ClassName,
    decimal Confidence,
    double[] Xyxy);

public interface ICrabMoltingDetectionClient
{
    Task<CrabMoltingDetectionResult> DetectAsync(
        Stream image,
        string fileName,
        string contentType,
        CancellationToken ct = default);

    Task<byte[]> GetAnnotationAsync(
        string annotatedImageUrl,
        CancellationToken ct = default);
}
