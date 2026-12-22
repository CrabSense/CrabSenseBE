using CrabSenseBE.Api.Services;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Application.Services;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;

namespace CrabSenseBE.UnitTests.Application;

public class GoongGeocoderTests
{
    private sealed class Handler(string json, string path = "/v2/geocode", string query = "91 Trung Kính, Phường Yên Hòa, Thành phố Hà Nội") : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            if (path.EndsWith("autocomplete")) Assert.Contains("more_compound=true", request.RequestUri!.Query);
            Assert.Equal("rsapi.goong.io", request.RequestUri!.Host);
            Assert.Equal(path, request.RequestUri.AbsolutePath);
            Assert.Contains(query, Uri.UnescapeDataString(request.RequestUri.Query));
            return Task.FromResult(new HttpResponseMessage { Content = new StringContent(json) });
        }
    }

    [Theory]
    [InlineData("""{"status":"OK","results":[{"geometry":{"location":{"lat":21.02,"lng":105.79}},"compound":{"province":"Hà Nội","commune":"Yên Hòa"}}]}""", "ok")]
    [InlineData("""{"results":[{"geometry":{"location":{"lat":21.02,"lng":105.79}},"compound":{"province":"Cà Mau"}}]}""", "notFound")]
    [InlineData("""{"results":[{"geometry":{"location":{"lat":21.02,"lng":105.79}},"compound":{"commune":"Ba Đình"}}]}""", "notFound")]
    [InlineData("""{"results":[]}""", "notFound")]
    [InlineData("invalid", "unavailable")]
    public async Task OnlyUseMatchingCoordinates(string json, string expected)
    {
        using var client = new HttpClient(new Handler(json));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = Service(client, cache);
        var result = await service.LookupAsync("91 Trung Kính", "Phường Yên Hòa", "Thành phố Hà Nội", default);
        Assert.Equal(expected, result.Status);
        if (expected == "ok")
        {
            Assert.Equal(21.02, result.Point!.Latitude);
            Assert.Equal(105.79, result.Point.Longitude);
        }
        else Assert.Null(result.Point);
    }

    private static GoongGeocoder Service(HttpClient client, MemoryCache cache)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        config["Goong:ApiKey"] = "unit-test";
        return new GoongGeocoder(client, config, cache);
    }

    [Fact]
    public async Task SuggestionsOnlyIncludeSelectedUnitsAndKeepStreetAddress()
    {
        var handler = new Handler("""
            {"status":"OK","predictions":[
                {"description":"Chợ, Ba Đình, Hà Nội","place_id":"wrong-ward","compound":{"commune":"Ba Đình","province":"Hà Nội"}},
                {"description":"Chợ, Yên Hòa, Cà Mau","place_id":"wrong-city","compound":{"commune":"Yên Hòa","province":"Cà Mau"}},
                {"description":"Chợ","place_id":"missing","compound":{"province":"Hà Nội"}},
                {"description":"Cửa hàng, 91 Trung Kính, Yên Hòa, Hà Nội","place_id":"a","compound":{"commune":"Yên Hòa","province":"Hà Nội"}},
                {"description":"Trùng, Yên Hòa, Hà Nội","place_id":"a","compound":{"commune":"Yên Hòa","province":"Hà Nội"}},
                {"description":"91 Trung Kính, Phường Yên Hòa, Thành phố Hà Nội","place_id":"b","compound":{"commune":"Yên Hòa","province":"Hà Nội"}}
            ]}
            """, "/v2/place/autocomplete", "input=91 tr, Phường Yên Hòa, Thành phố Hà Nội");
        using var client = new HttpClient(handler);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var result = await Service(client, cache).SuggestAsync("91 tr", "Phường Yên Hòa", "Thành phố Hà Nội", default);
        Assert.Equal("ok", result.Status);
        Assert.Collection(result.Items,
            item => Assert.Equal(new AreaSuggestion("a", "Cửa hàng, 91 Trung Kính"), item),
            item => Assert.Equal(new AreaSuggestion("b", "91 Trung Kính"), item));
    }

    [Theory]
    [InlineData("Ba Đình", "Hà Nội", "ok")]
    [InlineData("Ba Đình", "Cà Mau", "notFound")]
    [InlineData("Yên Hòa", "Hà Nội", "notFound")]
    [InlineData("", "Hà Nội", "notFound")]
    public async Task SelectedPlaceUsesExactIdAndChecksBothUnits(string ward, string city, string expected)
    {
        var json = """{"status":"OK","result":{"geometry":{"location":{"lat":21.035,"lng":105.823}},"compound":{"commune":"WARD","province":"CITY"}}}"""
            .Replace("WARD", ward).Replace("CITY", city);
        using var client = new HttpClient(new Handler(json, "/v2/place/detail", "place_id=a+/x="));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var request = new AreaGeocodeRequest("NORTH", "RED_RIVER_DELTA", "01", "00004", "Điểm A", "a+/x=");
        var result = await VietnamAddressCatalog.GeocodeAsync(Service(client, cache), request, default);
        Assert.Equal(expected, result.Status);
        Assert.Equal(expected == "ok" ? new AreaPoint(21.035, 105.823) : null, result.Point);
    }

    [Fact]
    public async Task InvalidAreaOrShortInputStopsBeforeCallingGoong()
    {
        var handler = new Handler("{}");
        using var client = new HttpClient(handler);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = Service(client, cache);
        var request = new AreaGeocodeRequest("NORTH", "RED_RIVER_DELTA", "01", "00004", "X");
        await Assert.ThrowsAsync<AppException>(() => VietnamAddressCatalog.SuggestAsync(service, request, default));
        await Assert.ThrowsAsync<AppException>(() => VietnamAddressCatalog.SuggestAsync(
            service, request with { ProvinceCode = "96", Address = "Ấp 1" }, default));
        Assert.Equal(0, handler.Calls);
    }
}
