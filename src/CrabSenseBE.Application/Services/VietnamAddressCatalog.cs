using System.Text.Json;
using System.Text.Json.Serialization;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Application.Interfaces;

namespace CrabSenseBE.Application.Services;

public sealed record Commune(string Code, string Name, string Type);
public sealed record Province(string Code, string Name, string Type, IReadOnlyList<Commune> Communes);
public sealed record SubRegion(string Code, string Name, IReadOnlyList<Province> Provinces);
public sealed record Region(string Code, string Name,
    [property: JsonPropertyName("sub_regions")] IReadOnlyList<SubRegion> SubRegions);

public static class VietnamAddressCatalog
{
    internal sealed record AddressPath(string RegionCode, string SubRegionCode, string SubRegionName,
        string ProvinceCode, string CommuneCode, string ProvinceName, string CommuneName);

    public static IReadOnlyList<Region> Regions { get; } = LoadRegions();
    private static readonly Dictionary<string, AddressPath> ByCommune = Regions
        .SelectMany(r => r.SubRegions.SelectMany(s => s.Provinces.SelectMany(p => p.Communes.Select(c =>
            new AddressPath(r.Code, s.Code, s.Name, p.Code, c.Code, p.Name, c.Name)))))
        .ToDictionary(path => path.CommuneCode, StringComparer.Ordinal);

    private static IReadOnlyList<Region> LoadRegions()
    {
        using var stream = typeof(VietnamAddressCatalog).Assembly.GetManifestResourceStream("CrabSense.Vietnam.json")
            ?? throw new InvalidOperationException("Missing Vietnam address catalog.");
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.GetProperty("regions").Deserialize<Region[]>(new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidOperationException("Invalid Vietnam address catalog.");
    }

    internal static AddressPath? Find(string? communeCode) =>
        communeCode is null ? null : ByCommune.GetValueOrDefault(communeCode);

    public static Task<AreaGeocodeResult> GeocodeAsync(IAreaGeocoder geocoder, AreaGeocodeRequest request, CancellationToken ct)
    {
        var (path, detail) = RequireAddress(request.RegionCode, request.SubRegionCode,
            request.ProvinceCode, request.CommuneCode, request.Address);
        if (request.PlaceId == null)
            return geocoder.LookupAsync(detail, path.CommuneName, path.ProvinceName, ct);

        if (string.IsNullOrWhiteSpace(request.PlaceId) || request.PlaceId.Length > 2048)
            throw AppException.BadRequest("Mã địa điểm không hợp lệ.");
        return geocoder.ResolvePlaceAsync(request.PlaceId.Trim(), path.CommuneName, path.ProvinceName, ct);
    }

    public static Task<AreaSuggestionResult> SuggestAsync(IAreaGeocoder geocoder, AreaGeocodeRequest request, CancellationToken ct)
    {
        var (path, input) = RequireAddress(request.RegionCode, request.SubRegionCode,
            request.ProvinceCode, request.CommuneCode, request.Address);
        if (input.Length is < 2 or > 250)
            throw AppException.BadRequest("Nhập từ 2 đến 250 ký tự để tìm địa chỉ.");
        return geocoder.SuggestAsync(input, path.CommuneName, path.ProvinceName, ct);
    }

    internal static (AddressPath Path, string Detail) RequireAddress(
        string? region, string? subRegion, string? province, string? commune, string? address)
    {
        if (string.IsNullOrWhiteSpace(region) || string.IsNullOrWhiteSpace(subRegion)
            || string.IsNullOrWhiteSpace(province) || string.IsNullOrWhiteSpace(commune))
            throw AppException.BadRequest("Vui lòng chọn đủ miền, vùng, tỉnh/thành phố và xã/phường/đặc khu.");

        var path = Find(commune);
        if (path is null || path.ProvinceCode != province || path.SubRegionCode != subRegion || path.RegionCode != region)
            throw AppException.BadRequest("Đơn vị hành chính không khớp với miền, vùng hoặc tỉnh/thành phố đã chọn.");
        if (string.IsNullOrWhiteSpace(address))
            throw AppException.BadRequest("Vui lòng nhập địa chỉ chi tiết.");

        return (path, address.Trim());
    }
}
