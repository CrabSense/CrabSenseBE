using System.Text;
using CrabSenseBE.Application.Common;
using PureHDF;

namespace CrabSenseBE.Api.Services;

internal static class KioskHdf5Reader
{
    internal const int MaxRows = 5000;
    internal const int MaxTextBytes = 256;
    internal static int SourceFlag(string source) => source switch
    {
        "sensor" => 1, "ups" => 2, "edge-v2" => 4, "waterbench" => 8,
        "rail" => 16, "relay" => 32, "waterbench-diagnostic" => 64, _ => 0
    };
    internal static bool IsSource(string source) => SourceFlag(source) != 0;
    internal static int SourceMask(IEnumerable<string> sources) =>
        sources.Aggregate(0, (mask, source) => mask | SourceFlag(source));
    internal static string[] Sources(int? mask) =>
        mask is null ? [] : new[] { "sensor", "ups", "edge-v2", "waterbench", "rail", "relay", "waterbench-diagnostic" }
            .Where(source => (mask.Value & SourceFlag(source)) != 0).ToArray();

    internal sealed record Field(string Name, string Type, ulong[] Dimensions, string? Encoding = null);
    internal sealed record Group(string Path, IReadOnlyList<Field> Fields);

    private static bool ValidSource(string source, string code, string unit, int pin) =>
        IsSource(source) && (source != "waterbench" || pin == -1 &&
            (code, unit) is ("nh3.sample.ph", "pH") or ("nh3.sample.temperature", "°C"));

    internal sealed record Row(DateTimeOffset MeasuredAt, string Source, string DeviceCode,
        string SensorCode, double Value, string Unit, int Pin, string EventId, string? Detail);

    internal sealed record Sample(long TimeMs, string Source, string DeviceCode,
        string SensorCode, double Value, string Unit, int Pin, string EventId, string? Detail = null);

    // Construct the known Kiosk format before parsing any uploaded HDF5 bytes.
    internal static void WriteCanonical(Stream stream, IReadOnlyList<Sample> samples)
    {
        if (samples.Count is 0 or > MaxRows || samples.Any(x => x is null
            || !double.IsFinite(x.Value) || !ValidSource(x.Source, x.SensorCode, x.Unit, x.Pin)
            || string.IsNullOrWhiteSpace(x.DeviceCode) || string.IsNullOrWhiteSpace(x.SensorCode)
            || string.IsNullOrWhiteSpace(x.EventId) || x.Unit is null
            || x.TimeMs is < -62135596800000 or > 253402300799999))
            throw AppException.BadRequest("Danh sách mẫu HDF5 không hợp lệ.");

        byte[,] Text(Func<Sample, string> select)
        {
            var text = samples.Select(select).ToArray();
            if (text.Any(value => value.Contains('\0') || Encoding.UTF8.GetByteCount(value) > MaxTextBytes))
                throw AppException.BadRequest("Trường văn bản trong mẫu HDF5 không hợp lệ.");
            var values = text.Select(Encoding.UTF8.GetBytes).ToArray();
            var width = Math.Max(1, values.Max(value => value.Length));
            var data = new byte[values.Length, width];
            for (var row = 0; row < values.Length; row++)
                for (var column = 0; column < values[row].Length; column++)
                    data[row, column] = values[row][column];
            return data;
        }

        var measurements = new H5Group
        {
            ["time_unix_ms"] = samples.Select(x => x.TimeMs).ToArray(),
            ["value"] = samples.Select(x => x.Value).ToArray(),
            ["pin"] = samples.Select(x => x.Pin).ToArray(),
            ["source"] = Text(x => x.Source),
            ["device_code"] = Text(x => x.DeviceCode),
            ["sensor_code"] = Text(x => x.SensorCode),
            ["unit"] = Text(x => x.Unit),
            ["event_id"] = Text(x => x.EventId)
        };
        var hasDetail = samples.Any(x => !string.IsNullOrEmpty(x.Detail));
        if (hasDetail)
            measurements["detail"] = Text(x => x.Detail ?? "");
        var file = new H5File
        {
            ["schema_version"] = hasDetail ? 2 : 1,
            ["measurements"] = measurements
        };
        file.Write(stream);
    }

    internal static IReadOnlyList<Row> Read(Stream stream) => Read(stream, out _);

    internal static IReadOnlyList<Row> Read(Stream stream, out Group[] structure)
    {
        try
        {
            using var file = H5File.Open(stream, leaveOpen: true);
            var schema = file.Dataset("schema_version");
            var version = schema.Read<int>();
            if (version is not (1 or 2))
                throw new InvalidDataException("Unsupported archive schema.");

            var data = file.Group("measurements");
            var time = data.Dataset("time_unix_ms");
            var size = time.Space.Dimensions;
            if (size.Length != 1 || size[0] is 0 or > MaxRows)
                throw new InvalidDataException("Invalid measurement count.");
            var count = checked((int)size[0]);
            var fields = new List<Field> { new("time_unix_ms", "Int64", size) };

            T[] Column<T>(string name, string type)
            {
                var dataset = data.Dataset(name);
                var dims = dataset.Space.Dimensions;
                if (dims.Length != 1 || dims[0] != (ulong)count)
                    throw new InvalidDataException("Invalid column length.");
                fields.Add(new(name, type, dims));
                return dataset.Read<T[]>();
            }

            string[] TextColumn(string name)
            {
                var dataset = data.Dataset(name);
                var dims = dataset.Space.Dimensions;
                if (dims.Length != 2 || dims[0] != (ulong)count || dims[1] is 0 or > MaxTextBytes)
                    throw new InvalidDataException("Invalid text column dimensions.");
                fields.Add(new(name, "UInt8", dims, "UTF-8"));
                var bytes = dataset.Read<byte[,]>();
                var buffer = new byte[checked((int)dims[1])];
                var utf8 = new UTF8Encoding(false, true);
                var values = new string[count];
                for (var row = 0; row < count; row++)
                {
                    var length = 0;
                    for (; length < buffer.Length && bytes[row, length] != 0; length++)
                        buffer[length] = bytes[row, length];
                    values[row] = utf8.GetString(buffer, 0, length);
                }
                return values;
            }

            var timestamps = time.Read<long[]>();
            var values = Column<double>("value", "Float64");
            var pins = Column<int>("pin", "Int32");
            var sources = TextColumn("source");
            var devices = TextColumn("device_code");
            var sensors = TextColumn("sensor_code");
            var units = TextColumn("unit");
            var events = TextColumn("event_id");
            var details = version == 2 ? TextColumn("detail") : null;
            var rows = new Row[count];
            for (var i = 0; i < count; i++)
            {
                if (!double.IsFinite(values[i]) || !ValidSource(sources[i], sensors[i], units[i], pins[i])
                    || string.IsNullOrEmpty(devices[i]) || string.IsNullOrEmpty(sensors[i])
                    || string.IsNullOrEmpty(events[i]))
                    throw new InvalidDataException("Invalid archived measurement.");
                var detail = details?[i];
                rows[i] = new(DateTimeOffset.FromUnixTimeMilliseconds(timestamps[i]), sources[i],
                    devices[i], sensors[i], values[i], units[i], pins[i], events[i],
                    string.IsNullOrEmpty(detail) ? null : detail);
            }
            structure = [new("/", [new("schema_version", "Int32", schema.Space.Dimensions)]), new("/measurements", fields)];
            return rows;
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            throw AppException.BadRequest("File HDF5 không đúng cấu trúc lưu trữ Kiosk phiên bản 1 hoặc 2.");
        }
    }
}
