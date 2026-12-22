using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace CrabSenseBE.Api;

/// <summary>
/// Swagger create examples: real linked hierarchy ids (not null).
/// Sample is loaded once and cached — never query DB for unrelated schemas.
/// </summary>
public sealed class FarmCreateSchemaFilter : ISchemaFilter
{
    private readonly IServiceScopeFactory _scopes;
    private static HierarchySample? _cache;
    private static readonly object Gate = new();

    public FarmCreateSchemaFilter(IServiceScopeFactory scopes) => _scopes = scopes;

    public void Apply(OpenApiSchema schema, SchemaFilterContext context)
    {
        var t = context.Type;
        if (t == typeof(CreateFarmingAreaRequest) || t == typeof(UpdateFarmingAreaRequest))
        {
            var creating = t == typeof(CreateFarmingAreaRequest);
            void Dimension(string key, decimal minimum, decimal maximum)
            {
                if (!schema.Properties.TryGetValue(key, out var property)) return;
                property.Minimum = minimum;
                property.Maximum = maximum;
                property.MultipleOf = 0.001m;
                property.Nullable = !creating;
            }
            Dimension("lengthMeters", FarmingArea.MinLengthMeters, FarmingArea.MaxLengthMeters);
            Dimension("widthMeters", FarmingArea.MinWidthMeters, FarmingArea.MaxWidthMeters);
            Dimension("heightMeters", FarmingArea.MinHeightMeters, FarmingArea.MaxHeightMeters);
            string[] addressFields = ["regionCode", "subRegionCode", "provinceCode", "communeCode", "address"];
            foreach (var key in addressFields)
            {
                if (!schema.Properties.TryGetValue(key, out var field)) continue;
                field.Nullable = false;
                field.MinLength = 1;
            }
            if (creating)
                SetRequired(schema, addressFields);
            else
            {
                schema.Description = "Bắt buộc chọn đủ bốn cấp địa chỉ và nhập địa chỉ chi tiết khi sửa khu. statusOnly=true chỉ đổi trạng thái.";
                schema.AnyOf.Add(new OpenApiSchema { Required = new HashSet<string>(addressFields) });
                schema.AnyOf.Add(new OpenApiSchema
                {
                    Required = new HashSet<string> { "statusOnly" },
                    Properties = { ["statusOnly"] = new OpenApiSchema { Type = "boolean", Enum = { new OpenApiBoolean(true) } } }
                });
            }
            Describe(schema, "address", "Địa chỉ chi tiết nhập tay, không được để trống hoặc chỉ có khoảng trắng.");
            Describe(schema, "regionCode", "Mã miền từ GET /api/farming-areas/administrative-units.");
            Describe(schema, "subRegionCode", "Mã vùng thuộc miền.");
            Describe(schema, "provinceCode", "Mã tỉnh/thành phố, giữ số 0 ở đầu.");
            Describe(schema, "communeCode", "Mã xã/phường/đặc khu gồm 5 chữ số.");
        }
        if (t == typeof(CreateBoxesBulkRequest))
        {
            Describe(schema, "quantity", "Số hộp cần tạo trong một lần, từ 1 đến 100 và không vượt số ô còn trống.");
            Describe(schema, "positions", "Bỏ qua để tự xếp. Khi chọn thủ công, gửi đủ các ô theo thứ tự cấp mã. Nếu có ô không hợp lệ, cả nhóm sẽ không được tạo.");
        }
        if (t == typeof(BoxPositionRequest))
        {
            SetRequired(schema, "tierNumber", "columnNumber");
            Describe(schema, "tierNumber", "Tầng từ dưới lên, bắt đầu từ 1.");
            Describe(schema, "columnNumber", "Cột từ trái qua phải khi nhìn vào mặt trước kệ, bắt đầu từ 1.");
        }
        if (t == typeof(CreateBoxRequest) || t == typeof(UpdateBoxRequest))
        {
            Describe(schema, "tierNumber", "Tầng tính từ dưới lên, bắt đầu từ 1. Gửi cùng columnNumber.");
            Describe(schema, "columnNumber", "Cột tính từ trái qua phải khi nhìn vào mặt trước kệ. Bỏ qua cả hai để tự xếp khi tạo hoặc giữ vị trí khi sửa.");
        }
        if (t != typeof(CreateFarmingAreaRequest)
            && t != typeof(CreateFarmingRowRequest)
            && t != typeof(CreateBoxRequest)
            && t != typeof(CreateCrabRequest)
            && t != typeof(AllocateCrabRequest))
            return;

        var sample = GetSample();

        if (t == typeof(CreateFarmingAreaRequest))
        {
            schema.Description =
                "Create KHU.\n" +
                "Required: name, regionCode, subRegionCode, provinceCode, communeCode, address, lengthMeters, widthMeters, heightMeters.\n" +
                "Code is NOT in body — API assigns AREA-A01, AREA-A02… from existing areas in DB.\n" +
                "Farm Administrator is NOT in body — API assigns from JWT.\n" +
                "Status: Active | Suspended | Closed (default Active).";
            SetRequired(schema, "name", "lengthMeters", "widthMeters", "heightMeters");
            schema.Example = Obj(
                ("name", new OpenApiString("Khu nuôi nhà 1")),
                ("location", new OpenApiString("Nhà nuôi số 1 - Tầng 1")),
                ("regionCode", new OpenApiString("NORTH")),
                ("subRegionCode", new OpenApiString("RED_RIVER_DELTA")),
                ("provinceCode", new OpenApiString("01")),
                ("communeCode", new OpenApiString("00004")),
                ("address", new OpenApiString("12 đường Điện Biên Phủ")),
                ("lengthMeters", new OpenApiDouble(10)),
                ("widthMeters", new OpenApiDouble(5)),
                ("heightMeters", new OpenApiDouble(3)),
                ("description", new OpenApiString("Khu nuôi cua lột")),
                ("status", new OpenApiString("Active")));
            Describe(schema, "name", "Tên khu — bắt buộc.");
            Describe(schema, "location", "Vị trí trong cơ sở. Ví dụ: Nhà nuôi số 1 - Tầng 1. Tùy chọn.");
            Describe(schema, "lengthMeters", "Chiều dài (m). Gửi cùng chiều rộng và chiều cao, tối đa 3 chữ số thập phân.");
            Describe(schema, "widthMeters", "Chiều rộng (m).");
            Describe(schema, "heightMeters", "Chiều cao tường (m).");
            Describe(schema, "areaSquareMeters", "BE tự tính diện tích (m²) theo chiều dài và chiều rộng khi có số đo.");
            Describe(schema, "description", "Mô tả ngắn. Tùy chọn.");
            Describe(schema, "status", "Active = đang hoạt động; Suspended = tạm ngưng; Closed = ngừng hoạt động.");
            return;
        }

        if (t == typeof(CreateFarmingRowRequest))
        {
            schema.Description =
                "Tạo khung dãy trống. Mã dãy tự sinh. Sức chứa = số tầng × số cột, tối đa 500 hộp. " +
                "Nếu bỏ qua cả hai trường, mặc định 3 tầng và 5 cột.";
            SetRequired(schema, "farmingAreaId", "name");
            schema.Example = Obj(
                ("farmingAreaId", Uuid(sample.AreaId)),
                ("name", new OpenApiString("Dãy A")),
                ("location", new OpenApiString("Bên trái")),
                ("tierCount", new OpenApiInteger(3)),
                ("columnCount", new OpenApiInteger(5)),
                ("description", new OpenApiString("Dãy nuôi cua lột")),
                ("status", new OpenApiString("Active")));
            Describe(schema, "farmingAreaId",
                $"Parent khu id — required. Sample: {sample.AreaName} ({sample.AreaId})");
            Describe(schema, "name", "Tên dãy — bắt buộc.");
            Describe(schema, "location", "Vị trí trong khu. Ví dụ: Bên trái. Tùy chọn.");
            Describe(schema, "tierCount", "Số tầng của khung, số nguyên dương.");
            Describe(schema, "columnCount", "Số cột trên mỗi tầng, số nguyên dương.");
            Describe(schema, "description", "Mô tả ngắn. Tùy chọn.");
            Describe(schema, "status", "Active | Suspended | Closed (default Active).");
            ForceUuid(schema, "farmingAreaId");
            return;
        }

        if (t == typeof(CreateBoxRequest))
        {
            schema.Description =
                "Create HỘP.\n" +
                "Send farmingRowId — API assigns farmingAreaId from that dãy.\n" +
                "Example shows BOTH linked ids from DB.";
            SetRequired(schema, "farmingRowId");
            // Omit code in example — null looks broken; API auto BOX-0001 when omitted
            schema.Example = Obj(
                ("farmingRowId", Uuid(sample.RowId)),
                ("farmingAreaId", Uuid(sample.AreaId)));
            Describe(schema, "farmingRowId",
                $"Parent dãy — required. Sample: {sample.RowName} ({sample.RowId})");
            Describe(schema, "farmingAreaId",
                $"Auto from dãy if omitted. Sample linked khu: {sample.AreaName} ({sample.AreaId})");
            Describe(schema, "code",
                "OPTIONAL — leave empty/omit → API auto-generates BOX-0001, BOX-0002… (do not send null)");
            ForceUuid(schema, "farmingRowId");
            ForceUuid(schema, "farmingAreaId");
            return;
        }

        if (t == typeof(CreateCrabRequest))
        {
            schema.Description =
                "Place CUA.\n" +
                "Required: crabLotId + boxId (or autoAssignEmptyBox).\n" +
                "Code + QR tự sinh CRAB-0001 / QR-CRAB-0001.\n" +
                "condition: normal | premolt | molting | softshell | problem | dead | harvested.";
            SetRequired(schema, "crabLotId", "weightGram", "carapaceWidthMm", "carapaceLengthMm");
            schema.Example = Obj(
                ("crabLotId", Uuid(sample.LotId)),
                ("boxId", Uuid(sample.BoxId)),
                ("farmingRowId", Uuid(sample.RowId)),
                ("farmingAreaId", Uuid(sample.AreaId)),
                ("autoAssignEmptyBox", new OpenApiBoolean(false)),
                ("weightGram", new OpenApiDouble(120)),
                ("carapaceWidthMm", new OpenApiDouble(85)),
                ("carapaceLengthMm", new OpenApiDouble(72)),
                ("crabType", new OpenApiString("Cua biển")),
                ("gender", new OpenApiString("male")),
                ("initialCondition", new OpenApiString("Khỏe mạnh")),
                ("notes", new OpenApiString("Thả nuôi hộp A-001")),
                ("condition", new OpenApiString("normal")),
                ("moltingStage", new OpenApiString("hard-shell")));
            Describe(schema, "crabLotId", $"Required — lô. Sample: {sample.LotCode}");
            Describe(schema, "boxId", $"Hộp — Row/Area auto. Sample: {sample.BoxCode}");
            Describe(schema, "farmingRowId",
                $"Auto from box if omitted. Sample: {sample.RowName} ({sample.RowId})");
            Describe(schema, "farmingAreaId",
                $"Auto from box if omitted. Sample: {sample.AreaName} ({sample.AreaId})");
            Describe(schema, "moltingStage",
                "Shell stage of the crab: hard (default) = hard shell; after successful molt → softshell. Used to track softshell harvest readiness.");
            Describe(schema, "weightGram", "Required — cân nặng (g) > 0.");
            Describe(schema, "carapaceWidthMm", "Required — bề rộng mai (mm) > 0.");
            Describe(schema, "carapaceLengthMm", "Required — bề ngang mai (mm) > 0.");
            Describe(schema, "imageUrls",
                "Optional. Public S3 URLs from POST /api/crabs/images. Multiple photos OK.");
            ForceUuid(schema, "crabLotId");
            ForceUuid(schema, "boxId");
            ForceUuid(schema, "farmingRowId");
            ForceUuid(schema, "farmingAreaId");
            return;
        }

        // AllocateCrabRequest
        schema.Description = "Allocate crab to box — hierarchy ids should match.";
        SetRequired(schema, "crabId", "boxId");
        schema.Example = Obj(
            ("farmingAreaId", Uuid(sample.AreaId)),
            ("farmingRowId", Uuid(sample.RowId)),
            ("crabId", Uuid(sample.CrabId)),
            ("boxId", Uuid(sample.BoxId)),
            ("notes", new OpenApiString("move")));
    }

    private HierarchySample GetSample()
    {
        if (_cache is not null) return _cache;
        lock (Gate)
        {
            if (_cache is not null) return _cache;
            _cache = LoadSampleSafe();
            return _cache;
        }
    }

    private HierarchySample LoadSampleSafe()
    {
        try
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Database.SetCommandTimeout(TimeSpan.FromSeconds(5));

            var area = db.FarmingAreas.AsNoTracking()
                .OrderBy(a => a.Name).Select(a => new { a.Id, a.Name }).FirstOrDefault();

            var row = area is null
                ? null
                : db.FarmingRows.AsNoTracking()
                    .Where(r => r.FarmingAreaId == area.Id && r.IsActive)
                    .OrderBy(r => r.Name)
                    .Select(r => new { r.Id, r.Name, r.FarmingAreaId })
                    .FirstOrDefault()
                  ?? db.FarmingRows.AsNoTracking()
                    .OrderBy(r => r.Name)
                    .Select(r => new { r.Id, r.Name, r.FarmingAreaId })
                    .FirstOrDefault();

            var box = row is null
                ? null
                : db.Boxes.AsNoTracking()
                    .Where(b => b.FarmingRowId == row.Id)
                    .OrderBy(b => b.Code)
                    .Select(b => new { b.Id, b.Code, b.FarmingRowId })
                    .FirstOrDefault()
                  ?? db.Boxes.AsNoTracking()
                    .OrderBy(b => b.Code)
                    .Select(b => new { b.Id, b.Code, b.FarmingRowId })
                    .FirstOrDefault();

            if (box is not null && row is null)
            {
                row = db.FarmingRows.AsNoTracking()
                    .Where(r => r.Id == box.FarmingRowId)
                    .Select(r => new { r.Id, r.Name, r.FarmingAreaId })
                    .FirstOrDefault();
            }

            if (row is not null && area is null)
            {
                area = db.FarmingAreas.AsNoTracking()
                    .Where(a => a.Id == row.FarmingAreaId)
                    .Select(a => new { a.Id, a.Name })
                    .FirstOrDefault();
            }
            else if (row is not null && area is not null && row.FarmingAreaId != area.Id)
            {
                area = db.FarmingAreas.AsNoTracking()
                    .Where(a => a.Id == row.FarmingAreaId)
                    .Select(a => new { a.Id, a.Name })
                    .FirstOrDefault() ?? area;
            }

            var lot = db.CrabLots.AsNoTracking()
                .OrderBy(l => l.ImportDate)
                .Select(l => new { l.Id, l.LotCode })
                .FirstOrDefault();
            var crab = box is null
                ? null
                : db.Crabs.AsNoTracking()
                    .Where(c => c.BoxAllocations.Any(a => a.BoxId == box.Id && a.EndTime == null)).OrderBy(c => c.CreatedAt)
                    .Select(c => new { c.Id })
                    .FirstOrDefault();

            return new HierarchySample(
                AreaId: area?.Id ?? DemoGuid(1),
                AreaName: area?.Name ?? "(create khu first)",
                RowId: row?.Id ?? DemoGuid(2),
                RowName: row?.Name ?? "(create dãy first)",
                BoxId: box?.Id ?? DemoGuid(3),
                BoxCode: box?.Code ?? "(create box first)",
                LotId: lot?.Id ?? DemoGuid(4),
                LotCode: lot?.LotCode ?? "(create crab-lot first)",
                CrabId: crab?.Id ?? DemoGuid(5));
        }
        catch
        {
            return HierarchySample.Fallback();
        }
    }

    private static Guid DemoGuid(byte n) =>
        Guid.Parse($"3fa85f64-5717-4562-b3fc-2c963f66afa{n}");

    private sealed record HierarchySample(
        Guid AreaId, string AreaName,
        Guid RowId, string RowName,
        Guid BoxId, string BoxCode,
        Guid LotId, string LotCode,
        Guid CrabId)
    {
        public static HierarchySample Fallback() => new(
            DemoGuid(1), "sample-area",
            DemoGuid(2), "sample-row",
            DemoGuid(3), "sample-box",
            DemoGuid(4), "sample-lot",
            // DemoGuid(5), "sample-batch",
            DemoGuid(5));

        private static Guid DemoGuid(byte n) =>
            Guid.Parse($"3fa85f64-5717-4562-b3fc-2c963f66afa{n}");
    }

    private static OpenApiString Uuid(Guid id) => new(id.ToString());

    private static OpenApiObject Obj(params (string Key, IOpenApiAny Value)[] props)
    {
        var o = new OpenApiObject();
        foreach (var (key, value) in props)
            o[key] = value;
        return o;
    }

    private static void SetRequired(OpenApiSchema schema, params string[] names)
    {
        schema.Required ??= new HashSet<string>(StringComparer.Ordinal);
        foreach (var n in names)
            schema.Required.Add(n);
    }

    private static void Describe(OpenApiSchema schema, string prop, string text)
    {
        if (schema.Properties is null) return;
        if (schema.Properties.TryGetValue(prop, out var p))
            p.Description = text;
    }

    private static void ForceUuid(OpenApiSchema schema, string prop)
    {
        if (schema.Properties is null) return;
        if (!schema.Properties.TryGetValue(prop, out var p)) return;
        p.Type = "string";
        p.Format = "uuid";
        p.Nullable = false;
    }
}
