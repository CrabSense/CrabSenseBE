using System.Text.Json;
using CrabSenseBE.Api.Services;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace CrabSenseBE.UnitTests.Api;

public sealed class DashboardWaterTests
{
    [Fact]
    public async Task FieldReadingsAreScopedAndNeverCountAsVerifiedThresholds()
    {
        await using var db = Database();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var area = Guid.NewGuid();
        var kiosk = new FarmKiosk { FarmingAreaId = area };
        var station = Station(kiosk.Id);
        var now = DateTime.UtcNow.AddSeconds(-1);
        WaterBenchFieldReading Field(DateTime at, decimal ph) => new()
        {
            AreaId=area, StationId=station.Id, Peer=station.SlaveHardwareId, ReferenceAt=now.AddHours(-1),
            MeasuredAt=at, ReceivedAt=at, MinuteUtc=at.AddTicks(-(at.Ticks%TimeSpan.TicksPerMinute)),
            Ph=ph, TdsPpm=23.1m, TemperatureC=29.8m
        };
        var latest = Field(now,7.45m);
        db.AddRange(kiosk, station, latest, Field(now.AddMinutes(-1),7.4m),
            new AlertThreshold { FarmingAreaId=area, SensorType="pH", MinValue=8, MaxValue=9 });
        await db.SaveChangesAsync();
        var reader = new DashboardWaterQuality(db,cache);
        var result = await reader.ReadAsync(area,"1h",default);
        Assert.Equal(3,result.ValidMetricCount);
        Assert.Null(result.OutOfRangeCount);
        Assert.All(result.Metrics, m=>Assert.True(m.IsFieldEstimate));
        Assert.Equal(7.45m,result.Metrics[1].Current);
        Assert.Equal(2,result.Metrics[1].Points.Count);
        var live = await reader.ReadAsync(area, "1h", default, liveOnly: true);
        Assert.Empty(live.Samples);
        Assert.Equal(result.Metrics.Select(m => m.Current), live.Metrics.Select(m => m.Current));
        Assert.All(live.Metrics, m => Assert.Equal(m.Current, Assert.Single(m.Points).Value));
        Assert.Equal("stale",DashboardWaterQuality.FieldState(latest,now.AddSeconds(15)).Status);
        Assert.Equal(0,(await reader.ReadAsync(Guid.NewGuid(),"1h",default)).ValidMetricCount);
        latest.MeasuredAt=now.AddSeconds(-20);
        await db.SaveChangesAsync();
        var expired=await reader.ReadAsync(area,"1h",default);
        Assert.All(expired.Metrics,m=>Assert.Null(m.Current));
        Assert.NotEmpty(expired.Metrics[0].Points);
        var stale = await reader.ReadAsync(area, "1h", default, liveOnly: true);
        Assert.All(stale.Metrics, m => { Assert.Null(m.Current); Assert.Empty(m.Points); });
    }

    private static AppDbContext Database() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private static WaterBenchStation Station(Guid kiosk) => new()
    {
        KioskId = kiosk, MasterHardwareId = "abcd12340000", SlaveHardwareId = "abcd12340001",
        ConfigurationVersion = 2
    };

    private static WaterBenchControlSnapshot Snapshot(WaterBenchStation station, DateTime at,
        string temp = "28.50", string ph = "8.100", string tds = "450.0", string link = "1")
    {
        var id = Guid.NewGuid();
        return new()
        {
            StationId = station.Id, ObservedAt = at, ReceivedAt = at, ConnectionId = id,
            ConfigurationVersion = station.ConfigurationVersion,
            StatusJson = JsonSerializer.Serialize(new
            {
                connection = id, identified = true, master = new { hardwareId = station.MasterHardwareId },
                slave = new { hardwareId = station.SlaveHardwareId }, telemetryReceivedAt = at,
                telemetry = new { link, temp_c = temp, ph, tds_ppm = tds, ads1_pin_v = "1.234" }
            })
        };
    }

    [Fact]
    public void Freshness_and_firmware_rules_are_independent_for_each_channel()
    {
        var station = Station(Guid.NewGuid());
        var now = DateTime.UtcNow;
        var snap = Snapshot(station, now, "INVALID", "0", "12");
        var state = WaterBenchTelemetry.Read(station, snap, now);
        Assert.Equal(0m, state.Reading!.Ph);
        Assert.Null(state.Reading.Temperature);
        Assert.Null(state.Reading.Tds);
        Assert.Equal("temperature_required", state.TdsError);
        Assert.Equal("invalid_reading", state.TemperatureError);
        Assert.Null(WaterBenchTelemetry.Read(station, snap, now.AddSeconds(16)).Reading);
        snap.ReceivedAt = snap.ObservedAt = now.AddSeconds(20);
        Assert.Null(WaterBenchTelemetry.Read(station, snap, snap.ReceivedAt).Reading);
        Assert.Null(WaterBenchTelemetry.Read(station, Snapshot(station, now, link: "0"), now).Reading);
        var invalid = Snapshot(station, now, "20", "UNCALIBRATED_OR_INVALID", "1001");
        var reading = WaterBenchTelemetry.Read(station, invalid, now).Reading!;
        Assert.Equal(20m, reading.Temperature);
        Assert.Null(reading.Ph);
        Assert.Equal("uncalibrated_or_invalid", WaterBenchTelemetry.Read(station, invalid, now).PhError);
        Assert.Null(reading.Tds);
        station.SlaveHardwareId = "000000000000";
        Assert.Null(WaterBenchTelemetry.Read(station, invalid, now).Reading);
    }

    [Fact]
    public async Task Authenticated_history_is_deduplicated_scoped_and_never_reused_as_live()
    {
        await using var db = Database();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var area = Guid.NewGuid();
        var kiosk = new FarmKiosk { FarmingAreaId = area };
        var station = Station(kiosk.Id);
        var now = DateTime.UtcNow;
        var at = now.AddMinutes(-30).AddTicks(9 - now.Ticks % 10);
        var earlier = Snapshot(station, at, "27.25");
        var live = Snapshot(station, now);
        db.AddRange(kiosk, station, live,
            new AlertThreshold { FarmingAreaId = area, SensorType = "pH", MinValue = 7, MaxValue = 9 },
            new AlertThreshold { FarmingAreaId = Guid.NewGuid(), SensorType = "pH", MinValue = 5, MaxValue = 11 });
        await WaterBenchTelemetry.RecordAsync(db, area, station, earlier, at, default);
        await db.SaveChangesAsync();
        await WaterBenchTelemetry.RecordAsync(db, area, station, earlier, at, default);
        await WaterBenchTelemetry.RecordAsync(db, area, station, Snapshot(station, now, link: "0"), now, default);
        await db.SaveChangesAsync();
        var stored = Assert.Single(db.WaterBenchEvidence);
        Assert.Equal(at.AddTicks(-9), stored.KioskReceivedAt);
        Assert.NotNull(WaterBenchTelemetry.Restore(area, station.Id, stored.KioskReceivedAt, stored.PayloadJson, stored.PayloadSha256));
        Assert.Null(WaterBenchTelemetry.Restore(Guid.NewGuid(), station.Id, stored.KioskReceivedAt, stored.PayloadJson, stored.PayloadSha256));
        Assert.Null(WaterBenchTelemetry.Restore(area, station.Id, stored.KioskReceivedAt, stored.PayloadJson + " ", stored.PayloadSha256));
        var reader = new DashboardWaterQuality(db, cache);
        var dto = await reader.ReadAsync(area, "1h", default);
        var temp = dto.Metrics[0];
        Assert.Equal(28.5m, temp.Current);
        Assert.Equal(1.25m, temp.Change);
        Assert.Equal(27.25m, temp.Minimum);
        Assert.Equal(28.5m, temp.Maximum);
        Assert.Equal(3, temp.Points.Count);
        Assert.Null(temp.Points[1].Value);
        Assert.Equal(7m, dto.Metrics[1].Lower);
        Assert.Equal(450m, dto.Metrics[2].Current);
        live.ObservedAt = now.AddMinutes(-2);
        await db.SaveChangesAsync();
        dto = await reader.ReadAsync(area, "1h", default);
        Assert.Equal("stale", dto.StationStatus);
        Assert.Null(dto.Metrics[0].Current);
        Assert.Single(dto.Metrics[0].Points);
        Assert.All((await reader.ReadAsync(Guid.NewGuid(), "7d", default)).Metrics, m => Assert.Empty(m.Points));
    }

    [Fact]
    public void Week_chart_reduces_dense_data_keeps_extremes_and_excludes_out_of_window_readings()
    {
        var end = DateTime.UtcNow;
        var start = end.AddDays(-7);
        var readings = Enumerable.Range(0, 10081).Select(i => new DashboardWaterQuality.Reading(
            start.AddMinutes(i), i == 5 ? 30 : 25, i == 5 ? 30 : 25, i == 5 ? 30 : 25)).ToList();
        readings.Add(new(start.AddTicks(-1), 45, 45, 45));
        readings.Add(new(end.AddTicks(1), 50, 50, 50));
        var metric = DashboardWaterQuality.Summarize("temperature", "°C", "waterbench", "live",
            end, 20, 32, start, end, readings);
        Assert.InRange(metric.Points.Count, 2, 122);
        Assert.Equal(start, metric.Points[0].At);
        Assert.Equal(30m, metric.Maximum);
        Assert.Equal(25m, metric.Minimum);
        Assert.Equal(0m, metric.Change);
        Assert.Equal(end, metric.Points[^1].At);
    }

    [Fact]
    public async Task Latest_session_shows_pending_without_reusing_an_older_estimate()
    {
        await using var db = Database();
        var stationId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var previous = new WaterBenchEvidence { Kind = "session", StationId = stationId, Analyte = "NO2",
            KioskReceivedAt = now.AddDays(-2) };
        var latest = new WaterBenchEvidence { Kind = "session", StationId = stationId, Analyte = "NO2",
            KioskReceivedAt = now.AddDays(-1) };
        db.AddRange(previous, latest, new WaterBenchResultAssessment { SessionEvidenceId = previous.Id, Status = "needs_retest" },
            new WaterBenchEvidence { Kind = "session", StationId = Guid.NewGuid(), Analyte = "NO3", KioskReceivedAt = now });
        await db.SaveChangesAsync();
        var samples = await DashboardWaterSamples.LatestAsync(db, stationId, DateTime.UtcNow, default);
        Assert.Equal("pending", samples[0].Status);
        Assert.Equal(latest.KioskReceivedAt, samples[0].ReceivedAt);
        Assert.Null(samples[0].SampleAt);
        Assert.Equal("missing", samples[1].Status);
    }

    [Fact]
    public async Task Ras_uses_one_matching_area_sensor_and_rejects_backfill_and_moved_rows()
    {
        await using var db = Database();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var area = Guid.NewGuid();
        var sensor = new Sensor { FarmingAreaId = area, SensorType = "TDS", Unit = "ppm" };
        var time = DateTime.UtcNow.AddMinutes(-1);
        sensor.LastSeenAt = time;
        WaterMeasurement At(decimal value) => new() { SensorId = sensor.Id, ObservedAreaId = area,
            Unit = "ppm", ObservedSensorType = "TDS", DataQuality = "Realtime", MeasuredAt = time, ReceivedAt = time, Value = value };
        var bad = At(999); bad.MeasuredAt = time.AddSeconds(-1); bad.DataQuality = "Backfill";
        var moved = At(888); moved.MeasuredAt = time.AddSeconds(-1); moved.ObservedAreaId = Guid.NewGuid();
        var row = At(777); row.MeasuredAt = time.AddSeconds(-1); row.ObservedRowId = Guid.NewGuid();
        db.AddRange(sensor, At(0), bad, moved, row);
        await db.SaveChangesAsync();
        var reader = new DashboardWaterQuality(db, cache);
        var metric = (await reader.ReadAsync(area, "24h", default)).Metrics[2];
        Assert.Equal(0m, metric.Current);
        Assert.Equal(0m, metric.Maximum);
        Assert.Null(metric.Change);
        db.Add(new Sensor { FarmingAreaId = area, SensorType = "tds", Unit = "ppm" });
        await db.SaveChangesAsync();
        Assert.Equal("ambiguous", (await reader.ReadAsync(area, "24h", default)).Metrics[2].Status);
    }

    [Fact]
    public void Only_published_reference_can_supply_chemistry_and_exact_unit_is_retained()
    {
        var at = DateTime.UtcNow;
        var result = new WaterBenchResultAssessment { CandidateValue = 123, Unit = "mg/L NH4", Status = "estimate_review_required" };
        var review = JsonSerializer.SerializeToElement(new { assessmentId = result.Id, decision = "approved",
            referenceValue = 0.25m, referenceUnit = result.Unit });
        result.EvidenceJson = WaterBenchReviewPolicy.Append("{}", "review", review);
        Assert.Null(DashboardWaterSamples.Sample("NH3", at, result, at).Value);
        var publication = JsonSerializer.SerializeToElement(new { contract = "water-bench-reviewed-publication-v1",
            assessmentId = result.Id, reviewSha256 = WaterBenchAiEvidence.Hash(review.GetRawText()), publishedAt = at,
            value = 0.25m, unit = result.Unit, source = "operator_attested_independent_reference",
            publicationScope = "water_bench_reviewed_record", productionSensorPublished = false });
        result.EvidenceJson = WaterBenchReviewPolicy.Append(result.EvidenceJson, "publication", publication);
        var channel = DashboardWaterSamples.Sample("NH3", at, result, at);
        Assert.Equal(0.25m, channel.Value);
        Assert.Equal("mg/L NH4", channel.Unit);
        Assert.Null(DashboardWaterSamples.Sample("NO3", at, result, at).Value);
        result.EvidenceJson = result.EvidenceJson.Replace("0.25", "0.26");
        Assert.Null(DashboardWaterSamples.Sample("NH3", at, result, at).Value);
    }

    [Fact]
    public async Task Endpoint_requires_one_assigned_area_and_admin_role_in_token_and_database()
    {
        await using var db = Database();
        var admin = new AppUser { Role = UserRole.FarmAdministrator, IsActive = true };
        var area = new FarmingArea { Code = "A", Administrators = { admin } };
        db.AddRange(admin, area);
        await db.SaveChangesAsync();
        await using var api = PermissionApiFactory.Create(s =>
        {
            s.AddMemoryCache();
            s.AddSingleton(db);
            s.AddSingleton<IUnitOfWork>(new UnitOfWork(db));
        });
        const string path = "/api/dashboard/water-quality";
        var url = $"{path}?farmingAreaId={area.Id}";
        async Task<int> Code(string address, string role = AppRoles.FarmAdministrator)
        {
            using var response = await api.SendAsync(role, admin.Id, HttpMethod.Get, address);
            return (int)response.StatusCode;
        }
        Assert.Equal(400, await Code(path));
        Assert.Equal(403, await Code($"{path}?farmingAreaId={Guid.NewGuid()}"));
        Assert.Equal(400, await Code(url + "&range=30d"));
        foreach (var range in new[] { "1h", "6h", "24h", "7d" }) Assert.Equal(200, await Code(url + "&range=" + range));
        foreach (var role in new[] { AppRoles.FarmManager, AppRoles.FarmStaff, AppRoles.SystemAdministrator })
            Assert.Equal(403, await Code(url, role));
        admin.Role = UserRole.FarmStaff;
        await db.SaveChangesAsync();
        Assert.Equal(403, await Code(url));
    }

    [Fact]
    public async Task Stale_station_retains_last_qualified_time_outside_range_without_mixing_sources()
    {
        await using var db = Database();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var area = Guid.NewGuid();
        var kiosk = new FarmKiosk { FarmingAreaId = area };
        var station = Station(kiosk.Id);
        var at = DateTime.UtcNow.AddHours(-3);
        var snap = Snapshot(station, at);
        var ras = new Sensor { FarmingAreaId = area, SensorType = "pH", Unit = "pH", LastSeenAt = DateTime.UtcNow };
        db.AddRange(kiosk, station, snap, ras, new WaterMeasurement { SensorId = ras.Id, ObservedAreaId = area,
            Unit = "pH", ObservedSensorType = "pH", DataQuality = "Realtime", MeasuredAt = DateTime.UtcNow.AddMinutes(-1),
            ReceivedAt = DateTime.UtcNow, Value = 7.6m });
        await WaterBenchTelemetry.RecordAsync(db, area, station, snap, at, default);
        await db.SaveChangesAsync();
        var dto = await new DashboardWaterQuality(db, cache).ReadAsync(area, "1h", default);
        Assert.Equal(0, dto.ValidMetricCount);
        Assert.Null(dto.OutOfRangeCount);
        Assert.All(dto.Metrics, m =>
        {
            Assert.Equal(station.Id, m.SourceId);
            Assert.Equal("stale", m.Status);
            Assert.Equal("unknown", m.Assessment);
            Assert.Equal(at.AddTicks(-(at.Ticks % 10)), m.LastValidMeasuredAt);
            Assert.Empty(m.Points);
            Assert.Null(m.Current);
        });
    }

    [Fact]
    public async Task Bench_thresholds_are_scoped_and_ambiguous_limits_do_not_count_as_normal()
    {
        await using var db = Database();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var area = Guid.NewGuid();
        var kiosk = new FarmKiosk { FarmingAreaId = area };
        var station = Station(kiosk.Id);
        db.AddRange(kiosk, station, Snapshot(station, DateTime.UtcNow, "30.60"),
            new AlertThreshold { FarmingAreaId = area, SensorType = "Temperature", MinValue = 26, MaxValue = 30 },
            new AlertThreshold { FarmingAreaId = area, SensorType = "ph", MinValue = 7, MaxValue = 9 },
            new AlertThreshold { FarmingAreaId = area, SensorType = "ph", MinValue = 6, MaxValue = 10 });
        await db.SaveChangesAsync();
        var dto = await new DashboardWaterQuality(db, cache).ReadAsync(area, "6h", default);
        Assert.Equal(3, dto.ValidMetricCount);
        Assert.Equal(1, dto.EvaluatedMetricCount);
        Assert.Equal(1, dto.OutOfRangeCount);
        Assert.Equal("above", dto.Metrics[0].Assessment);
        Assert.Equal("ambiguous", dto.Metrics[1].ThresholdStatus);
        Assert.Equal("missing", dto.Metrics[2].ThresholdStatus);
        Assert.Equal("unknown", dto.Metrics[2].Assessment);
    }

    [Fact]
    public async Task Ras_rejects_ppt_backfill_and_current_sensor_fault_and_only_links_verified_area_alerts()
    {
        await using var db = Database();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var area = Guid.NewGuid();
        var at = DateTime.UtcNow.AddSeconds(-4);
        var sensor = new Sensor { FarmingAreaId = area, SensorType = "temperature", Unit = "C", LastSeenAt = at };
        WaterMeasurement Row(DateTime time) => new() { SensorId = sensor.Id, ObservedAreaId = area, Unit = "C",
            ObservedSensorType = "temperature", DataQuality = "Realtime", MeasuredAt = time, ReceivedAt = time, Value = 25m };
        var other = new Alert { SensorId = sensor.Id, FarmingAreaId = Guid.NewGuid(), IncidentType = "threshold_violation" };
        db.AddRange(sensor, Row(at), other, new Sensor { FarmingAreaId = area, SensorType = "tds", Unit = "ppt" });
        await db.SaveChangesAsync();
        var service = new DashboardWaterQuality(db, cache);
        var dto = await service.ReadAsync(area, "1h", default);
        Assert.Equal("°C", dto.Metrics[0].Unit);
        Assert.Equal(25m, dto.Metrics[0].Current);
        Assert.Null(dto.Metrics[2].SourceId);
        var newer = Row(at.AddSeconds(2));
        newer.DataQuality = "Backfill";
        db.Add(newer);
        await db.SaveChangesAsync();
        dto = await service.ReadAsync(area, "1h", default);
        Assert.Null(dto.Metrics[0].Current);
        Assert.Equal(at, dto.Metrics[0].LastValidMeasuredAt);
        var error = new Alert { FarmingAreaId = area, SensorId = sensor.Id, IncidentType = "sensor_read_error" };
        db.AddRange(error, Row(at.AddSeconds(3)));
        await db.SaveChangesAsync();
        dto = await AreaWaterPolicy.WithAlertsAsync(new UnitOfWork(db), await service.ReadAsync(area, "1h", default), default);
        Assert.Equal("error", dto.Metrics[0].Status);
        Assert.Null(dto.Metrics[0].Current);
        Assert.Equal(error.Id, Assert.Single(dto.Metrics[0].RelatedAlertIds));
    }

    [Fact]
    public async Task Latest_retest_cannot_hide_or_overwrite_an_earlier_verified_publication()
    {
        await using var db = Database();
        var station = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var previous = new WaterBenchEvidence { StationId = station, Kind = "session", Analyte = "NO2",
            KioskReceivedAt = now.AddDays(-2) };
        var last = new WaterBenchEvidence { StationId = station, Kind = "session", Analyte = "NO2",
            KioskReceivedAt = now.AddDays(-1), FirmwareBatchId = "abcd000000000000",
            BootId = "abcd000000000001", FirmwareSessionId = "abcd000000000002" };
        var approved = new WaterBenchResultAssessment { SessionEvidenceId = previous.Id, Unit = "mg/L NO2" };
        var review = JsonSerializer.SerializeToElement(new { assessmentId = approved.Id, decision = "approved",
            referenceValue = 0.04m, referenceUnit = approved.Unit });
        var publication = JsonSerializer.SerializeToElement(new { contract = "water-bench-reviewed-publication-v1",
            assessmentId = approved.Id, reviewSha256 = WaterBenchAiEvidence.Hash(review.GetRawText()),
            publishedAt = now.AddHours(-40), value = 0.04m, unit = approved.Unit, productionSensorPublished = false,
            source = "operator_attested_independent_reference", publicationScope = "water_bench_reviewed_record" });
        approved.EvidenceJson = WaterBenchReviewPolicy.Append(
            WaterBenchReviewPolicy.Append("{}", "review", review), "publication", publication);
        db.AddRange(previous, last, approved,
            new WaterBenchResultAssessment { SessionEvidenceId = last.Id, Status = "needs_retest", Reason = "Retest" });
        await db.SaveChangesAsync();
        var channel = (await DashboardWaterSamples.LatestAsync(db, station, DateTime.UtcNow, default))[0];
        Assert.Equal("needs_retest", channel.Status);
        Assert.Equal("Retest", channel.Reason);
        Assert.Null(channel.Value);
        Assert.Null(channel.SampleAt);
        Assert.Equal($"{station}:{last.BootId}:{last.FirmwareBatchId}", channel.BatchKey);
        Assert.Equal(0.04m, channel.PreviousPublication?.Value);
        Assert.Equal("mg/L NO2", channel.PreviousPublication?.Unit);
    }
}
