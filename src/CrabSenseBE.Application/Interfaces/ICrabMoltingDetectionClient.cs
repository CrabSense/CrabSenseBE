namespace CrabSenseBE.Application.Interfaces;

public sealed record CrabMoltingDetectionResult(
    string Label,
    string PredictedLabel,
    decimal Confidence,
    string ModelVersion,
    string AnnotatedImageUrl);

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
