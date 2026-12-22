using CrabSenseBE.Application.DTOs.Farm;

namespace CrabSenseBE.Application.Interfaces;

public interface IAreaGeocoder
{
    Task<AreaGeocodeResult> LookupAsync(string detail, string commune, string province, CancellationToken ct);
    Task<AreaSuggestionResult> SuggestAsync(string input, string commune, string province, CancellationToken ct);
    Task<AreaGeocodeResult> ResolvePlaceAsync(string placeId, string commune, string province, CancellationToken ct);
}
