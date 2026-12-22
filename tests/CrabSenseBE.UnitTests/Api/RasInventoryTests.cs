using System.Net;
using System.Net.Http.Json;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.IoT;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Infrastructure.Persistence;
using CrabSenseBE.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using static CrabSenseBE.UnitTests.AuthorizationFixtureExtensions;

namespace CrabSenseBE.UnitTests.Api;

public sealed class RasInventoryTests : IAsyncLifetime
{
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Guid _adminId = Guid.NewGuid();
    private readonly Guid _areaId = Guid.NewGuid();
    private PermissionApiFactory _api = null!;
    private string Path => $"/api/areas/{_areaId}/ras-flow";

    public Task InitializeAsync()
    {
        var admin = CreateAdministrator(_adminId);
        var area = CreateOwnedArea(_areaId, admin);
        var repo = new UnitOfWork(_db);
        var uow = new Mock<IUnitOfWork>();
        uow.SetupAuthorizationGraph([admin], [area], [], []);
        uow.SetupGet(u => u.WaterSystems).Returns(repo.WaterSystems);
        uow.SetupGet(u => u.RasComponents).Returns(repo.RasComponents);
        uow.SetupGet(u => u.WaterFlows).Returns(repo.WaterFlows);
        uow.SetupGet(u => u.RasEquipment).Returns(repo.RasEquipment);
        uow.SetupGet(u => u.Sensors).Returns(repo.Sensors);
        uow.SetupGet(u => u.OperationLogs).Returns(repo.OperationLogs);
        uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns((CancellationToken ct) => repo.SaveChangesAsync(ct));
        // EF's in-memory provider has no relational transactions.
        uow.Setup(u => u.ExecuteSerializableAsync(
                It.IsAny<Func<CancellationToken, Task<(FarmingArea, WaterSystem)>>>(), It.IsAny<CancellationToken>()))
            .Returns((Func<CancellationToken, Task<(FarmingArea, WaterSystem)>> action, CancellationToken ct) => action(ct));
        _api = PermissionApiFactory.Create(services =>
        {
            services.AddSingleton(uow.Object);
            services.AddSingleton(Mock.Of<IEdgeCommandService>());
            services.AddScoped<IRasFlowService, RasFlowService>();
        });
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _api.DisposeAsync();
        await _db.DisposeAsync();
    }

    private async Task<RasFlowDiagramDto?> Send(HttpMethod method, string route = "", object? body = null,
        HttpStatusCode expected = HttpStatusCode.OK)
    {
        _db.ChangeTracker.Clear();
        using var response = await _api.SendAsync(AppRoles.FarmAdministrator, _adminId, method, Path + route,
            body is null ? null : JsonContent.Create(body));
        Assert.True(response.StatusCode == expected, $"{method} {route} {response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return response.IsSuccessStatusCode
            ? (await response.Content.ReadFromJsonAsync<ApiResponse<RasFlowDiagramDto>>())!.Data : null;
    }

    [Fact]
    public async Task Template_is_opt_in_closed_and_cannot_overwrite_a_system()
    {
        var empty = (await Send(HttpMethod.Get))!;
        Assert.Empty(empty.Nodes);
        Assert.Empty(_db.WaterSystems);
        Assert.Equal(8, empty.SimulationTemplate.Nodes.Count);
        var created = (await Send(HttpMethod.Post, "/template"))!;
        Assert.Equal(8, created.Nodes.Count);
        Assert.Equal(8, created.Flows.Count);
        Assert.Equal(13, created.Nodes.Sum(n => n.Equipment.Count));
        Assert.Equal(0, created.OnlineCount);
        Assert.All(created.Nodes, n =>
        {
            Assert.False(n.HasRelay);
            Assert.Null(n.IsOn);
            Assert.Null(n.RelayDeviceId);
            Assert.All(n.Equipment, e => Assert.Equal(n.Id, e.RasComponentId));
        });
        await Send(HttpMethod.Post, "/template", expected: HttpStatusCode.Conflict);
        var saved = (await Send(HttpMethod.Get))!;
        Assert.Equal(created.Nodes.Select(n => n.Id), saved.Nodes.Select(n => n.Id));
        Assert.Equal(13, _db.RasEquipment.Count());
        foreach (var link in saved.SimulationTemplate.Flows)
            Assert.Contains(saved.Flows, flow =>
                flow.FromComponentId == saved.Nodes.Single(n => n.NodeCode == link.From).Id &&
                flow.ToComponentId == saved.Nodes.Single(n => n.NodeCode == link.To).Id);
    }

    [Fact]
    public async Task Manual_component_and_equipment_stay_scoped_after_reloading()
    {
        var first = (await Send(HttpMethod.Post, "/nodes",
            new { nodeCode = "drum", displayLabel = "Trống lọc" }))!;
        var drum = Assert.Single(first.Nodes);
        Assert.Empty(drum.Equipment);
        Assert.Empty(first.Flows);
        await Send(HttpMethod.Post, "/template", expected: HttpStatusCode.Conflict);
        var other = (await Send(HttpMethod.Post, "/nodes",
            new { nodeCode = "bio", displayLabel = "Bể vi sinh", capacity = 200 }))!.Nodes.Last();
        var route = $"/nodes/{drum.Id}/equipment";
        var spec = new { code = " bom01 ", name = "Bơm rửa", type = "WASH_PUMP", speedLevels = 5 };
        var result = (await Send(HttpMethod.Post, route, spec))!;
        var item = Assert.Single(result.Nodes.First().Equipment);
        Assert.Equal("BOM01", item.Code);
        Assert.Equal(5, item.SpeedLevels);
        await Send(HttpMethod.Post, route, new { code = "BOM01", name = "Bơm", type = "PUMP" }, HttpStatusCode.Conflict);
        await Send(HttpMethod.Post, route, new { code = "MA", name = "Van", type = "VALVE", speedLevels = 5 }, HttpStatusCode.BadRequest);
        await Send(HttpMethod.Post, route, new { code = "M", name = "Quay trống", type = "DRUM_MOTOR" });
        await Send(HttpMethod.Put, route + "/" + item.Id, spec with { name = "Đã sửa" });
        await Send(HttpMethod.Post, $"/nodes/{other.Id}/equipment", spec);
        await Send(HttpMethod.Delete, $"/nodes/{other.Id}/equipment/{item.Id}", expected: HttpStatusCode.NotFound);
        await Send(HttpMethod.Post, $"/nodes/{Guid.NewGuid()}/equipment", spec, HttpStatusCode.NotFound);
        using var wrongArea = await _api.SendAsync(AppRoles.FarmAdministrator, _adminId,
            HttpMethod.Post, $"/api/areas/{Guid.NewGuid()}/ras-flow/template");
        Assert.Equal(HttpStatusCode.Forbidden, wrongArea.StatusCode);
        var loaded = (await Send(HttpMethod.Get))!;
        Assert.Equal(2, loaded.Nodes.First().Equipment.Count);
        Assert.Equal("Đã sửa", loaded.Nodes.First().Equipment.Single(e => e.Id == item.Id).Name);
        var removed = (await Send(HttpMethod.Delete, route + "/" + item.Id))!;
        Assert.Single(removed.Nodes.First().Equipment);
        Assert.Single(removed.Nodes.Last().Equipment);
        Assert.Empty(removed.Flows);
    }
}
