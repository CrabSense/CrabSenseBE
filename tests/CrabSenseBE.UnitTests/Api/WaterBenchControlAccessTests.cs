using CrabSenseBE.Api.Services;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using Microsoft.Extensions.Configuration;

namespace CrabSenseBE.UnitTests.Api;

public sealed class WaterBenchControlAccessTests
{
    private static WaterBenchStation Station() => new()
    {
        KioskId = Guid.NewGuid(), MasterHardwareId = "112233445566", SlaveHardwareId = "112233445577"
    };

    private static IConfiguration Config(WaterBenchStation? station = null)
    {
        var cfg = new ConfigurationBuilder().AddInMemoryCollection().Build();
        cfg["EdgeSync:ControlDisabled"] = "true";
        if (station is null) return cfg;
        var grant = cfg.GetSection("WaterBench:SupervisedStation");
        grant["StationId"] = station.Id.ToString();
        grant["KioskId"] = station.KioskId.ToString();
        grant["MasterHardwareId"] = station.MasterHardwareId;
        grant["SlaveHardwareId"] = station.SlaveHardwareId;
        return cfg;
    }

    [Fact]
    public void OnlyTheConfiguredStationCanUseSupervisedWaterBenchCommands()
    {
        var station = Station();
        var cfg = Config(station);
        WaterBenchControlAccess.RequireEnabled(cfg, station);
        Assert.True(HardwareControlGuard.IsDisabled(cfg));
        Assert.Throws<AppException>(() => HardwareControlGuard.RequireEnabled(cfg));
        Assert.True(WaterBenchControlAccess.IsDisabled(Config(), station));
        Assert.True(WaterBenchControlAccess.IsDisabled(cfg, Station()));
        station.RevokedAt = DateTime.UtcNow;
        Assert.True(WaterBenchControlAccess.IsDisabled(cfg, station));
    }

    [Theory]
    [InlineData("StationId", "00000000-0000-0000-0000-000000000000")]
    [InlineData("StationId", "bad")]
    [InlineData("KioskId", null)]
    [InlineData("KioskId", "84469517-70ac-4d87-9c36-377c07abdcad")]
    [InlineData("MasterHardwareId", "112233445567")]
    [InlineData("SlaveHardwareId", "112233445568")]
    [InlineData("MasterHardwareId", "")]
    public void MissingOrChangedIdentityDeniesControl(string field, string? value)
    {
        var station = Station();
        var cfg = Config(station);
        cfg["WaterBench:SupervisedStation:" + field] = value;
        Assert.Equal(503, Assert.Throws<AppException>(() => WaterBenchControlAccess.RequireEnabled(cfg, station)).StatusCode);
    }
}
