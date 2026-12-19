using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Farm;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using CrabSenseBE.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CrabSenseBE.Api.Authentication;

namespace CrabSenseBE.Api.Controllers;

/// <summary>
/// Stub sync endpoints cho FE / Kiosk — trả skeleton, bổ sung logic sau.
/// Giữ tách khỏi <see cref="SyncController"/> (HDF5).
/// </summary>
[ApiController]
[Authorize]
[Tags("09b. Sync stubs (FE)")]
[Produces("application/json")]
public partial class SyncQueueStubController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IUnitOfWork _uow;
    private readonly IFarmHistoryService _farmHistory;
    private readonly IFarmingService? _farming;
    private readonly FarmAreaScope _areas;
    private readonly IFarmOperationService _operations;

    public SyncQueueStubController(
        AppDbContext db,
        IUnitOfWork uow,
        IFarmHistoryService farmHistory,
        ICurrentUserService currentUser, IFarmingService? farming = null,
        IFarmOperationService? operations = null)
    {
        _operations = operations ?? new FarmOperationService(uow, currentUser);
        _farming = farming;
        _db = db;
        _uow = uow;
        _farmHistory = farmHistory;
        _areas = new FarmAreaScope(uow, currentUser);
    }

    /// <summary>
    /// Accepts idempotent mobile mutations. Domain-specific handlers can
    /// consume each item while clients already have a stable sync contract.
    /// </summary>
    [HttpPost("/api/sync/batch")]
    [Authorize(Roles = AppRoles.FarmStaff)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> Batch([FromBody] SyncBatchRequest request)
    {
        var actor = await _areas.CurrentUserAsync(HttpContext.RequestAborted)
            ?? throw AppException.Unauthorized("Không xác định được người đồng bộ.");
        var items = request.Items ?? Array.Empty<SyncBatchItem>();
        if (items.Count is < 1 or > 100)
            throw AppException.BadRequest("Batch phải có từ 1 đến 100 thao tác.");
        var accepted = new List<string>();
        var processed = new List<string>();
        var failed = new List<string>();
        var conflicts = new List<string>();
        foreach (var item in items)
        {
            if (string.IsNullOrWhiteSpace(item.IdempotencyKey) || item.IdempotencyKey.Length > 128)
            {
                failed.Add(item.IdempotencyKey ?? string.Empty);
                continue;
            }
            var key = item.IdempotencyKey.Trim();
            if (items.Count(x => string.Equals(x.IdempotencyKey?.Trim(), key, StringComparison.Ordinal)) > 1)
            {
                if (!failed.Contains(key)) failed.Add(key);
                continue;
            }
            var requestHash = RequestHash(item);
            accepted.Add(key);
            await using var transaction = await _db.Database.BeginTransactionAsync(
                HttpContext.RequestAborted);
            try
            {
                // Acquire before any inbox/domain reads, using the existing per-item transaction.
                if (_db.Database.IsNpgsql())
            {
                await _db.Database.ExecuteSqlRawAsync(
                    "SELECT pg_advisory_xact_lock(437190, 3)",
                    HttpContext.RequestAborted);

                if (_db.ChangeTracker.HasChanges())
                {
                    throw new InvalidOperationException(
                        "Sync authorization cannot discard "
                        + "pending tracked changes.");
                }

                _db.ChangeTracker.Clear();

                var currentActorId =
                    await LiveAccountGuard.RequireAsync(
                        HttpContext.User,
                        _db,
                        HttpContext.RequestAborted);

                if (currentActorId != actor.Id)
                {
                    throw AppException.Unauthorized(
                        "The current Sync actor is invalid.");
                }
            }
                var existing = await _db.SyncInboxItems
                    .FromSqlInterpolated($"""
                        SELECT * FROM be."SyncInboxItems"
                        WHERE "ActorUserId" = {actor.Id}
                          AND "IdempotencyKey" = {key}
                        FOR UPDATE
                        """)
                    .SingleOrDefaultAsync(HttpContext.RequestAborted);
                if (existing is null)
                {
                    var legacy = await _db.SyncInboxItems
                        .FromSqlInterpolated($"""
                            SELECT * FROM be."SyncInboxItems"
                            WHERE "ActorUserId" IS NULL
                              AND "IdempotencyKey" = {key}
                            FOR UPDATE
                            """)
                        .SingleOrDefaultAsync(HttpContext.RequestAborted);
                    if (legacy is not null)
                    {
                        // Legacy rows have no actor ownership. Even when the
                        // payload hash matches, acknowledging "processed" would
                        // let another user claim an operation they do not own.
                        // Keep the row immutable and require explicit audited
                        // ownership reconciliation.
                        conflicts.Add(key);
                        await transaction.RollbackAsync(
                            HttpContext.RequestAborted);
                        continue;
                    }
                }
                if (existing is not null
                    && !string.Equals(
                        existing.RequestHash,
                        requestHash,
                        StringComparison.Ordinal))
                {
                    conflicts.Add(key);
                    await transaction.RollbackAsync(HttpContext.RequestAborted);
                    continue;
                }
                if (existing?.Status == "processed")
                {
                    processed.Add(key);
                    await ValidateSyncCommitAsync();

                    await transaction.CommitAsync(
                        HttpContext.RequestAborted);
                    continue;
                }
                if (existing?.Status == "conflict")
                {
                    conflicts.Add(key);
                    await ValidateSyncCommitAsync();

                    await transaction.CommitAsync(
                        HttpContext.RequestAborted);
                    continue;
                }
                if (existing is not null && existing.Status != "failed")
                {
                    failed.Add(key);
                    await transaction.RollbackAsync(HttpContext.RequestAborted);
                    continue;
                }

                var inboxItem = existing
                    ?? NewInboxItem(item, actor.Id, requestHash);
                if (existing is null)
                {
                    _db.SyncInboxItems.Add(inboxItem);
                    // Reserve actor+key before any domain mutation. A concurrent
                    // request must lose on the unique index before ApplyMobileOp.
                    await _db.SaveChangesAsync(HttpContext.RequestAborted);
                }
                else
                {
                    inboxItem.Status = "pending";
                    inboxItem.ErrorMessage = null;
                    inboxItem.ProcessedAt = null;
                    _db.SyncInboxItems.Update(inboxItem);
                    await _db.SaveChangesAsync(HttpContext.RequestAborted);
                }
                // Keep the inbox reservation/row lock while rolling back only domain changes.
                await transaction.CreateSavepointAsync("sync_domain", HttpContext.RequestAborted);
                await ApplyMobileOp(item, inboxItem, processed, failed);
                if (inboxItem.Status is "failed" or "conflict")
                {
                    var error = inboxItem.ErrorMessage;
                    var outcome = inboxItem.Status;
                    if (outcome == "conflict") { failed.Remove(key); conflicts.Add(key); }
                    await transaction.RollbackToSavepointAsync("sync_domain", HttpContext.RequestAborted);
                    _db.ChangeTracker.Clear();
                    var failedInbox = await _db.SyncInboxItems.SingleAsync(
                        stored => stored.ActorUserId == actor.Id
                            && stored.IdempotencyKey == key,
                        HttpContext.RequestAborted);
                    // The reservation is still locked by this transaction.
                    failedInbox.Status = outcome;
                    failedInbox.ErrorMessage = error;
                    failedInbox.ProcessedAt = null;
                    await _db.SaveChangesAsync(HttpContext.RequestAborted);
                    await ValidateSyncCommitAsync();

                    await transaction.CommitAsync(
                        HttpContext.RequestAborted);
                }
                else
                {
                    await _db.SaveChangesAsync(HttpContext.RequestAborted);
                    await ValidateSyncCommitAsync();

                    await transaction.CommitAsync(
                        HttpContext.RequestAborted);
                }
            }
            catch (OperationCanceledException)
            {
                await transaction.RollbackAsync(CancellationToken.None);
                _db.ChangeTracker.Clear();
                throw;
            }

            catch (AppException ex)
                when (ex.StatusCode == 401)
            {
                await transaction.RollbackAsync(
                    CancellationToken.None);

                _db.ChangeTracker.Clear();

                throw;
            }
            catch (Exception)
            {
                await transaction.RollbackAsync(HttpContext.RequestAborted);
                _db.ChangeTracker.Clear();
                failed.Remove(key);
                processed.Remove(key);
                var concurrent = await _db.SyncInboxItems.AsNoTracking().FirstOrDefaultAsync(
                    stored => stored.ActorUserId == actor.Id
                        && stored.IdempotencyKey == key,
                    HttpContext.RequestAborted);
                if (concurrent is not null && concurrent.RequestHash != requestHash)
                    conflicts.Add(key);
                else if (concurrent?.Status == "processed")
                    processed.Add(key);
                else
                {
                    // Do not write failure after releasing the reservation lock:
                    // another request may already be retrying or have committed.
                    failed.Add(key);
                }
            }
        }

        return Ok(ApiResponse<object>.Ok(new
        {
            success = true,
            processedCount = processed.Count,
            acceptedItemIds = accepted,
            processedItemIds = processed,
            failedItemIds = failed,
            conflictItemIds = conflicts,
            conflicts = conflicts.Select(key => new { idempotencyKey = key, reason = "Server conflict or idempotency key reused; pull latest state before retrying with a new key." })
        }, "Batch accepted"));
    }

    /// <summary>
/// Revalidates the authenticated account before
/// completing a PostgreSQL Sync item transaction.
/// </summary>
private async Task ValidateSyncCommitAsync()
{
    var ct = HttpContext.RequestAborted;

    ct.ThrowIfCancellationRequested();

    if (!_db.Database.IsNpgsql())
    {
        return;
    }

    await LiveAccountGuard.RequireAsync(
        HttpContext.User,
        _db,
        ct);
}

    private static SyncInboxItem NewInboxItem(
        SyncBatchItem item,
        Guid actorUserId,
        string requestHash,
        string status = "pending",
        string? error = null) => new()
    {
        Id = Guid.NewGuid(),
        ActorUserId = actorUserId,
        IdempotencyKey = item.IdempotencyKey!.Trim(),
        RequestHash = requestHash,
        EntityType = item.EntityType ?? "unknown",
        EntityId = item.EntityId ?? string.Empty,
        OperationType = item.OperationType ?? "unknown",
        BaseVersion = item.BaseVersion,
        ClientUpdatedAt = item.ClientUpdatedAt,
        PayloadJson = JsonSerializer.Serialize(item.Payload ?? new Dictionary<string, object?>()),
        Status = status,
        ErrorMessage = error,
        ReceivedAt = DateTimeOffset.UtcNow,
        ProcessedAt = status == "processed" ? DateTimeOffset.UtcNow : null
    };

    private static string RequestHash(SyncBatchItem item)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("entityType", item.EntityType?.Trim());
            writer.WriteString("entityId", item.EntityId?.Trim());
            writer.WriteString("operationType", item.OperationType?.Trim().ToLowerInvariant());
            if (item.BaseVersion is int version)
                writer.WriteNumber("baseVersion", version);
            if (item.BaseServerUpdatedAt is DateTimeOffset baseAt)
                writer.WriteString("baseServerUpdatedAt", baseAt.ToUniversalTime());
            if (item.ClientUpdatedAt is DateTimeOffset updatedAt)
                writer.WriteString("clientUpdatedAt", updatedAt.ToUniversalTime());
            writer.WritePropertyName("payload");
            using var payload = JsonDocument.Parse(
                JsonSerializer.Serialize(item.Payload ?? new Dictionary<string, object?>()));
            WriteCanonical(writer, payload.RootElement);
            writer.WriteEndObject();
        }
        return Convert.ToHexString(SHA256.HashData(buffer.ToArray()));
    }

    private static void WriteCanonical(Utf8JsonWriter writer, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in value.EnumerateObject()
                             .OrderBy(item => item.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteCanonical(writer, property.Value);
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in value.EnumerateArray())
                    WriteCanonical(writer, item);
                writer.WriteEndArray();
                break;
            default:
                value.WriteTo(writer);
                break;
        }
    }

    /// <summary>
    /// Incremental pull: only boxes/crabs changed after [since], optionally
    /// scoped to one farming area so other farms are not downloaded.
    /// </summary>
    [HttpGet("/api/sync/pull")]
    [Authorize(Roles = AppRoles.FarmPortal)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> PullEntities(
        [FromQuery] DateTimeOffset? since = null,
        [FromQuery] string? cursor = null,
        [FromQuery] Guid? farmingAreaId = null,
        [FromQuery] int limit = 200,
        [FromQuery] DateTimeOffset? until = null,
        CancellationToken ct = default)
    {
        limit = Math.Clamp(limit, 1, 500);
        var parsedCursor = SyncPullCursor.TryParse(cursor);
        if (!string.IsNullOrWhiteSpace(cursor) && parsedCursor is null)
            throw AppException.BadRequest("Sync cursor không hợp lệ.");
        // Keep the same inclusive server boundary across all pages.
        var now = DateTimeOffset.UtcNow;
        // PostgreSQL and the mobile client both use microsecond precision.
        var syncUntil = until?.ToUniversalTime() ?? now.AddTicks(-(now.Ticks % 10));
        if (syncUntil > now || since > syncUntil || parsedCursor?.UpdatedAt > syncUntil
            || parsedCursor?.UpdatedAt < since)
            throw AppException.BadRequest("Invalid sync time window.");
        var sinceUtc = parsedCursor?.UpdatedAt.UtcDateTime ?? since?.UtcDateTime;
        var allowedAreas = await _areas.SelectionAsync(farmingAreaId, ct)
            ?? new HashSet<Guid>();

        var boxQuery = _db.Boxes.AsNoTracking().Where(box =>
            (box.UpdatedAt ?? box.CreatedAt) <= syncUntil.UtcDateTime).Where(
            box => box.FarmingRow != null
                && allowedAreas.Contains(box.FarmingRow.FarmingAreaId));
        if (sinceUtc.HasValue)
        {
            boxQuery = boxQuery.Where(
                box => (box.UpdatedAt ?? box.CreatedAt) >= sinceUtc.Value);
        }
        if (parsedCursor is not null)
        {
            var cursorAt = parsedCursor.UpdatedAt.UtcDateTime;
            var cursorId = parsedCursor.Id;
            var includeSameTimestamp = string.Compare(
                "box", parsedCursor.EntityType, StringComparison.Ordinal) > 0;
            boxQuery = boxQuery.Where(box =>
                (box.UpdatedAt ?? box.CreatedAt) > cursorAt
                || ((box.UpdatedAt ?? box.CreatedAt) == cursorAt
                    && (includeSameTimestamp
                        || parsedCursor.EntityType == "box" && box.Id.CompareTo(cursorId) > 0)));
        }

        var boxes = await boxQuery
            .OrderBy(box => box.UpdatedAt ?? box.CreatedAt)
            .ThenBy(box => box.Id)
            .Take(limit + 1)
            .Select(box => new
            {
                id = box.Id,
                code = box.Code,
                status = box.Status,
                isOccupied = box.IsOccupied,
                currentCrabCount = box.IsOccupied ? 1 : 0,
                capacity = 1,
                farmingRowId = box.FarmingRowId,
                farmingAreaId = box.FarmingRow != null
                    ? box.FarmingRow.FarmingAreaId
                    : Guid.Empty,
                updatedAt = box.UpdatedAt ?? box.CreatedAt,
                createdAt = box.CreatedAt
            })
            .ToListAsync();

        var crabQuery = _db.Crabs.AsNoTracking().Where(crab =>
            (crab.UpdatedAt ?? crab.CreatedAt) <= syncUntil.UtcDateTime).Where(
            crab => crab.Box != null
                && crab.Box.FarmingRow != null
                && allowedAreas.Contains(crab.Box.FarmingRow.FarmingAreaId));
        if (sinceUtc.HasValue)
        {
            crabQuery = crabQuery.Where(
                crab => (crab.UpdatedAt ?? crab.CreatedAt) >= sinceUtc.Value);
        }
        if (parsedCursor is not null)
        {
            var cursorAt = parsedCursor.UpdatedAt.UtcDateTime;
            var cursorId = parsedCursor.Id;
            var includeSameTimestamp = string.Compare(
                "crab", parsedCursor.EntityType, StringComparison.Ordinal) > 0;
            crabQuery = crabQuery.Where(crab =>
                (crab.UpdatedAt ?? crab.CreatedAt) > cursorAt
                || ((crab.UpdatedAt ?? crab.CreatedAt) == cursorAt
                    && (includeSameTimestamp
                        || parsedCursor.EntityType == "crab" && crab.Id.CompareTo(cursorId) > 0)));
        }

        var crabs = await crabQuery
            .OrderBy(crab => crab.UpdatedAt ?? crab.CreatedAt)
            .ThenBy(crab => crab.Id)
            .Take(limit + 1)
            .Select(crab => new
            {
                id = crab.Id,
                boxId = crab.BoxId,
                farmingAreaId = crab.Box!.FarmingRow!.FarmingAreaId,
                code = crab.Code,
                tag = crab.Tag,
                status = crab.Status.ToString(),
                condition = crab.Condition.ToString(),
                weightGram = crab.WeightGram,
                updatedAt = crab.UpdatedAt ?? crab.CreatedAt,
                stockedAt = crab.StockedAt,
                createdAt = crab.CreatedAt
            })
            .ToListAsync();

        var merged = boxes.Select(box => new SyncPullEnvelope(
                box.updatedAt, "box", box.id, box))
            .Concat(crabs.Select(crab => new SyncPullEnvelope(
                crab.updatedAt, "crab", crab.id, crab)))
            .Where(change => parsedCursor is null || change.IsAfter(parsedCursor))
            .OrderBy(change => change.UpdatedAt)
            .ThenBy(change => change.EntityType, StringComparer.Ordinal)
            .ThenBy(change => change.Id)
            .ToList();
        var hasMore = merged.Count > limit;
        var page = merged.Take(limit).ToList();
        var last = page.LastOrDefault();
        var nextCursor = last is null
            ? cursor
            : new SyncPullCursor(
                new DateTimeOffset(DateTime.SpecifyKind(last.UpdatedAt, DateTimeKind.Utc)),
                last.EntityType, last.Id).ToString();
        return Ok(ApiResponse<object>.Ok(new
        {
            since,
            farmingAreaId,
            syncUntil,
            cursor = nextCursor,
            nextCursor,
            hasMore,
            changes = new
            {
                box = page.Where(change => change.EntityType == "box").Select(change => change.Payload),
                crab = page.Where(change => change.EntityType == "crab").Select(change => change.Payload)
            }
        }, "Sync pull"));
    }

    private sealed record SyncPullEnvelope(
        DateTime UpdatedAt, string EntityType, Guid Id, object Payload)
    {
        public bool IsAfter(SyncPullCursor cursor)
        {
            var instant = new DateTimeOffset(DateTime.SpecifyKind(UpdatedAt, DateTimeKind.Utc));
            var time = instant.CompareTo(cursor.UpdatedAt);
            if (time != 0) return time > 0;
            var type = string.Compare(EntityType, cursor.EntityType, StringComparison.Ordinal);
            return type > 0 || type == 0 && Id.CompareTo(cursor.Id) > 0;
        }
    }

    private sealed record SyncPullCursor(DateTimeOffset UpdatedAt, string EntityType, Guid Id)
    {
        public override string ToString() =>
            $"{UpdatedAt.UtcTicks}|{EntityType}|{Id:N}";

        public static SyncPullCursor? TryParse(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var parts = raw.Split('|');
            return parts.Length == 3
                   && long.TryParse(parts[0], out var ticks)
                   && ticks >= DateTimeOffset.MinValue.UtcTicks
                   && ticks <= DateTimeOffset.MaxValue.UtcTicks
                   && parts[1] is "box" or "crab"
                   && Guid.TryParse(parts[2], out var id)
                ? new SyncPullCursor(new DateTimeOffset(ticks, TimeSpan.Zero), parts[1], id)
                : null;
        }
    }

    static bool ServerWins(SyncBatchItem item, DateTime serverTime)
    {
        return SyncMutationPolicy.IsStale(serverTime, SyncBatchItem.ResolveClientUpdatedAt(item),
            item.BaseServerUpdatedAt, DateTimeOffset.UtcNow);
    }

    static void Conflict(SyncInboxItem inbox, List<string> failed, SyncBatchItem item)
    {
        inbox.Status = "conflict";
        inbox.ProcessedAt = null;
        inbox.ErrorMessage = "Dữ liệu server đã đổi hoặc timestamp client không hợp lệ; tải lại trước khi gửi khóa mới.";
        failed.Add(item.IdempotencyKey!.Trim());
    }

    static void Done(SyncInboxItem inbox, List<string> processed, SyncBatchItem item)
    {
        inbox.Status = "processed";
        inbox.ProcessedAt = DateTimeOffset.UtcNow;
        processed.Add(item.IdempotencyKey!.Trim());
    }

    static void Fail(SyncInboxItem inbox, List<string> failed, SyncBatchItem item, string message)
    {
        inbox.Status = "failed";
        inbox.ErrorMessage = message;
        failed.Add(item.IdempotencyKey!.Trim());
    }

    /// <summary>[READ] Hàng đợi sync (stub)</summary>
    [HttpGet("/api/sync/queue")]
    [Authorize(Roles = AppRoles.Platform)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetSyncQueue(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? status = null)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var query = _db.SyncInboxItems.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(status))
            query = query.Where(item => item.Status == status);

        var totalCount = await query.CountAsync();
        var items = await query
            .OrderByDescending(item => item.ReceivedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(item => new
            {
                item.Id,
                item.IdempotencyKey,
                item.EntityType,
                item.EntityId,
                item.OperationType,
                item.BaseVersion,
                item.ClientUpdatedAt,
                item.Status,
                item.ErrorMessage,
                item.ReceivedAt,
                item.ProcessedAt
            })
            .ToListAsync();

        return Ok(ApiResponse<object>.Ok(new
        {
            items,
            totalCount,
            page,
            pageSize,
            status
        }, "Sync queue"));
    }

    /// <summary>[CREATE] Legacy queue contract is not implemented.</summary>
    [HttpPost("/api/sync/queue")]
    [Authorize(Roles = AppRoles.Platform)]
    [ProducesResponseType(StatusCodes.Status501NotImplemented)]
    public IActionResult EnqueueSync([FromBody] object? body)
        => Problem(
            statusCode: StatusCodes.Status501NotImplemented,
            title: "Sync queue contract is not implemented",
            detail: "Use POST /api/sync/batch with SyncBatchRequest. This endpoint does not enqueue fake jobs.");
}

public sealed class SyncBatchRequest
{
    public IReadOnlyList<SyncBatchItem>? Items { get; init; }
}

public sealed class SyncBatchItem
{
    public string? IdempotencyKey { get; init; }
    public string? EntityType { get; init; }
    public string? EntityId { get; init; }
    public string? OperationType { get; init; }
    public int? BaseVersion { get; init; }
    public DateTimeOffset? ClientUpdatedAt { get; init; }
    public DateTimeOffset? BaseServerUpdatedAt { get; init; }
    public Dictionary<string, object?>? Payload { get; init; }

    internal static DateTimeOffset? ResolveClientUpdatedAt(SyncBatchItem item)
    {
        if (item.ClientUpdatedAt.HasValue)
            return item.ClientUpdatedAt.Value.ToUniversalTime();
        if (item.Payload != null &&
            item.Payload.TryGetValue("clientUpdatedAt", out var raw) &&
            raw != null &&
            DateTimeOffset.TryParse(raw.ToString(), out var parsed))
        {
            return parsed.ToUniversalTime();
        }

        return null;
    }
}

internal static class SyncPayload
{
    public static Dictionary<string, object?> MergeNested(
        Dictionary<string, object?>? payload, string nestedKey)
    {
        var root = payload ?? new Dictionary<string, object?>();
        if (!root.TryGetValue(nestedKey, out var raw) || raw is null)
            return root;
        if (raw is JsonElement el && el.ValueKind == JsonValueKind.Object)
        {
            var nested = JsonSerializer.Deserialize<Dictionary<string, object?>>(el.GetRawText());
            if (nested == null) return root;
            foreach (var pair in root)
            {
                if (!nested.ContainsKey(pair.Key))
                    nested[pair.Key] = pair.Value;
            }
            return nested;
        }

        return root;
    }

    public static string? Str(IDictionary<string, object?> payload, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (!payload.TryGetValue(key, out var raw) || raw is null) continue;
            if (raw is JsonElement el)
            {
                if (el.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) continue;
                return el.ValueKind == JsonValueKind.String ? el.GetString() : el.ToString();
            }

            var text = raw.ToString();
            if (!string.IsNullOrWhiteSpace(text)) return text;
        }

        return null;
    }

    public static decimal? Dec(IDictionary<string, object?> payload, params string[] keys)
    {
        var text = Str(payload, keys);
        return decimal.TryParse(text, System.Globalization.NumberStyles.Number,
            System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    public static IReadOnlyList<string> StringList(
        IDictionary<string, object?> payload, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (!payload.TryGetValue(key, out var raw) || raw is null) continue;
            if (raw is JsonElement element)
            {
                if (element.ValueKind == JsonValueKind.Array)
                    return element.EnumerateArray()
                        .Select(item => item.ValueKind == JsonValueKind.String
                            ? item.GetString() : item.ToString())
                        .Where(value => !string.IsNullOrWhiteSpace(value))
                        .Select(value => value!)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                if (element.ValueKind == JsonValueKind.String)
                    raw = element.GetString();
            }
            if (raw is string text)
            {
                try
                {
                    var parsed = JsonSerializer.Deserialize<List<string>>(text);
                    if (parsed is not null) return parsed.Where(value => !string.IsNullOrWhiteSpace(value)).ToList();
                }
                catch (JsonException) { }
                if (!string.IsNullOrWhiteSpace(text)) return new[] { text };
            }
            if (raw is IEnumerable<object?> values)
                return values.Select(value => value?.ToString())
                    .Where(value => !string.IsNullOrWhiteSpace(value))
                    .Select(value => value!)
                    .ToList();
        }
        return Array.Empty<string>();
    }

    public static DateTime? DateTime(IDictionary<string, object?> payload, params string[] keys)
    {
        var text = Str(payload, keys);
        return System.DateTime.TryParse(
            text, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal
            | System.Globalization.DateTimeStyles.AdjustToUniversal,
            out var value) ? value : null;
    }
}

[ApiController]
[Authorize(Roles = AppRoles.Platform)]
[Route("api/v1/sync")]
[Tags("09b. Sync stubs (FE)")]
[Produces("application/json")]
public class SyncV1StubController : ControllerBase
{
    private readonly AppDbContext _db;

    public SyncV1StubController(AppDbContext db) => _db = db;

    /// <summary>[READ/ACTION] Pull sync payload (stub) — FE có thể GET hoặc POST</summary>
    [HttpGet("pull")]
    [HttpPost("pull")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> Pull(
        [FromQuery] DateTime? since = null,
        [FromQuery] string? deviceCode = null,
        [FromBody] object? body = null)
    {
        var changes = await GetChangesQuery(since, null, null, 1, 100).ToListAsync();
        return Ok(ApiResponse<object>.Ok(new
        {
            since,
            deviceCode,
            cursor = DateTimeOffset.UtcNow.ToString("O"),
            changes,
            request = body
        }, "Sync pull"));
    }

    /// <summary>[READ] Danh sách thay đổi từ mốc thời gian (stub)</summary>
    [HttpGet("changes")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> Changes(
        [FromQuery] DateTime? since = null,
        [FromQuery] DateTime? until = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] string? entity = null)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var query = GetChangesQuery(since, until, entity, page, pageSize);
        var items = await query.ToListAsync();
        var countQuery = GetChangesQuery(since, until, entity, 1, null);
        var totalCount = await countQuery.CountAsync();

        return Ok(ApiResponse<object>.Ok(new
        {
            since,
            until,
            entity,
            page,
            pageSize,
            items,
            totalCount
        }, "Sync changes"));
    }

    private IQueryable<object> GetChangesQuery(
        DateTime? since,
        DateTime? until,
        string? entity,
        int page,
        int? pageSize)
    {
        var query = _db.SyncInboxItems.AsNoTracking().AsQueryable();
        if (since.HasValue)
            query = query.Where(item => item.ReceivedAt >= since.Value);
        if (until.HasValue)
            query = query.Where(item => item.ReceivedAt <= until.Value);
        if (!string.IsNullOrWhiteSpace(entity))
            query = query.Where(item => item.EntityType == entity);

        var projected = query
            .OrderBy(item => item.ReceivedAt)
            .Select(item => (object)new
            {
                item.Id,
                item.IdempotencyKey,
                item.EntityType,
                item.EntityId,
                item.OperationType,
                item.BaseVersion,
                item.ClientUpdatedAt,
                item.Status,
                item.ReceivedAt,
                item.ProcessedAt
            });
        if (pageSize.HasValue)
            projected = projected.Skip((page - 1) * pageSize.Value).Take(pageSize.Value);
        return projected;
    }

    /// <summary>[READ] Artifact download requires a typed artifact contract.</summary>
    [HttpGet("download")]
    [ProducesResponseType(StatusCodes.Status501NotImplemented)]
    public IActionResult Download(
        [FromQuery] Guid? id = null,
        [FromQuery] string? code = null,
        [FromQuery] string? type = null)
        => Problem(
            statusCode: StatusCodes.Status501NotImplemented,
            title: "Sync artifact download is not implemented",
            detail: "No typed artifact ownership contract exists for id/code/type; no public URL is returned.");
}

[ApiController]
[Authorize(Roles = AppRoles.Platform)]
[Route("api/v1/synchronization")]
[Tags("09b. Sync stubs (FE)")]
[Produces("application/json")]
public class SynchronizationV1StubController : ControllerBase
{
    private readonly AppDbContext _db;

    public SynchronizationV1StubController(AppDbContext db) => _db = db;

    /// <summary>[READ] Hàng đợi synchronization v1 (stub) — alias FE</summary>
    [HttpGet("queue")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetQueue(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? status = null)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var query = _db.SyncInboxItems.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(status))
            query = query.Where(item => item.Status == status);
        var totalCount = await query.CountAsync();
        var items = await query
            .OrderByDescending(item => item.ReceivedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(item => new
            {
                item.Id,
                item.IdempotencyKey,
                item.EntityType,
                item.EntityId,
                item.OperationType,
                item.Status,
                item.ReceivedAt,
                item.ProcessedAt
            })
            .ToListAsync();
        return Ok(ApiResponse<object>.Ok(
            new { items, totalCount, page, pageSize, status },
            "Synchronization queue"));
    }

    /// <summary>[CREATE] Legacy synchronization queue contract is not implemented.</summary>
    [HttpPost("queue")]
    [ProducesResponseType(StatusCodes.Status501NotImplemented)]
    public IActionResult Enqueue([FromBody] object? body)
        => Problem(
            statusCode: StatusCodes.Status501NotImplemented,
            title: "Synchronization queue contract is not implemented",
            detail: "Use POST /api/sync/batch with SyncBatchRequest. This endpoint does not enqueue fake jobs.");
}
