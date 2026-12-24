using System.Text.Json;
using CrabSenseBE.Api.Services;
using CrabSenseBE.Application.Common;
using FluentAssertions;

namespace CrabSenseBE.UnitTests.Application;

public sealed class WaterBenchInventoryManifestTests
{
    [Fact]
    public void AcceptsTheLockedMasterAndSlaveManifests()
    {
        var master = WaterBenchInventoryManifest.Read(Parse(Manifest(true)));
        var slave = WaterBenchInventoryManifest.Read(Parse(Manifest(false)));
        master.DeviceCode.Should().Be("waterbench-master-0123456789ab");
        master.Ports.Should().HaveCount(19);
        master.Ports.Should().NotContain(p => p.PortCode == "ph" || p.PortCode == "tds");
        master.Ports.Single(p => p.PortCode == "reserve-vial-drain").Assigned.Should().BeFalse();
        slave.DeviceCode.Should().Be("waterbench-slave-0123456789ab");
        slave.Ports.Should().HaveCount(13);
        slave.Ports.Single(p => p.PortCode == "ph").Gpio.Should().Be(1);
        slave.Ports.Single(p => p.PortCode == "tds").Gpio.Should().Be(2);
        slave.Ports.Single(p => p.PortCode == "camera").SecondaryGpio.Should().Be(20);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AcceptsEspNowProductionManifest(bool master)
    {
        var json = Manifest(master).Replace("\"outputsEnabled\":false", "\"outputsEnabled\":true,\"espNowFlowEnabled\":true", StringComparison.Ordinal);
        var production = WaterBenchInventoryManifest.Read(Parse(json));
        production.Hash.Should().Be(WaterBenchInventoryManifest.Read(Parse(Manifest(master))).Hash);
    }

    [Theory]
    [InlineData("outputsEnabled")]
    [InlineData("remoteControl")]
    public void RejectsAManifestThatClaimsControl(string field)
    {
        var json = Manifest(true);
        json = field == "outputsEnabled"
            ? json.Replace("\"outputsEnabled\":false", "\"outputsEnabled\":true", StringComparison.Ordinal)
            : json.Replace("\"remoteControl\":false", "\"remoteControl\":true", StringComparison.Ordinal);
        var act = () => WaterBenchInventoryManifest.Read(Parse(json));
        act.Should().Throw<AppException>().Which.StatusCode.Should().Be(400);
    }

    [Fact]
    public void RevisionThreeUsesTwoSharedPumpsAndNoLoadOnY1()
    {
        var root=System.Text.Json.Nodes.JsonNode.Parse(Manifest(true))!;
        root["revision"]=3;
        var y1=root["ports"]![0]!;var y6=root["ports"]![5]!;
        y1["portId"]="unused-y1";y1["kind"]="relay";y1["assigned"]=false;
        y6["portId"]="distilled-water-pump";y6["kind"]="relay_pump";y6["assigned"]=true;
        WaterBenchInventoryManifest.Read(Parse(root.ToJsonString())).Revision.Should().Be(3);
        y1["assigned"]=true;
        Assert.Throws<AppException>(()=>WaterBenchInventoryManifest.Read(Parse(root.ToJsonString())));
        y1["assigned"]=false;y6["kind"]="relay_valve";
        Assert.Throws<AppException>(()=>WaterBenchInventoryManifest.Read(Parse(root.ToJsonString())));
    }

    private static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static string Manifest(bool master)
    {
        var ports = new List<object>();
        if (master)
        {
            var relays = new[] { "source-pump", "sample-pump", "no2-drain", "no3-drain", "nh3-drain", "reserve-vial-drain", "total-drain", "light" };
            var kinds = new[] { "relay_pump", "relay_pump", "relay_valve", "relay_valve", "relay_valve", "relay_valve", "relay_valve", "relay_light" };
            var gpios = new[] { 20, 19, 21, 42, 41, 40, 39, 38 };
            for (var i = 0; i < relays.Length; i++) ports.Add(Port(relays[i], kinds[i], "output", i + 1, gpios[i], null, i != 5));
            foreach (var gpio in new[] { 1, 2, 3, 4, 5, 6, 15, 16 }) ports.Add(Port($"di-{ports.Count - 7}", "digital_input", "input", ports.Count - 7, gpio, null, false));
            ports.Add(Port("reserve-adc-3", "ads1115", "input", 3, null, null, false));
            ports.Add(Port("reserve-adc-4", "ads1115", "input", 4, null, null, false));
            ports.Add(Port("rs485", "uart", "bidirectional", 1, 17, 18, true));
        }
        else
        {
            var pumps = new[] { "no2-reagent-1", "no2-reagent-2", "no3-reagent-1", "no3-reagent-2", "no3-reagent-3", "nh3-reagent-1", "nh3-reagent-2", "reserve-dosing" };
            var gpios = new[] { 4, 5, 6, 7, 15, 16, 17, 18 };
            for (var i = 0; i < pumps.Length; i++) ports.Add(Port(pumps[i], "mosfet_pump", "output", i + 1, gpios[i], null, i < 7));
            ports.Add(Port("pt100", "max31865_spi", "input", 1, 10, null, true));
            ports.Add(Port("ph", "esp32_adc", "input", 1, 1, null, true));
            ports.Add(Port("tds", "esp32_adc", "input", 2, 2, null, true));
            ports.Add(Port("rs485", "uart", "bidirectional", 1, 8, 9, true));
            ports.Add(Port("camera", "usb_uvc", "input", 1, 19, 20, true));
        }
        return JsonSerializer.Serialize(new
        {
            schemaVersion = 1, revision = 2,
            board = master ? "EITEK-WERS3-8IO-4AI" : "ESP32-S3-N16R8",
            role = master ? "master" : "slave",
            hardwareId = "0123456789ab",
            outputsEnabled = false, rs485Enabled = false, cameraSupported = !master, ports
        });
    }

    private static object Port(string portId, string kind, string direction, int channel, int? gpio, int? gpio2, bool assigned) => new
    {
        portId, kind, direction, channel, gpio, gpio2, assigned, discovery = "declared", remoteControl = false
    };
}
