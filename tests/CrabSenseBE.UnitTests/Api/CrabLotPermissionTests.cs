using System.Text;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Moq;
using CrabSenseBE.UnitTests;
using System.Text.Json;
using static CrabSenseBE.UnitTests.AuthorizationFixtureExtensions;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;

namespace CrabSenseBE.UnitTests.Api;

/// <summary>
/// Bước 7 — FM tạo và kết thúc lô trong khu được giao.
/// FA và FS không tạo hoặc kết thúc. FM không sửa lô ngoài khu.
/// </summary>
public sealed class CrabLotPermissionTests : IAsyncLifetime
{
    private static readonly Guid AreaA = Guid.Parse("aaaaaaa7-0000-0000-0000-00000000000a");
    private static readonly Guid AreaB = Guid.Parse("bbbbbbb7-0000-0000-0000-00000000000b");
    private static readonly Guid LotB = Guid.Parse("bbbbbbb7-0000-0000-0000-0000000000b1");
    private static readonly Guid AdminA = Guid.Parse("aaaaaaa7-0000-0000-0000-0000000000f1");
    private static readonly Guid AdminC =
    Guid.Parse("aaaaaaa7-0000-0000-0000-0000000000f2");
    private static readonly Guid ManagerA = Guid.Parse("ccccccc7-0000-0000-0000-0000000000f3");
    private static readonly Guid ManagerAB = Guid.Parse("ccccccc7-0000-0000-0000-0000000000f4");
    private static readonly Guid StaffA = Guid.Parse("ddddddd7-0000-0000-0000-0000000000f4");
    private static readonly Guid SystemId = Guid.Parse("eeeeeee7-0000-0000-0000-0000000000f5");
    private static readonly Guid AreaC =
    Guid.Parse("ccccccc7-0000-0000-0000-00000000000c");

private static readonly Guid LotC =
    Guid.Parse("ccccccc7-0000-0000-0000-0000000000c1");

    private readonly List<MediaAsset> _temporaryImages = new();
    private readonly List<CrabLotCreateReceipt> _receipts = new();
    private readonly List<CrabLot> _lots = new();
    private readonly List<CrabLotArea> _links = new();
    private readonly List<Crab> _crabs = new();
    private readonly List<HarvestAssignmentLine> _assignmentLines = new();
    private readonly List<HarvestLine> _harvestLines = new();
    private readonly List<HarvestVoucher> _vouchers = new();
    private int _saves;
    private CrabLot _lotB = null!;
    private CrabLot _closedEmptyLot = null!;
    private PermissionApiFactory _api = null!;
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "crabsense-lot-test-" + Guid.NewGuid().ToString("N"));

    public Task InitializeAsync()
    {
        var admin = new AppUser { Id = AdminA, Role = UserRole.FarmAdministrator, IsActive = true, Username = "fa-a" };
        var adminC = new AppUser
        {
            Id = AdminC,
            Role = UserRole.FarmAdministrator,
            IsActive = true,
            Username = "fa-c"
        };
        var manager = new AppUser { Id = ManagerA, Role = UserRole.FarmManager, IsActive = true, Username = "fm-a" };
        var managerAb = new AppUser { Id = ManagerAB, Role = UserRole.FarmManager, IsActive = true, Username = "fm-ab" };
        var staff = new AppUser { Id = StaffA, Role = UserRole.FarmStaff, IsActive = true, Username = "fs-a" };
        manager.OwningFarmAdministratorId = AdminA;
        managerAb.OwningFarmAdministratorId = AdminA;
        staff.OwningFarmAdministratorId = AdminA;
        var users = new Dictionary<Guid, AppUser>
        {
            [AdminA] = admin,
            [AdminC] = adminC,
            [ManagerA] = manager,
            [ManagerAB] = managerAb,
            [StaffA] = staff
        };
        var areaA = new FarmingArea
        {
            Id = AreaA, Code = "AREA-A01", Name = "Khu A", IsActive = true, Status = FarmStatus.Active,
            Administrators = { admin }
        };
        var areaB = new FarmingArea
        {
            Id = AreaB,
            Code = "AREA-B01",
            Name = "Khu B",
            IsActive = true,
            Status = FarmStatus.Active,
            Administrators = { admin }
        };
        var areaC = new FarmingArea
        {
            Id = AreaC,
            Code = "AREA-C01",
            Name = "Khu C",
            IsActive = true,
            Status = FarmStatus.Active,
            Administrators = { adminC }
        };
        _lotB = new CrabLot
        {
            Id = LotB, LotCode = "LOT-B", Name = "Lô ngoài khu", Quantity = 4, Status = "Pending"
        };
        _lots.Add(_lotB);
        _links.Add(new CrabLotArea { CrabLotId = LotB, FarmingAreaId = AreaB });
        var lotC = new CrabLot
        {
            Id = LotC,
            LotCode = "LOT-C",
            Name = "Lô thuộc Farm Administrator khác",
            Quantity = 5,
            Status = "Pending"
        };

        _lots.Add(lotC);

        _links.Add(new CrabLotArea
        {
            CrabLotId = LotC,
            FarmingAreaId = AreaC
        });
        _closedEmptyLot = new CrabLot
        {
            Id = Guid.NewGuid(),
            LotCode = "LOT-CLOSED",
            Name = "Lô đã kết thúc",
            Quantity = 0,
            Status = "Pending",
            StockedAt = DateTime.UtcNow.AddDays(-2),
            ClosedAt = DateTime.UtcNow.AddDays(-1)
        };
        _lots.Add(_closedEmptyLot);
        _links.Add(new CrabLotArea
        {
            CrabLotId = _closedEmptyLot.Id,
            FarmingAreaId = AreaA
        });



        var lotRepo = Repo(_lots, lot => lot.Id);
        lotRepo.Setup(r => r.AddAsync(It.IsAny<CrabLot>(), It.IsAny<CancellationToken>()))
            .Callback<CrabLot, CancellationToken>((item, _) => _lots.Add(item))
            .Returns(Task.CompletedTask);
        lotRepo.Setup(r => r.Update(It.IsAny<CrabLot>()));
        lotRepo.Setup(r => r.AnyAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<CrabLot, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var linkRepo = Repo(_links, link => link.Id);
        linkRepo.Setup(r => r.AddAsync(It.IsAny<CrabLotArea>(), It.IsAny<CancellationToken>()))
            .Callback<CrabLotArea, CancellationToken>((item, _) => _links.Add(item))
            .Returns(Task.CompletedTask);


var crabRepo = new Mock<IRepository<Crab>>();

crabRepo
    .Setup(repo => repo.GetAllAsync(
        It.IsAny<CancellationToken>()))
    .ReturnsAsync(() => _crabs.ToList());

crabRepo
    .Setup(repo => repo.FindAsync(
        It.IsAny<System.Linq.Expressions.Expression<Func<Crab, bool>>>(),
        It.IsAny<CancellationToken>()))
    .ReturnsAsync((
        System.Linq.Expressions.Expression<Func<Crab, bool>> predicate,
        CancellationToken _) =>
            _crabs.Where(predicate.Compile()).ToList());

// Count all registered crabs matching the requested predicate.
crabRepo
    .Setup(repo => repo.CountAsync(
        It.IsAny<System.Linq.Expressions.Expression<Func<Crab, bool>>>(),
        It.IsAny<CancellationToken>()))
    .ReturnsAsync((
        System.Linq.Expressions.Expression<Func<Crab, bool>> predicate,
        CancellationToken _) =>
            _crabs.Count(predicate.Compile()));


        var uow = new Mock<IUnitOfWork>();

uow.SetupSerializableExecution<
    ApiResponse<CrabLotDto>>();

uow.SetupSerializableExecution<
    ApiResponse<IEnumerable<CrabLotDto>>>();

uow.SetupSerializableExecution<
    ApiResponse>();

        var inspectionAssignments =
            AuthorizationRepository(
                () => Array.Empty<CrabLotInspectionAssignment>());

        uow.Setup(
                unit => unit.CrabLotInspectionAssignments)
            .Returns(inspectionAssignments.Object);


// Existing permission scenarios use legacy crab lots
// without canonical stocking assignments.
var stockingAssignments =
    new Mock<IRepository<CrabLotStockingAssignment>>();

stockingAssignments
    .Setup(repository => repository.FindAsync(
        It.IsAny<System.Linq.Expressions.Expression<
            Func<CrabLotStockingAssignment, bool>>>(),
        It.IsAny<CancellationToken>()))
    .ReturnsAsync(
        Array.Empty<CrabLotStockingAssignment>());

uow.Setup(unit => unit.CrabLotStockingAssignments)
    .Returns(stockingAssignments.Object);

// Legacy closure fixtures contain no canonical stocking summaries.
var stockingSummaries =
    new Mock<IRepository<CrabLotStockingSummary>>();

stockingSummaries
    .Setup(repository => repository.AnyAsync(
        It.IsAny<System.Linq.Expressions.Expression<
            Func<CrabLotStockingSummary, bool>>>(),
        It.IsAny<CancellationToken>()))
    .ReturnsAsync(false);

uow.Setup(unit => unit.CrabLotStockingSummaries)
    .Returns(stockingSummaries.Object);



        uow.SetupAuthorizationGraph(
            users: users.Values,
            areas: new[]
            {
                areaA,
                areaB,
                areaC
            },
            managers: new[]
            {
                CreateManagerAssignment(
                    ManagerA,
                    AreaA,
                    AdminA),

                CreateManagerAssignment(
                    ManagerAB,
                    AreaA,
                    AdminA),

                CreateManagerAssignment(
                    ManagerAB,
                    AreaB,
                    AdminA)
            },
            staff: new[]
            {
                new FarmStaffAssignment
                {
                    Id = Guid.NewGuid(),
                    StaffUserId = StaffA,
                    ManagerUserId = ManagerA,
                    FarmingAreaId = AreaA,
                    AssignedByUserId = AdminA
                }
            });

        var mediaRepo = Repo(_temporaryImages, item => item.Id);
        mediaRepo.Setup(r => r.AddAsync(It.IsAny<MediaAsset>(), It.IsAny<CancellationToken>()))
            .Callback<MediaAsset, CancellationToken>((item, _) => _temporaryImages.Add(item))
            .Returns(Task.CompletedTask);
        var receiptRepo = Repo(_receipts, item => item.Id);
        receiptRepo.Setup(r => r.FirstOrDefaultAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<CrabLotCreateReceipt, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<CrabLotCreateReceipt, bool>> predicate, CancellationToken _) =>
                _receipts.FirstOrDefault(predicate.Compile()));        receiptRepo.Setup(r => r.AddAsync(It.IsAny<CrabLotCreateReceipt>(), It.IsAny<CancellationToken>()))
            .Callback<CrabLotCreateReceipt, CancellationToken>((item, _) => _receipts.Add(item))
            .Returns(Task.CompletedTask);
        uow.Setup(u => u.MediaAssets).Returns(mediaRepo.Object);
        uow.Setup(u => u.CrabLotCreateReceipts).Returns(receiptRepo.Object);
        uow.Setup(u => u.CrabLots).Returns(lotRepo.Object);
        uow.Setup(u => u.CrabLotAreas).Returns(linkRepo.Object);
        uow.Setup(u => u.Crabs).Returns(crabRepo.Object);
        var assignmentLines = new Mock<IRepository<HarvestAssignmentLine>>();
        assignmentLines.Setup(r => r.AnyAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<HarvestAssignmentLine, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<HarvestAssignmentLine, bool>> predicate, CancellationToken _) =>
                _assignmentLines.Any(predicate.Compile()));
        var harvestLines = new Mock<IRepository<HarvestLine>>();
        harvestLines.Setup(r => r.FindAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<HarvestLine, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<HarvestLine, bool>> predicate, CancellationToken _) =>
                _harvestLines.Where(predicate.Compile()).ToList());
        var vouchers = new Mock<IRepository<HarvestVoucher>>();
        vouchers.Setup(r => r.AnyAsync(
                It.IsAny<System.Linq.Expressions.Expression<Func<HarvestVoucher, bool>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<HarvestVoucher, bool>> predicate, CancellationToken _) =>
                _vouchers.Any(predicate.Compile()));
        uow.Setup(u => u.HarvestAssignmentLines).Returns(assignmentLines.Object);
        uow.Setup(u => u.HarvestLines).Returns(harvestLines.Object);
        uow.Setup(u => u.HarvestVouchers).Returns(vouchers.Object);
        uow.Setup(u => u.MoltingRecords).Returns(
            Repo(new List<MoltingRecord>(), record => record.Id).Object);
        var rows = new[] { AreaA, AreaB, AreaC }.Select(area => new FarmingRow
        {
            Id = Guid.NewGuid(), FarmingAreaId = area, IsActive = true, Status = FarmStatus.Active
        }).ToList();
        var boxes = rows.SelectMany(row => Enumerable.Range(0, 50).Select(_ => new Box
        {
            Id = Guid.NewGuid(), FarmingRowId = row.Id, Status = BoxStatuses.Empty
        })).ToList();
        uow.Setup(u => u.FarmingRows).Returns(Repo(rows, row => row.Id).Object);
        uow.Setup(u => u.Boxes).Returns(Repo(boxes, box => box.Id).Object);
        uow.Setup(u => u.CrabBoxAllocations).Returns(Repo(new List<CrabBoxAllocation>(), x => x.Id).Object);
        uow.Setup(u => u.CrabLotStockingAssignments).Returns(Repo(new List<CrabLotStockingAssignment>(), x => x.Id).Object);
        uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => _saves++)
            .ReturnsAsync(1);

        _api = PermissionApiFactory.Create(services =>
        {
            // The production action filter requires a registered DbContext.
            // Its existing non-PostgreSQL path is appropriate for this mock-backed HTTP fixture.
            services.AddDbContext<AppDbContext>(options =>
                options.UseInMemoryDatabase($"lot-permissions-{Guid.NewGuid():N}"));
            services.AddSingleton(uow.Object);
            services.AddSingleton<CrabSenseBE.Domain.Interfaces.IInboundMediaStorage>(sp =>
                new CrabSenseBE.Infrastructure.Services.LocalMediaStorageService(
                    new Microsoft.Extensions.Configuration.ConfigurationBuilder()
                        .AddInMemoryCollection(new Dictionary<string, string?> { ["MediaStorage:LocalRoot"] = _storageRoot })
                        .Build(),
                    sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<CrabSenseBE.Infrastructure.Services.LocalMediaStorageService>>()));
            services.AddSingleton(new Mock<IPublicImageStorage>().Object);
            services.AddScoped<IFarmLotService, FarmLotService>();
        });
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _api.DisposeAsync();
        if (Directory.Exists(_storageRoot))
            Directory.Delete(_storageRoot, recursive: true);
    }

    [Fact]
    public async Task Temporary_upload_is_private_and_can_be_consumed_by_owner()
    {
        using var bitmap = new SkiaSharp.SKBitmap(2, 2);
        using var png = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(png.ToArray());
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
        form.Add(file, "file", "lot.png");
        using var upload = await _api.SendAsync(AppRoles.FarmManager, ManagerA, HttpMethod.Post,
            "/api/crab-lots/temporary-images", form, null);
        Assert.Equal(200, (int)upload.StatusCode);
        using var response = JsonDocument.Parse(await upload.Content.ReadAsStringAsync());
        var id = response.RootElement.GetProperty("data").GetGuid();
        var asset = Assert.Single(_temporaryImages.Where(x => x.Id == id));
        Assert.Equal(ManagerA, asset.UploadedBy);
        Assert.Equal(AdminA, asset.RelatedEntityId);
        Assert.False(asset.IsShared);
        var stored = Path.Combine(_storageRoot, asset.StorageKey.Replace('/', Path.DirectorySeparatorChar));
        Assert.Equal(png.ToArray(), await File.ReadAllBytesAsync(stored));
        var payload = JsonSerializer.Serialize(new { name = "Lô storage", supplierName = "NCC",
            quantity = 2, totalWeightKg = 0.4m, farmingAreaIds = new[] { AreaA },
            temporaryAttachmentIds = new[] { id } });
        using var created = await _api.SendAsync(AppRoles.FarmManager, ManagerA, HttpMethod.Post,
            "/api/crab-lots", new StringContent(payload, Encoding.UTF8, "application/json"), Guid.NewGuid().ToString());
        Assert.Equal(200, (int)created.StatusCode);
        Assert.Equal("CrabLot", asset.RelatedEntityType);
        Assert.True(File.Exists(stored));
    }

    [Fact]
    public async Task Create_rejects_expired_and_other_users_temporary_images()
    {
        var expired = new MediaAsset { UploadedBy = ManagerA, RelatedEntityType = "CrabLotTemporary",
            RelatedEntityId = AdminA, CreatedAt = DateTime.UtcNow.AddDays(-8) };
        var other = new MediaAsset { UploadedBy = ManagerAB, RelatedEntityType = "CrabLotTemporary",
            RelatedEntityId = AdminA, CreatedAt = DateTime.UtcNow };
        _temporaryImages.AddRange([expired, other]);
        foreach (var image in new[] { expired, other })
        {
            var payload = JsonSerializer.Serialize(new { name = "Lô kiểm tra", supplierName = "NCC",
                quantity = 1, totalWeightKg = 0.2m, farmingAreaIds = new[] { AreaA },
                temporaryAttachmentIds = new[] { image.Id } });
            using var response = await _api.SendAsync(AppRoles.FarmManager, ManagerA, HttpMethod.Post,
                "/api/crab-lots", new StringContent(payload, Encoding.UTF8, "application/json"), Guid.NewGuid().ToString());
            Assert.Equal(409, (int)response.StatusCode);
        }
        Assert.DoesNotContain(_lots, x => x.Name == "Lô kiểm tra");
        Assert.Equal("CrabLotTemporary", expired.RelatedEntityType);
        Assert.Equal("CrabLotTemporary", other.RelatedEntityType);
    }

    [Fact]
    public async Task Create_replays_same_key_and_rejects_changed_payload()
    {
        var image = new MediaAsset { UploadedBy = ManagerA, RelatedEntityType = "CrabLotTemporary", RelatedEntityId = AdminA };
        _temporaryImages.Add(image);
        var key = Guid.NewGuid().ToString();
        var payload = System.Text.Json.JsonSerializer.Serialize(new
        {
            name = "Lô retry", supplierName = "Nhà cung cấp", quantity = 2, totalWeightKg = 0.4m,
            farmingAreaIds = new[] { AreaA }, temporaryAttachmentIds = new[] { image.Id }
        });
        async Task<HttpResponseMessage> Post(string json, string? requestKey)
            => await _api.SendAsync(AppRoles.FarmManager, ManagerA, HttpMethod.Post, "/api/crab-lots",
                new StringContent(json, Encoding.UTF8, "application/json"), requestKey);
        using var first = await Post(payload, key);
        Assert.Equal(200, (int)first.StatusCode);
        var firstBody = await first.Content.ReadAsStringAsync();
        using var retry = await Post(payload, key);
        Assert.Equal(200, (int)retry.StatusCode);
        Assert.Equal(firstBody, await retry.Content.ReadAsStringAsync());
        var changedPayload = System.Text.Json.Nodes.JsonNode.Parse(payload)!.AsObject();
        changedPayload["name"] = "Lô khác";
        using var changed = await Post(changedPayload.ToJsonString(), key);
        Assert.Equal(409, (int)changed.StatusCode);
        using var missingKey = await Post(payload, null);
        Assert.Equal(400, (int)missingKey.StatusCode);
        using var missingImages = await Post("{\"name\":\"Lô thiếu ảnh\",\"supplierName\":\"NCC\",\"quantity\":2,\"totalWeightKg\":0.4,\"farmingAreaId\":\"" + AreaA + "\"}", Guid.NewGuid().ToString());
        Assert.Equal(400, (int)missingImages.StatusCode);
        var wrongFarmImage = new MediaAsset { UploadedBy = ManagerA, RelatedEntityType = "CrabLotTemporary", RelatedEntityId = Guid.NewGuid() };
        _temporaryImages.Add(wrongFarmImage);
        var wrongFarmPayload = System.Text.Json.Nodes.JsonNode.Parse(payload)!.AsObject();
        wrongFarmPayload["temporaryAttachmentIds"] = new System.Text.Json.Nodes.JsonArray(wrongFarmImage.Id.ToString());
        using var wrongFarm = await Post(wrongFarmPayload.ToJsonString(), Guid.NewGuid().ToString());
        Assert.Equal(409, (int)wrongFarm.StatusCode);
        Assert.Single(_lots.Where(l => l.Name == "Lô retry"));
        Assert.Single(_receipts.Where(r => r.RequestKey == key));
        Assert.Equal("CrabLot", image.RelatedEntityType);
    }
    [Fact]
    public async Task Farm_manager_creates_and_closes_lot_in_assigned_area_only()
    {
        var failures = new List<string>();
        var createA = $"{{\"name\":\"Lô A\",\"quantity\":10,\"supplierName\":\"Supplier A\",\"totalWeightKg\":2,\"farmingAreaId\":\"{AreaA}\"}}";
        var createB = $"{{\"name\":\"Lô B mới\",\"quantity\":4,\"supplierName\":\"Supplier A\",\"totalWeightKg\":1,\"farmingAreaId\":\"{AreaB}\"}}";
        var createAB =
            $"{{\"name\":\"Lô A+B\",\"quantity\":6,\"supplierName\":\"Supplier A\",\"totalWeightKg\":1,\"farmingAreaIds\":[\"{AreaA}\",\"{AreaB}\"]}}";
        var rename = "{\"name\":\"Sửa trái khu\"}";

        var created = await Send(
            AppRoles.FarmManager,
            ManagerA,
            HttpMethod.Post,
            "/api/crab-lots",
            createA);

        var createdBody = await created.Content.ReadAsStringAsync();

        if ((int)created.StatusCode is not (200 or 201))
        {
            failures.Add(
                $"FM tạo lô đúng khu: mong đợi 200, " +
                $"nhận {(int)created.StatusCode}. {createdBody}");
        }
        else
        {
            using var document = JsonDocument.Parse(createdBody);

            var data = document.RootElement.GetProperty("data");

            if (!data.TryGetProperty("closedAt", out var closedAt)
                || closedAt.ValueKind != JsonValueKind.Null)
            {
                failures.Add(
                    "A newly created crab lot must not have ClosedAt.");
            }

            if (!data.TryGetProperty("status", out var status)
                || status.GetString() != CrabLotStatuses.Pending)
            {
                failures.Add(
                    "A newly created crab lot must have Pending status.");
            }

            if (!data.TryGetProperty("placedCount", out var placedCount)
                || placedCount.GetInt32() != 0)
            {
                failures.Add(
                    "A newly created crab lot must have zero registered crabs.");
            }

            if (!data.TryGetProperty(
                    "farmingAreaIds",
                    out var farmingAreaIds)
                || farmingAreaIds.ValueKind != JsonValueKind.Array
                || farmingAreaIds.GetArrayLength() != 1
                || farmingAreaIds[0].GetGuid() != AreaA)
            {
                failures.Add(
                    "The creation response must contain the assigned farming area.");
            }

            if (!data.TryGetProperty("stockedAt", out var stockedAt)
                || stockedAt.ValueKind != JsonValueKind.Null)
            {
                failures.Add(
                    "A newly created crab lot must not have StockedAt.");
            }

            if (!data.TryGetProperty("workflowStatus", out var workflowStatus)
                || workflowStatus.GetString() != CrabLotStatuses.Pending)
            {
                failures.Add(
                    "A newly created crab lot must have Pending workflow status.");
            }
        }
        await Expect(failures, "FM đủ quyền A+B tạo lô nhiều khu", 200,
            AppRoles.FarmManager, ManagerAB, HttpMethod.Post,
            "/api/crab-lots", createAB);

        var lotA = _lots.SingleOrDefault(lot => lot.Name == "Lô A");
        if (lotA is null || !_links.Any(link => link.CrabLotId == lotA.Id && link.FarmingAreaId == AreaA))
            failures.Add("Lô vừa tạo không gắn khu được phân công.");

        var multiAreaLot = _lots.SingleOrDefault(
            lot => lot.Name == "Lô A+B");

        if (multiAreaLot is null)
        {
            failures.Add(
                "Authorized multi-area crab lot creation failed.");
        }
        else
        {
            var linkedAreas = _links
                .Where(link => link.CrabLotId == multiAreaLot.Id)
                .Select(link => link.FarmingAreaId)
                .ToList();

            if (linkedAreas.Count != 2
                || !linkedAreas.Contains(AreaA)
                || !linkedAreas.Contains(AreaB))
            {
                failures.Add(
                    "A multi-area crab lot must persist exactly its requested areas.");
            }

            if (multiAreaLot.Status != CrabLotStatuses.Pending
                || multiAreaLot.StockedAt.HasValue
                || multiAreaLot.ClosedAt.HasValue)
            {
                failures.Add(
                    "Multi-area creation must preserve the initial workflow state.");
            }

            if (_crabs.Any(
                crab => crab.CrabLotId == multiAreaLot.Id))
            {
                failures.Add(
                    "Crab lot creation must not register individual crabs.");
            }
        }

        var savesAfterCreate = _saves;

        var lotsBeforeRejectedCreation = _lots.Count;
        var linksBeforeRejectedCreation = _links.Count;
        var crabsBeforeRejectedCreation = _crabs.Count;

        var createWithEmptyArea =
            $"{{\"name\":\"Invalid empty area\"," +
            $"\"quantity\":10,\"supplierName\":\"Supplier A\",\"totalWeightKg\":2," +
            $"\"farmingAreaIds\":[\"{AreaA}\",\"{Guid.Empty}\"]}}";

        await Expect(
            failures,
            "FM cannot create a lot containing an empty area identifier",
            400,
            AppRoles.FarmManager,
            ManagerA,
            HttpMethod.Post,
            "/api/crab-lots",
            createWithEmptyArea);

        var createWithoutAreas =
            "{\"name\":\"Missing areas\",\"quantity\":10,\"supplierName\":\"Supplier A\",\"totalWeightKg\":2}";

        await Expect(
            failures,
            "FM cannot create a lot without farming areas",
            400,
            AppRoles.FarmManager,
            ManagerA,
            HttpMethod.Post,
            "/api/crab-lots",
            createWithoutAreas);

        var createWithUnassignedArea =
            $"{{\"name\":\"Unauthorized multi-area lot\"," +
            $"\"quantity\":10,\"supplierName\":\"Supplier A\",\"totalWeightKg\":2," +
            $"\"farmingAreaIds\":[\"{AreaA}\",\"{AreaB}\"]}}";

        await Expect(
            failures,
            "FM cannot create a multi-area lot with an unassigned area",
            403,
            AppRoles.FarmManager,
            ManagerA,
            HttpMethod.Post,
            "/api/crab-lots",
            createWithUnassignedArea);

        var createWithCrossOwnerArea =
            $"{{\"name\":\"Cross-owner lot\"," +
            $"\"quantity\":10,\"supplierName\":\"Supplier A\",\"totalWeightKg\":2," +
            $"\"farmingAreaIds\":[\"{AreaA}\",\"{AreaC}\"]}}";

        await Expect(
            failures,
            "FM cannot create a lot across Farm Administrator ownership boundaries",
            403,
            AppRoles.FarmManager,
            ManagerAB,
            HttpMethod.Post,
            "/api/crab-lots",
            createWithCrossOwnerArea);

        if (_saves != savesAfterCreate
            || _lots.Count != lotsBeforeRejectedCreation
            || _links.Count != linksBeforeRejectedCreation
            || _crabs.Count != crabsBeforeRejectedCreation)
        {
            failures.Add(
                "Rejected crab lot creation requests must not mutate data.");
        }


using (var faRead = await Send(
    AppRoles.FarmAdministrator,
    AdminA,
    HttpMethod.Get,
    "/api/crab-lots",
    "{}"))
{
    var body = await faRead.Content.ReadAsStringAsync();

    if ((int)faRead.StatusCode != 200)
    {
        failures.Add(
            $"FA đọc danh sách lô: mong đợi 200, "
            + $"nhận {(int)faRead.StatusCode}. {body}");
    }
    else
    {
        using var document = JsonDocument.Parse(body);

        var lotCodes = document.RootElement
            .GetProperty("data")
            .EnumerateArray()
            .Select(item =>
                item.GetProperty("lotCode").GetString())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (!lotCodes.Contains("LOT-B")
            || lotCodes.Contains("LOT-C"))
        {
            failures.Add(
                "FA phải thấy lô thuộc khu sở hữu "
                + "và không được thấy lô thuộc "
                + "Farm Administrator khác. "
                + body);
        }
    }
}




using (var fsRead = await Send(
    AppRoles.FarmStaff,
    StaffA,
    HttpMethod.Get,
    "/api/crab-lots",
    "{}"))
{
    var body = await fsRead.Content.ReadAsStringAsync();

    if ((int)fsRead.StatusCode != 200)
    {
        failures.Add(
            $"FS đọc danh sách lô: mong đợi 200, "
            + $"nhận {(int)fsRead.StatusCode}. {body}");
    }
    else
    {
        using var document = JsonDocument.Parse(body);

        var lotCodes = document.RootElement
            .GetProperty("data")
            .EnumerateArray()
            .Select(item =>
                item.GetProperty("lotCode").GetString())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (!lotCodes.Contains("LOT-CLOSED")
            || lotCodes.Contains("LOT-B")
            || lotCodes.Contains("LOT-C"))
        {
            failures.Add(
                "FS xem danh sách không được giới hạn "
                + "theo khu A. "
                + body);
        }
    }
}


        await Expect(failures, "FA tạo lô", 403, AppRoles.FarmAdministrator, AdminA, HttpMethod.Post, "/api/crab-lots", createA);
        await Expect(failures, "FS tạo lô", 403, AppRoles.FarmStaff, StaffA, HttpMethod.Post, "/api/crab-lots", createA);
        await Expect(failures, "SA xem lô", 403, AppRoles.SystemAdministrator, SystemId, HttpMethod.Get, "/api/crab-lots", "{}");
        await Expect(failures, "SA tạo lô", 403, AppRoles.SystemAdministrator, SystemId, HttpMethod.Post, "/api/crab-lots", createA);
        await Expect(failures, "FM sửa lô ngoài khu", 403, AppRoles.FarmManager, ManagerA, HttpMethod.Put, $"/api/crab-lots/{LotB}", rename);
        if (_saves != savesAfterCreate)
            failures.Add("Request bị từ chối vẫn lưu lô.");
        if (_lotB.Name != "Lô ngoài khu")
            failures.Add("FM đã sửa được lô ngoài khu được giao.");
        if (_lots.Any(lot => lot.Name == "Lô B mới"))
            failures.Add("FM tạo được lô ở khu không được giao.");

        var savesBeforeClosedDelete = _saves;
        await Expect(failures, "FM xóa lô đã kết thúc", 409,
            AppRoles.FarmManager, ManagerA, HttpMethod.Delete,
            $"/api/crab-lots/{_closedEmptyLot.Id}", "{}");
        if (_saves != savesBeforeClosedDelete || !_lots.Contains(_closedEmptyLot))
            failures.Add("Request xóa lô đã kết thúc đã làm thay đổi dữ liệu lịch sử.");

        await Expect(failures, "FM tạo lô khu khác", 403, AppRoles.FarmManager, ManagerA, HttpMethod.Post, "/api/crab-lots", createB);

        if (lotA is not null)
        {
            var savesBeforeAddingArea = _saves;
            var originalName = lotA.Name;
            var addUnassignedArea =
                $"{{\"name\":\"Không được đổi\",\"farmingAreaIds\":[\"{AreaA}\",\"{AreaB}\"]}}";
            await Expect(failures, "FM thêm khu chưa được phân công vào lô", 403,
                AppRoles.FarmManager, ManagerA, HttpMethod.Put,
                $"/api/crab-lots/{lotA.Id}", addUnassignedArea);
            if (_saves != savesBeforeAddingArea
                || lotA.Name != originalName
                || _links.Any(link => link.CrabLotId == lotA.Id && link.FarmingAreaId == AreaB))
            {
                failures.Add("Request thêm khu chưa được phân công đã thay đổi dữ liệu lô.");
            }

            // A newly created lot cannot be closed before stocking starts.
            var savesBeforeStocking = _saves;

            await Expect(
                failures,
                "FM cannot close a lot before stocking starts",
                400,
                AppRoles.FarmManager,
                ManagerA,
                HttpMethod.Post,
                $"/api/crab-lots/{lotA.Id}/close",
                "{\"disposition\":\"Continue raising\"}");

            if (lotA.StockedAt is not null
                || lotA.ClosedAt is not null
                || _saves != savesBeforeStocking)
            {
                failures.Add(
                    "Closing a lot before stocking starts must not mutate data.");
            }

            // Arrange a started stocking workflow.
            // The dedicated Start Stocking operation is implemented
            // in a later WF-01 step.
            var stockingStartedAt = DateTime.UtcNow;

            lotA.Status = CrabLotStatuses.Allocating;
            lotA.StockedAt = stockingStartedAt;

            _crabs.Add(new Crab
            {
                CrabLotId = lotA.Id,
                Code = "CUA-1",
                Status = CrabStatus.Alive,
                MoltedAt = null,
                StockedAt = stockingStartedAt
            });
            await Expect(failures, "FM kết thúc khi còn cua chưa lột mà không có phương án", 400,
                AppRoles.FarmManager, ManagerA, HttpMethod.Post, $"/api/crab-lots/{lotA.Id}/close", "{}");
            if (lotA.ClosedAt is not null)
                failures.Add("Lô bị ghi ngày kết thúc dù chưa có phương án xử lý.");

            var close = "{\"disposition\":\"Theo dõi tiếp đến khi lột\"}";
            var closed = await Send(AppRoles.FarmManager, ManagerA, HttpMethod.Post, $"/api/crab-lots/{lotA.Id}/close", close);
            var closedBody = await closed.Content.ReadAsStringAsync();
            if ((int)closed.StatusCode is not (200 or 201))
                failures.Add($"FM kết thúc lô đúng khu: mong đợi 200, nhận {(int)closed.StatusCode}. {closedBody}");
            if (lotA.ClosedAt is null || lotA.UnmoltedCountAtClose != 1 || lotA.CloseDisposition != "Theo dõi tiếp đến khi lột")
                failures.Add("Kết thúc lô không ghi ngày kết thúc, số cua chưa lột và phương án xử lý.");
            if (lotA.UpdatedAt == lotA.ClosedAt)
                failures.Add("Ngày kết thúc lô đang lấy từ UpdatedAt.");
            if (lotA.Status != CrabLotStatuses.Allocating)
            {
                failures.Add(
                    "Closing the farming lifecycle must preserve " +
                    "the existing workflow status.");
            }

            var savesAfterClose = _saves;
            var closedName = lotA.Name;
            await Expect(failures, "FM kết thúc lô lần hai", 409,
                AppRoles.FarmManager, ManagerA, HttpMethod.Post, $"/api/crab-lots/{lotA.Id}/close", close);
            await Expect(failures, "FM sửa lô đã kết thúc", 409,
                AppRoles.FarmManager, ManagerA, HttpMethod.Put, $"/api/crab-lots/{lotA.Id}",
                "{\"name\":\"Không được đổi\"}");
            if (_saves != savesAfterClose || lotA.Name != closedName)
                failures.Add("Request trên lô đã kết thúc vẫn thay đổi dữ liệu.");

            await Expect(failures, "FA kết thúc lô", 403, AppRoles.FarmAdministrator, AdminA, HttpMethod.Post, $"/api/crab-lots/{lotA.Id}/close", close);
            await Expect(failures, "FS kết thúc lô", 403, AppRoles.FarmStaff, StaffA, HttpMethod.Post, $"/api/crab-lots/{lotA.Id}/close", close);

            _links.Add(new CrabLotArea { CrabLotId = lotA.Id, FarmingAreaId = AreaB });
            using var partialRead = await Send(
                AppRoles.FarmManager, ManagerA, HttpMethod.Get, $"/api/crab-lots/{lotA.Id}", "{}");
            var partialBody = await partialRead.Content.ReadAsStringAsync();
            if ((int)partialRead.StatusCode != 200
                || partialBody.Contains(AreaB.ToString(), StringComparison.OrdinalIgnoreCase)
                || !partialBody.Contains("\"isPartialScope\":true", StringComparison.OrdinalIgnoreCase))
            {
                failures.Add("READ lô nhiều khu làm lộ khu ngoài phạm vi hoặc không đánh dấu dữ liệu một phần.");
            }

            var savesBeforePartialManage = _saves;
            await Expect(failures, "FM chỉ có khu A sửa lô A+B", 403,
                AppRoles.FarmManager, ManagerA, HttpMethod.Put, $"/api/crab-lots/{lotA.Id}",
                "{\"name\":\"Không được sửa toàn lô\"}");
            await Expect(failures, "FM chỉ có khu A xóa lô A+B", 403,
                AppRoles.FarmManager, ManagerA, HttpMethod.Delete, $"/api/crab-lots/{lotA.Id}", "{}");
            await Expect(failures, "FM chỉ có khu A kết thúc lô A+B", 403,
                AppRoles.FarmManager, ManagerA, HttpMethod.Post, $"/api/crab-lots/{lotA.Id}/close", close);
            if (_saves != savesBeforePartialManage || lotA.Name != closedName)
                failures.Add("Request MANAGE lô nhiều khu bị từ chối vẫn thay đổi dữ liệu.");
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Manager_close_conflicts_until_harvest_reservation_is_resolved(bool assignment)
    {
        var lot = new CrabLot
        {
            Id = Guid.NewGuid(), LotCode = "LOT-RESERVED", Name = "Lô chờ thu hoạch",
            Quantity = 1, StockedAt = DateTime.UtcNow.AddDays(-2)
        };
        _lots.Add(lot);
        _links.Add(new CrabLotArea { CrabLotId = lot.Id, FarmingAreaId = AreaA });
        var crab = new Crab { Id = Guid.NewGuid(), CrabLotId = lot.Id, Code = "CUA-RESERVED", Status = CrabStatus.Alive };
        _crabs.Add(crab);
        var assignmentLine = new HarvestAssignmentLine
        {
            CrabId = crab.Id, Status = HarvestAssignmentLineStatus.InProgress
        };
        var voucher = new HarvestVoucher { Id = Guid.NewGuid(), Status = HarvestStatus.Approved };
        if (assignment)
            _assignmentLines.Add(assignmentLine);
        else
        {
            _vouchers.Add(voucher);
            _harvestLines.Add(new HarvestLine { CrabId = crab.Id, HarvestVoucherId = voucher.Id });
        }

        var path = $"/api/crab-lots/{lot.Id}/close";
        const string body = "{\"disposition\":\"Tiếp tục theo dõi\"}";
        var before = _saves;
        using (var forbidden = await Send(AppRoles.FarmStaff, StaffA, HttpMethod.Post, path, body))
            Assert.Equal(403, (int)forbidden.StatusCode);
        using (var blocked = await Send(AppRoles.FarmManager, ManagerA, HttpMethod.Post, path, body))
            Assert.Equal(409, (int)blocked.StatusCode);
        Assert.Null(lot.ClosedAt);
        Assert.Equal(before, _saves);

        assignmentLine.Status = HarvestAssignmentLineStatus.Skipped;
        voucher.Status = HarvestStatus.Cancelled;
        using var closed = await Send(AppRoles.FarmManager, ManagerA, HttpMethod.Post, path, body);
        Assert.Equal(200, (int)closed.StatusCode);
        Assert.NotNull(lot.ClosedAt);
        Assert.Equal(before + 1, _saves);
    }

    private static Mock<IRepository<T>> Repo<T>(IList<T> items, Func<T, Guid> id) where T : class
    {
        var repo = new Mock<IRepository<T>>();
        repo.Setup(r => r.Query()).Returns(() => items.AsQueryable());
        repo.Setup(r => r.FindAsync(It.IsAny<System.Linq.Expressions.Expression<Func<T, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((System.Linq.Expressions.Expression<Func<T, bool>> predicate, CancellationToken _) =>
                items.Where(predicate.Compile()).ToList());
        repo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => items.ToList());
        repo.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid key, CancellationToken _) => items.FirstOrDefault(item => id(item) == key));
        return repo;
    }

    private async Task Expect(
        List<string> failures, string name, int expected,
        string role, Guid userId, HttpMethod method, string path, string json)
    {
        using var response = await Send(role, userId, method, path, json);
        var actual = (int)response.StatusCode;
        if (actual != expected)
            failures.Add($"{name}: mong đợi {expected}, nhận {actual}. {await response.Content.ReadAsStringAsync()}");
    }

    private Task<HttpResponseMessage> Send(string role, Guid userId, HttpMethod method, string path, string json)
    {
        string? key = null;
        if (method == HttpMethod.Post && path == "/api/crab-lots")
        {
            key = Guid.NewGuid().ToString();
            var image = new MediaAsset { UploadedBy = userId, RelatedEntityType = "CrabLotTemporary", RelatedEntityId = AdminA };
            _temporaryImages.Add(image);
            var node = System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject();
            node["temporaryAttachmentIds"] = new System.Text.Json.Nodes.JsonArray(image.Id.ToString());
            json = node.ToJsonString();
        }
        var content = new StringContent(json, Encoding.UTF8, "application/json");
        return _api.SendAsync(role, userId, method, path, content, key);
    }
}