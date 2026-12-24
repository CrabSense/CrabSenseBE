using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using CrabSenseBE.Application.Common;

namespace CrabSenseBE.Api.Services;

public sealed record WaterBenchInventoryPort(
    string PortCode, string Type, string Direction, int Channel, int? Gpio, int? SecondaryGpio, bool Assigned);

public sealed record WaterBenchInventoryManifest(
    string DeviceCode, string HardwareModel, string Role, string HardwareId, int Revision,
    WaterBenchInventoryPort[] Ports, string Hash)
{
    public static WaterBenchInventoryManifest Read(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) throw AppException.BadRequest("Water bench inventory must be an object.");
        Require(root, "schemaVersion", 1);
        var revision = Int(root, "revision");
        var role = Text(root, "role");
        var master = role == "master";
        if (!master && role != "slave") throw AppException.BadRequest("Water bench role is invalid.");
        if (revision != 2 && !(master && revision == 3))
            throw AppException.BadRequest("Unsupported WaterBench board revision.");
        var board = Text(root, "board");
        if (board != (master ? "EITEK-WERS3-8IO-4AI" : "ESP32-S3-N16R8"))
            throw AppException.BadRequest("Water bench board does not match its role.");
        var hardwareId = Text(root, "hardwareId");
        if (!Regex.IsMatch(hardwareId, "^[0-9a-f]{12}$")) throw AppException.BadRequest("Water bench hardware ID is invalid.");
        var outputs = Bool(root, "outputsEnabled");
        var espNow = root.TryGetProperty("espNowFlowEnabled", out _) && Bool(root, "espNowFlowEnabled");
        if (outputs != espNow || Bool(root, "rs485Enabled") || Bool(root, "cameraSupported") == master)
            throw AppException.BadRequest("Water bench inventory flags do not match the supported onboarding or ESP-NOW production manifest.");
        if (!root.TryGetProperty("ports", out var ports) || ports.ValueKind != JsonValueKind.Array)
            throw AppException.BadRequest("Water bench ports are missing.");
        var expected = master ? 19 : 13;
        if (ports.GetArrayLength() != expected) throw AppException.BadRequest("Water bench port count is invalid.");
        var parsed = new List<WaterBenchInventoryPort>(expected);
        var codes = new HashSet<string>(StringComparer.Ordinal);
        var pins = new HashSet<int>();
        foreach (var port in ports.EnumerateArray())
        {
            if (port.ValueKind != JsonValueKind.Object) throw AppException.BadRequest("Water bench port is invalid.");
            var code = Text(port, "portId");
            if (code.Length > 64 || !Regex.IsMatch(code, "^[a-z0-9-]+$") || !codes.Add(code))
                throw AppException.BadRequest("Water bench port ID is invalid or duplicated.");
            var kind = Text(port, "kind");
            var direction = Text(port, "direction");
            var channel = Int(port, "channel");
            if (channel is < 1 or > 32) throw AppException.BadRequest("Water bench channel is invalid.");
            var gpio = Pin(port, "gpio", required: kind != "ads1115");
            var secondary = port.TryGetProperty("gpio2", out var second) ? PinValue(second, required: false) : null;
            if (gpio is int primary && !pins.Add(primary)) throw AppException.BadRequest("Water bench GPIO is duplicated.");
            if (secondary is int other && !pins.Add(other)) throw AppException.BadRequest("Water bench GPIO is duplicated.");
            if (Text(port, "discovery") != "declared" || Bool(port, "remoteControl") || !port.TryGetProperty("assigned", out var assigned) ||
                assigned.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw AppException.BadRequest("Water bench port is not a declared, non-remote port.");
            if (!(master && revision == 3 && code == "unused-y1" && kind == "relay" && direction == "output" && secondary is null) && !KindFits(kind, direction, secondary.HasValue)) throw AppException.BadRequest("Water bench port kind is invalid.");
            parsed.Add(new(code, kind, direction, channel, gpio, secondary, assigned.GetBoolean()));
        }
        var reserve = master ? "reserve-vial-drain" : "reserve-dosing";
        if (master && revision == 3)
        {
            string[] ids = ["unused-y1","sample-pump","no2-drain","no3-drain","nh3-drain","distilled-water-pump","total-drain","light"];
            int[] relayPins = [20,19,21,42,41,40,39,38];
            for (int i = 0; i < ids.Length; i++)
            {
                string kind = i switch { 0 => "relay", 1 or 5 => "relay_pump", 7 => "relay_light", _ => "relay_valve" };
                if (!parsed.Any(p => p.PortCode == ids[i] && p.Type == kind && p.Channel == i+1 &&
                    p.Gpio == relayPins[i] && p.Assigned == (i != 0)))
                    throw AppException.BadRequest("Unexpected EITEK revision 3 relay mapping.");
            }
        }
        else if (!parsed.Any(p => p.PortCode == reserve && !p.Assigned && p.Type == (master ? "relay_valve" : "mosfet_pump")))
            throw AppException.BadRequest("Water bench reserve port is missing.");
        var ordered = parsed.OrderBy(p => p.PortCode, StringComparer.Ordinal).ToArray();
        var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(ordered)));
        return new($"waterbench-{role}-{hardwareId}", board, role, hardwareId, revision, ordered, hash);
    }

    private static bool KindFits(string kind, string direction, bool hasSecond) => kind switch
    {
        "relay_pump" or "relay_valve" or "relay_light" or "mosfet_pump" => direction == "output" && !hasSecond,
        "digital_input" or "ads1115" or "esp32_adc" or "max31865_spi" => direction == "input" && !hasSecond,
        "uart" or "usb_uvc" => direction == (kind == "uart" ? "bidirectional" : "input") && hasSecond,
        _ => false
    };

    private static void Require(JsonElement root, string name, int expected)
    {
        if (Int(root, name) != expected) throw AppException.BadRequest("Water bench inventory schema is invalid.");
    }

    private static int Int(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var number))
            throw AppException.BadRequest("Water bench inventory field is invalid.");
        return number;
    }

    private static string Text(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String || value.GetString() is not string text || text.Length == 0)
            throw AppException.BadRequest("Water bench inventory field is invalid.");
        return text;
    }

    private static bool Bool(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw AppException.BadRequest("Water bench inventory field is invalid.");
        return value.GetBoolean();
    }

    private static int? Pin(JsonElement root, string name, bool required)
    {
        if (!root.TryGetProperty(name, out var value)) throw AppException.BadRequest("Water bench GPIO is missing.");
        return PinValue(value, required);
    }

    private static int? PinValue(JsonElement value, bool required)
    {
        if (value.ValueKind == JsonValueKind.Null) return required ? throw AppException.BadRequest("Water bench GPIO is missing.") : null;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var pin) || pin is < 0 or > 48)
            throw AppException.BadRequest("Water bench GPIO is invalid.");
        return pin;
    }
}
