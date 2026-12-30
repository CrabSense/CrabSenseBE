using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Api.Services;

// Only actual firmware readings. Raw ADC, RTD and pump calibration flags are not sensor values.
internal sealed record BenchReading(DateTime At, decimal? Temperature, decimal? Ph, decimal? Tds)
{
    public decimal? Value(string kind) => kind switch
    {
        "temperature" => Temperature, "ph" => Ph, "tds" => Tds, _ => null
    };

    [JsonIgnore]
    public bool HasValue => Temperature != null || Ph != null || Tds != null;
}

internal sealed record BenchState(string Status, BenchReading? Reading = null, DateTime? FreshUntil = null,
    string? TemperatureError = null, string? PhError = null, string? TdsError = null)
{
    internal string? Error(string kind) => kind switch
    {
        "temperature" => TemperatureError, "ph" => PhError, _ => TdsError
    };
}

internal static class WaterBenchTelemetry
{
    private const string Contract = "water-bench-ras-v1";
    internal const string Observation = "telemetry_observation";
    private sealed record Stored(string Contract, Guid AreaId, Guid StationId, BenchReading Reading);

    private static JsonElement Field(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var field) ? field : default;

    private static string? Text(JsonElement element, string name) =>
        Field(element, name) is { ValueKind: JsonValueKind.String } field ? field.GetString() : null;

    private static decimal? Number(JsonElement element, string name, decimal min, decimal max)
    {
        var field = Field(element, name);
        var raw = field.ValueKind == JsonValueKind.Number ? field.GetRawText() : Text(element, name);
        return decimal.TryParse(raw, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out var value) && value >= min && value <= max ? value : null;
    }

    internal static BenchState Read(WaterBenchStation station, WaterBenchControlSnapshot? snapshot, DateTime now)
    {
        if (snapshot == null) return new("unobserved");
        if (snapshot.StationId != station.Id || station.RevokedAt != null ||
            !WaterBenchOperatorPolicy.Fresh(snapshot, station.ConfigurationVersion, now))
            return new("stale");
        try
        {
            using var doc = JsonDocument.Parse(snapshot.StatusJson);
            var status = doc.RootElement;
            var fields = Field(status, "telemetry");
            if (Text(fields, "link") == "0" || Field(status, "identified").ValueKind == JsonValueKind.False)
                return new("disconnected");
            if (Field(status, "identified").ValueKind != JsonValueKind.True ||
                Field(status, "sensorDiagnosticsOnly").ValueKind == JsonValueKind.True ||
                Text(Field(status, "master"), "hardwareId") != station.MasterHardwareId ||
                Text(Field(status, "slave"), "hardwareId") != station.SlaveHardwareId ||
                snapshot.ConnectionId == Guid.Empty || !Guid.TryParse(Text(status, "connection"), out var id) ||
                id != snapshot.ConnectionId || Text(fields, "link") != "1")
                return new("unverified");
            var stamp = Field(status, "telemetryReceivedAt");
            if (stamp.ValueKind != JsonValueKind.String || !stamp.TryGetDateTimeOffset(out var time) ||
                !stamp.TryGetDateTime(out var timestamp) || timestamp.Kind == DateTimeKind.Unspecified)
                return new("unverified");
            // PostgreSQL timestamps keep microseconds. Match the JSON timestamp to the indexed value.
            var at = time.UtcDateTime.AddTicks(-(time.Ticks % TimeSpan.TicksPerMicrosecond));
            var until = new[] { at, snapshot.ObservedAt, snapshot.ReceivedAt }.Min() + WaterBenchOperatorPolicy.SnapshotMaxAge;
            if (at > now || at > snapshot.ObservedAt.AddSeconds(1) || until <= now)
                return new("stale");
            var temp = Number(fields, "temp_c", -10, 60);
            var ph = Number(fields, "ph", 0, 14);
            var tds = temp is >= 0 and <= 50 && Text(fields, "tds") == null
                ? Number(fields, "tds_ppm", 0, 1000) : null;
            static string? Error(decimal? value, string? raw) => value != null ? null : raw switch
            {
                "UNCALIBRATED_OR_INVALID" => "uncalibrated_or_invalid",
                "OUT_OF_RANGE" => "out_of_range",
                _ => "invalid_reading"
            };
            return new("connected", new(at, temp, ph, tds), until,
                Error(temp, Text(fields, "temp_c")), Error(ph, Text(fields, "ph")),
                temp is not (>= 0 and <= 50) ? "temperature_required" : Error(tds, Text(fields, "tds")));
        }
        catch (JsonException) { return new("unverified"); }
    }

    // Called inside the authenticated station lock. The existing immutable evidence store
    // keeps the first usable read per UTC minute, independent of Dashboard traffic.
    internal static async Task RecordAsync(AppDbContext db, Guid area, WaterBenchStation station,
        WaterBenchControlSnapshot snapshot, DateTime now, CancellationToken ct, BenchReading? previous = null)
    {
        if (Read(station, snapshot, now).Reading is not { HasValue: true } reading) return;
        var minute = reading.At.Ticks / TimeSpan.TicksPerMinute;
        if (previous is { HasValue: true } && previous.At.Ticks / TimeSpan.TicksPerMinute == minute)
            return;
        var key = FormattableString.Invariant($"{Contract}:{station.Id:N}:{area:N}:{minute}");
        var eventId = Guid.ParseExact(WaterBenchAuditPolicy.Hash(key)[..32], "N");
        if (await db.WaterBenchEvidence.AnyAsync(e => e.StationId == station.Id && e.EventId == eventId, ct))
            return;
        var payload = JsonSerializer.Serialize(new Stored(Contract, area, station.Id, reading));
        db.WaterBenchEvidence.Add(new WaterBenchEvidence
        {
            StationId = station.Id, EventId = eventId, ConnectionId = snapshot.ConnectionId,
            Kind = Observation, BootId = snapshot.BootId, KioskReceivedAt = reading.At,
            PayloadJson = payload, PayloadSha256 = WaterBenchAuditPolicy.Hash(payload)
        });
    }

    internal static BenchReading? Restore(Guid area, Guid station, DateTime? at, string json, string digest)
    {
        if (WaterBenchAuditPolicy.Hash(json) != digest) return null;
        try
        {
            var row = JsonSerializer.Deserialize<Stored>(json);
            return row is { Contract: Contract, Reading.HasValue: true } && row.AreaId == area &&
                row.StationId == station && row.Reading.At == at ? row.Reading : null;
        }
        catch (JsonException) { return null; }
    }
}
