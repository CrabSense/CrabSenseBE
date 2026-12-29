namespace CrabSenseBE.Domain;

/// <summary>Type + mã icon desktop. Thêm loại mới chỉ cần một dòng — không tạo bảng riêng.</summary>
public static class RasComponentCatalog
{
    public const string Culture = "CULTURE";
    public const string SourceTank = "SOURCE_TANK";
    public const string WastePit = "WASTE_PIT";
    public const string Filter = "FILTER";
    public const string DrainTank = "DRAIN_TANK";
    public const string Biofilter = "BIOFILTER";
    public const string Skimmer = "SKIMMER";
    public const string CoralTank = "CORAL_TANK";
    public const string SettlingTank = "SETTLING_TANK";
    public const string Pump = "PUMP";
    public const string Valve = "VALVE";
    public const string Uv = "UV";
    public const string Ozone = "OZONE";
    public const string Heater = "HEATER";

    public static string TypeFromCode(string? code)
    {
        var c = (code ?? "").Trim().ToLowerInvariant();
        return c switch
        {
            "crab_boxes" or "culture" or "boxes" => Culture,
            "source" or "source_tank" or "return_tank" => SourceTank,
            "waste_pit" => WastePit,
            "drum" or "filter" or "drum_filter" => Filter,
            "discharge_100" or "drain" or "drain_tank" => DrainTank,
            "bio" or "bio_2" or "biofilter" => Biofilter,
            "skimmer" => Skimmer,
            "sand_coral_200" or "coral" or "coral_tank" => CoralTank,
            "settling" or "settling_tank" => SettlingTank,
            "pump" or "pump_1" or "pump_2" or "pump1" or "pump2" => Pump,
            "valve" => Valve,
            "uv" => Uv,
            "ozone" => Ozone,
            "heater" => Heater,
            _ => Filter
        };
    }

    public static string DefaultIcon(string type, string? code)
    {
        if (!string.IsNullOrWhiteSpace(code)) return code.Trim();
        return type.ToUpperInvariant() switch
        {
            Culture => "crab_boxes",
            SourceTank => "source",
            WastePit => "waste_pit",
            Filter => "drum",
            DrainTank => "discharge_100",
            Biofilter => "bio",
            Skimmer => "skimmer",
            CoralTank => "sand_coral_200",
            SettlingTank => "settling",
            Pump => "pump",
            _ => "drum"
        };
    }

    // The preview and the write operation use the same topology. A connection
    // represents a direction of flow, even when several pipes share that route.
    public static RasTemplate SimulationTemplate { get; } = new(
        [
            new("source", "Bể nguồn", SourceTank, 200, [new("BOM_NGUON", "Bơm cấp nước", Pump, 5)]),
            new("crab_boxes", "Hộp nuôi cua", Culture, null, Enumerable.Range(1, 3)
                .SelectMany(tier => new RasEquipmentSpec[]
                {
                    new($"CAP_T{tier}", $"Van cấp nước tầng {tier}", "INLET_VALVE"),
                    new($"XA_T{tier}", $"Van xả đáy tầng {tier}", "DRAIN_VALVE")
                }).ToList()),
            new("drum", "Trống lọc Drum", Filter, null, [
                new("MOTOR", "Động cơ quay trống", "DRUM_MOTOR"),
                new("BOM_RUA", "Bơm xịt rửa", "WASH_PUMP")
            ]),
            new("bio", "Bể vi sinh", Biofilter, 200, [new("SUI_OXY", "Máy sủi oxy", "AIR_PUMP")]),
            new("skimmer", "Bể tách bọt", Skimmer, 200, [
                new("BOM_DC9", "Bơm tách bọt DC9", "SKIMMER_PUMP"),
                new("VAN_DC9", "Van xả sang bể lắng", Valve)
            ]),
            new("settling", "Bể lắng", SettlingTank, 200, [new("BOM_LANG", "Bơm sang bể san hô", Pump, 5)]),
            new("sand_coral_200", "Bể san hô", CoralTank, 200, []),
            new("waste_pit", "Hố thu nước thải", WastePit, null, [])
        ],
        [
            new("source", "crab_boxes"), new("crab_boxes", "drum"),
            new("drum", "bio"), new("bio", "skimmer"),
            new("skimmer", "settling"), new("settling", "sand_coral_200"),
            new("sand_coral_200", "source"), new("drum", "waste_pit")
        ]);
}

public record RasEquipmentSpec(string Code, string Name, string Type, int? SpeedLevels = null,
    Guid? CatalogItemId = null);
public record RasTemplateNode(string Code, string Name, string Type, decimal? Capacity,
    IReadOnlyList<RasEquipmentSpec> Equipment);
public record RasTemplateFlow(string From, string To);
public record RasTemplate(IReadOnlyList<RasTemplateNode> Nodes, IReadOnlyList<RasTemplateFlow> Flows);
