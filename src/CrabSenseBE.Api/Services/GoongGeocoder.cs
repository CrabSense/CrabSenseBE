using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Application.Interfaces;
using Microsoft.Extensions.Caching.Memory;

namespace CrabSenseBE.Api.Services;

public sealed class GoongGeocoder(HttpClient http, IConfiguration configuration, IMemoryCache cache) : IAreaGeocoder
{
    private readonly string? _key = configuration["Goong:ApiKey"]?.Trim();

    public async Task<AreaSuggestionResult> SuggestAsync(string input, string commune, string province, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(_key)) return new("unconfigured", []);

        var query = Uri.EscapeDataString($"{input}, {commune}, {province}");
        var data = await RequestAsync($"place/autocomplete?input={query}&more_compound=true&limit=10", ct);
        if (data?.Predictions == null) return new("unavailable", []);

        var items = new List<AreaSuggestion>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in data.Predictions)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.Description) || string.IsNullOrWhiteSpace(item.PlaceId)
                || !InLocality(item.Compound, commune, province) || !seen.Add(item.PlaceId)) continue;

            // Keep the place name and street. The form appends the two selected administrative units.
            var parts = item.Description.Normalize().Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var count = parts.Length;
            if (count > 0 && Matches(parts[count - 1], province)) count--;
            if (count > 0 && Matches(parts[count - 1], commune)) count--;
            if (count == 0) continue;

            items.Add(new(item.PlaceId, string.Join(", ", parts, 0, count)));
            if (items.Count == 5) break;
        }
        return new("ok", items);
    }

    public async Task<AreaGeocodeResult> ResolvePlaceAsync(string placeId, string commune, string province, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(_key)) return new("unconfigured");
        var data = await RequestAsync($"place/detail?place_id={Uri.EscapeDataString(placeId)}", ct);
        if (data == null) return new("unavailable");
        if (!InLocality(data.Result?.Compound, commune, province)) return new("notFound");
        return GetPoint(data.Result) is { } point ? new("ok", point) : new("notFound");
    }

    public async Task<AreaGeocodeResult> LookupAsync(string detail, string commune, string province, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(_key)) return new("unconfigured");

        var address = $"{detail}, {commune}, {province}";
        var cacheKey = (nameof(GoongGeocoder), address);
        if (cache.TryGetValue<AreaGeocodeResult>(cacheKey, out var cached) && cached != null) return cached;
        var data = await RequestAsync($"geocode?address={Uri.EscapeDataString(address)}", ct);
        if (data?.Results == null) return new("unavailable");
        foreach (var item in data.Results)
        {
            if (GetPoint(item) is not { } point) continue;
            if (!Matches(item?.Compound?.Province, province) || !Matches(item?.Compound?.Commune, commune)) continue;
            return cache.Set(cacheKey, new AreaGeocodeResult("ok", point), TimeSpan.FromMinutes(2));
        }
        return cache.Set(cacheKey, new AreaGeocodeResult("notFound"), TimeSpan.FromSeconds(30));
    }

    private async Task<GoongResponse?> RequestAsync(string path, CancellationToken ct)
    {
        try
        {
            var url = $"https://rsapi.goong.io/v2/{path}&api_key={Uri.EscapeDataString(_key!)}";
            using var response = await http.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode) return null;
            var data = await response.Content.ReadFromJsonAsync<GoongResponse>(cancellationToken: ct);
            return data?.Status is null or "OK" or "ZERO_RESULTS" ? data : null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
        catch (HttpRequestException) { return null; }
        catch (JsonException) { return null; }
    }

    private static AreaPoint? GetPoint(GeocodeItem? item)
    {
        var point = item?.Geometry?.Location;
        if (point?.Lat is not (>= -90 and <= 90) || point.Lng is not (>= -180 and <= 180)
            || (point.Lat == 0 && point.Lng == 0)) return null;
        return new(point.Lat.Value, point.Lng.Value);
    }

    private static bool InLocality(Compound? unit, string commune, string province) =>
        !string.IsNullOrWhiteSpace(unit?.Commune) && !string.IsNullOrWhiteSpace(unit.Province)
        && Matches(unit.Commune, commune) && Matches(unit.Province, province);

    private static bool Matches(string? returned, string requested)
    {
        if (string.IsNullOrWhiteSpace(returned)) return true;
        static string Normalize(string value)
        {
            var name = value.Trim().Normalize().ToLowerInvariant();
            foreach (var prefix in new[] { "tỉnh ", "thành phố ", "phường ", "xã ", "đặc khu " })
                if (name.StartsWith(prefix, StringComparison.Ordinal)) { name = name[prefix.Length..]; break; }
            return new string(name.Normalize(NormalizationForm.FormD)
                .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && char.IsLetterOrDigit(c))
                .ToArray()).Replace('đ', 'd');
        }
        return Normalize(returned) == Normalize(requested);
    }

    private sealed record GoongResponse(string? Status, GeocodeItem?[]? Results, GeocodeItem? Result, Prediction?[]? Predictions);
    private sealed record Prediction([property: JsonPropertyName("place_id")] string? PlaceId, string? Description, Compound? Compound);
    private sealed record GeocodeItem(Geometry? Geometry, Compound? Compound);
    private sealed record Geometry(Location? Location);
    private sealed record Location(double? Lat, double? Lng);
    private sealed record Compound(string? Commune, string? Province);
}
