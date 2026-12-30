using System.Text.Json;
using CrabSenseBE.Api.Services;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CrabSenseBE.Api.Controllers;

[ApiController]
[Route("api/areas/{areaId:guid}/water-bench")]
[Authorize(Roles = AppRoles.FarmManage)]
public sealed class WaterBenchControlController(AppDbContext db, IUnitOfWork uow,
    ICurrentUserService user, IConfiguration configuration) : ControllerBase
{
    [HttpGet("control")]
    public async Task<IActionResult> Control(Guid areaId, CancellationToken ct)
    {
        await new FarmAreaScope(uow, user).EnsureAsync(areaId, true, ct);
        Response.Headers.CacheControl = "no-store";
        var station = await WaterBenchConfiguration.Active(db, areaId).AsNoTracking().SingleOrDefaultAsync(ct);
        if (station is null) return Ok(ApiResponse<object?>.Ok(null));
        var snapshot = await db.WaterBenchControlSnapshots.AsNoTracking().SingleOrDefaultAsync(x => x.StationId == station.Id, ct);
        var commands = await db.WaterBenchOperatorCommands.AsNoTracking().Where(x => x.StationId == station.Id)
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Take(30).ToListAsync(ct);
        var now = DateTime.UtcNow;
        foreach (var command in commands) WaterBenchOperatorPolicy.Expire(command, now);
        return Ok(ApiResponse<object>.Ok(new
        {
            stationId = station.Id, station.ConfigurationVersion, receivedAt = snapshot?.ReceivedAt, observedAt = snapshot?.ObservedAt,
            stale = !WaterBenchOperatorPolicy.Fresh(snapshot, station.ConfigurationVersion, now),
            hardwareControlDisabled = WaterBenchControlAccess.IsDisabled(configuration, station),
            status = snapshot is null ? (JsonElement?)null : JsonSerializer.Deserialize<JsonElement>(snapshot.StatusJson),
            schedule = snapshot is null ? (JsonElement?)null : JsonSerializer.Deserialize<JsonElement>(snapshot.ScheduleJson),
            commands = commands.Select(WaterBenchOperatorPolicy.View), physicalCompletionConfirmed = false
        }));
    }

    // Explicitly requested templates. A firmware-acknowledged command can be reused as a draft,
    // but only the current Kiosk session knows what is still staged in board RAM.
    [HttpGet("control/pump-profiles")]
    public async Task<IActionResult> PumpProfiles(Guid areaId, CancellationToken ct)
    {
        await new FarmAreaScope(uow, user).EnsureAsync(areaId, true, ct);
        Response.Headers.CacheControl = "no-store";
        var station = await WaterBenchConfiguration.Active(db, areaId).AsNoTracking().SingleOrDefaultAsync(ct);
        if (station is null) return Ok(ApiResponse<object?>.Ok(null));
        var profiles = new List<object>();
        var seen = new HashSet<(string,int)>();
        var rows = db.WaterBenchOperatorCommands.AsNoTracking()
            .Where(x => x.StationId == station.Id && x.Status == "acknowledged" &&
                (x.Action == "assayProfile" || x.Action == "cleanProfile"))
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Select(x => new { x.RequestJson, x.CreatedAt, x.Action }).AsAsyncEnumerable();
        await foreach (var row in rows.WithCancellation(ct))
        {
            var p = JsonSerializer.Deserialize<WaterBenchOperatorRequest>(row.RequestJson, WaterBenchOperatorPolicy.Json);
            if (p is null || p.Action != row.Action || p.StationId != station.Id ||
                p.ExpectedConfigurationVersion != station.ConfigurationVersion || p.Values is not [0, ..]) continue;
            try { WaterBenchOperatorPolicy.Validate(p); }
            catch (AppException) { continue; }
            if (!seen.Add((p.Action,p.Id))) continue;
            profiles.Add(new { p.Action, p.Id, p.Values, row.CreatedAt });
            if (profiles.Count == 6) break;
        }
        return Ok(ApiResponse<object>.Ok(new { stationId=station.Id, station.ConfigurationVersion, profiles }));
    }

    [HttpPost("commands")]
    [RequestSizeLimit(8192)]
    public async Task<IActionResult> Enqueue(Guid areaId, WaterBenchOperatorRequest request, CancellationToken ct)
    {
        await new FarmAreaScope(uow, user).EnsureAsync(areaId, true, ct);
        WaterBenchOperatorPolicy.Validate(request);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await WaterBenchConfiguration.LockArea(db, areaId, ct);
        await WaterBenchControlStorage.LockStation(db, request.StationId, ct);
        var station = await WaterBenchConfiguration.Active(db, areaId).SingleOrDefaultAsync(x => x.Id == request.StationId, ct)
            ?? throw AppException.NotFound("Active water bench station");
        var requestJson = JsonSerializer.Serialize(request, WaterBenchOperatorPolicy.Json);
        var hash = WaterBenchOperatorPolicy.Hash(requestJson);
        var previous = await db.WaterBenchOperatorCommands.SingleOrDefaultAsync(x => x.StationId == station.Id && x.RequestId == request.RequestId, ct);
        if (previous is not null)
        {
            if (previous.RequestedByUserId != user.UserId || previous.RequestHash != hash)
                throw AppException.Conflict("Request ID already belongs to a different actor or payload.");
            WaterBenchOperatorPolicy.Expire(previous, DateTime.UtcNow);
            return Ok(ApiResponse<object>.Ok(WaterBenchOperatorPolicy.View(previous)));
        }
        WaterBenchControlAccess.RequireEnabled(configuration, station);
        var snapshot = await db.WaterBenchControlSnapshots.AsNoTracking().SingleOrDefaultAsync(x => x.StationId == station.Id, ct);
        var now = DateTime.UtcNow;
        WaterBenchOperatorPolicy.EnsureBinding(request, snapshot, station.ConfigurationVersion, now);
        if (!await db.FarmKiosks.AnyAsync(x => x.Id == station.KioskId && x.Status != "Revoked", ct))
            throw AppException.Conflict("Kiosk has been revoked.");
        if (WaterBenchOperatorPolicy.IsStart(request.Action) && !await WaterBenchConfiguration.Ready(db, station, areaId, ct))
            throw AppException.Conflict("Current WaterBench calibrations and configuration are required before starting.");
        var unsettled = await db.WaterBenchOperatorCommands.Where(x => x.StationId == station.Id &&
            (x.Status == "pending" || x.Status == "dispatched" || x.Status == "awaiting_ack")).ToListAsync(ct);
        foreach (var command in unsettled) WaterBenchOperatorPolicy.Expire(command, now);
        if (request.Action != "stop" && unsettled.Any(x => WaterBenchOperatorPolicy.IsUnsettled(x.Status)))
            throw AppException.Conflict("Another supervised request is awaiting delivery or acknowledgement. Inspect its status first.");
        if (request.Action == "stop")
        {
            foreach (var command in unsettled.Where(x => x.Status == "pending"))
            {
                command.Status = "rejected";
                command.ResultMessage = "Cancelled before delivery by an operator STOP request.";
                command.OutcomeAt = now;
            }
        }
        var row = new WaterBenchOperatorCommand
        {
            StationId = station.Id, RequestId = request.RequestId, RequestedByUserId = user.UserId,
            RequestHash = hash, RequestJson = requestJson, Action = request.Action,
            CreatedAt = now, ExpiresAt = now + WaterBenchOperatorPolicy.CommandTtl
        };
        db.WaterBenchOperatorCommands.Add(row);
        db.OperationLogs.Add(new OperationLog
        {
            UserId = user.UserId, Action = "RequestWaterBenchCommand", EntityType = "WaterBenchOperatorCommand",
            EntityId = row.Id, Details = request.Action, IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString()
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Accepted(ApiResponse<object>.Ok(WaterBenchOperatorPolicy.View(row), "Queued for one supervised delivery; no automatic replay."));
    }
}

[ApiController]
[Route("api/edge/water-bench/control-sync")]
public sealed class WaterBenchControlSyncController(AppDbContext db, IKioskProvisioningService kiosks,
    IConfiguration configuration) : ControllerBase
{
    [HttpPost]
    [AllowAnonymous]
    [RequestSizeLimit(131072)]
    public async Task<IActionResult> Exchange(WaterBenchControlSyncRequest request, CancellationToken ct)
    {
        var credential = Request.Headers["X-Kiosk-Key"].FirstOrDefault() ?? "";
        var session = await kiosks.GetSessionAsync(credential, ct);
        var kioskId = session.Data?.KioskId ?? throw AppException.Unauthorized("Kiosk credential required.");
        var kiosk = await db.FarmKiosks.AsNoTracking().SingleOrDefaultAsync(x => x.Id == kioskId && x.Status != "Revoked", ct)
            ?? throw AppException.Unauthorized("Kiosk revoked.");
        WaterBenchOperatorPolicy.ValidateSync(request, DateTime.UtcNow);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await WaterBenchConfiguration.LockArea(db, kiosk.FarmingAreaId, ct);
        await WaterBenchControlStorage.LockStation(db, request.StationId, ct);
        var station = await db.WaterBenchStations.SingleOrDefaultAsync(x => x.Id == request.StationId && x.KioskId == kioskId && x.RevokedAt == null, ct)
            ?? throw AppException.NotFound("Active station owned by this Kiosk");
        if (!await db.FarmKiosks.AnyAsync(x => x.Id == kioskId && x.FarmingAreaId == kiosk.FarmingAreaId && x.Status != "Revoked", ct))
            throw AppException.Unauthorized("Kiosk revoked or its area changed.");
        // A queued lock wait must not extend command expiry or observation freshness.
        var now = DateTime.UtcNow;
        WaterBenchOperatorPolicy.ValidateSync(request, now);
        // Serialize snapshot updates and one-time delivery under the same station row lock.
        var snapshot = await db.WaterBenchControlSnapshots.SingleOrDefaultAsync(x => x.StationId == station.Id, ct);
        if (snapshot is not null && request.ObservedAt.UtcDateTime < snapshot.ObservedAt)
            throw AppException.Conflict("An older Kiosk snapshot cannot replace the current observation.");
        var previous = snapshot == null ? null : WaterBenchTelemetry.Read(station, snapshot, snapshot.ReceivedAt).Reading;
        if (snapshot is null)
        {
            snapshot = new WaterBenchControlSnapshot { StationId = station.Id };
            db.WaterBenchControlSnapshots.Add(snapshot);
        }
        snapshot.ConfigurationVersion = request.ConfigurationVersion;
        snapshot.ConnectionId = request.ConnectionId;
        snapshot.BootId = request.BootId;
        snapshot.ObservedAt = request.ObservedAt.UtcDateTime;
        snapshot.ReceivedAt = now;
        snapshot.StatusJson = request.Status.GetRawText();
        snapshot.ScheduleJson = request.Schedule.GetRawText();
        await WaterBenchTelemetry.RecordAsync(db, kiosk.FarmingAreaId, station, snapshot, now, ct, previous);
        var outcomeIds = (request.Outcomes ?? []).Select(x => x.RequestId).ToArray();
        var outcomes = await db.WaterBenchOperatorCommands.Where(x => x.StationId == station.Id && outcomeIds.Contains(x.RequestId)).ToListAsync(ct);
        if (outcomes.Count != outcomeIds.Length) throw AppException.Conflict("Outcome does not belong to this station.");
        foreach (var outcome in request.Outcomes ?? [])
            WaterBenchOperatorPolicy.ApplyOutcome(outcomes.Single(x => x.RequestId == outcome.RequestId), outcome, now);
        var pending = await db.WaterBenchOperatorCommands.Where(x => x.StationId == station.Id &&
            (x.Status == "pending" || x.Status == "dispatched" || x.Status == "awaiting_ack"))
            .OrderBy(x => x.CreatedAt).ToListAsync(ct);
        foreach (var command in pending) WaterBenchOperatorPolicy.Expire(command, now);
        WaterBenchOperatorCommand? claimed = null;
        if (!WaterBenchControlAccess.IsDisabled(configuration, station) && request.ConfigurationVersion == station.ConfigurationVersion)
        {
            foreach (var command in pending.Where(x => x.Status == "pending").OrderBy(x => x.Action == "stop" ? 0 : 1).ThenBy(x => x.CreatedAt))
            {
                var body = JsonSerializer.Deserialize<WaterBenchOperatorRequest>(command.RequestJson, WaterBenchOperatorPolicy.Json)!;
                try
                {
                    WaterBenchOperatorPolicy.EnsureBinding(body, snapshot, station.ConfigurationVersion, now);
                    if (!await db.FarmingAreas.AsNoTracking().AnyAsync(x => x.Id == kiosk.FarmingAreaId &&
                        x.Administrators.Count == 1 && x.Administrators.Any(a => a.Id == command.RequestedByUserId &&
                            a.Role == UserRole.FarmAdministrator && a.IsActive), ct))
                        throw AppException.Conflict("The requesting administrator no longer has access to this area.");
                    if (WaterBenchOperatorPolicy.IsStart(body.Action) &&
                        !await WaterBenchConfiguration.Ready(db, station, kiosk.FarmingAreaId, ct))
                        throw AppException.Conflict("WaterBench calibration or configuration is no longer ready.");
                }
                catch (AppException ex)
                {
                    command.Status = "rejected";
                    command.ResultMessage = ex.Message;
                    command.OutcomeAt = now;
                    continue;
                }
                command.Status = "dispatched";
                command.DispatchedAt = now;
                claimed = command;
                break;
            }
        }
        await db.SaveChangesAsync(ct);
        // Only return already-dispatched IDs for journal reconciliation, never as executable requests.
        var claimedId = claimed?.Id ?? Guid.Empty;
        var reconciliation = await db.WaterBenchOperatorCommands.AsNoTracking().Where(x => x.StationId == station.Id &&
            x.Id != claimedId && x.DispatchedAt != null &&
            (x.Status == "dispatched" || x.Status == "awaiting_ack" || x.Status == "unknown_no_replay") &&
            x.CreatedAt >= now.AddDays(-1)).OrderByDescending(x => x.CreatedAt).Take(50).Select(x => x.RequestId).ToListAsync(ct);
        await transaction.CommitAsync(ct);
        Response.Headers.CacheControl = "no-store";
        return Ok(ApiResponse<object>.Ok(new
        {
            stationId = station.Id, station.ConfigurationVersion, receivedAt = now,
            commands = claimed is null ? Array.Empty<JsonElement>() : new[] { WaterBenchOperatorPolicy.View(claimed) },
            reconcileRequestIds = reconciliation
        }));
    }
}

internal static class WaterBenchControlStorage
{
    internal static Task LockStation(AppDbContext db, Guid stationId, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM be.\"WaterBenchStations\" WHERE \"Id\"={stationId} FOR UPDATE", ct);
}
