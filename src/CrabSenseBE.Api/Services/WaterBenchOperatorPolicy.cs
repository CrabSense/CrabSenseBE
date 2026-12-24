using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Entities;

namespace CrabSenseBE.Api.Services;

public sealed record WaterBenchOperatorRequest(
    Guid RequestId, Guid StationId, int ExpectedConfigurationVersion, Guid ExpectedConnectionId,
    string? ExpectedBootId, string Action, string Reason, int Id = 0, int Mask = 0,
    uint CaptureId = 0, string? ExpectedBatchId = null, Guid? ExpectedPromptId = null,
    Guid? SlotId = null, bool InspectionConfirmed = false, uint[]? Values = null);

public sealed record WaterBenchOperatorOutcome(Guid RequestId, string Status, string? Message = null);
public sealed record WaterBenchControlSyncRequest(Guid StationId, int ConfigurationVersion, Guid ConnectionId,
    string? BootId, DateTimeOffset ObservedAt, JsonElement Status, JsonElement Schedule,
    IReadOnlyList<WaterBenchOperatorOutcome>? Outcomes = null);

public static class WaterBenchOperatorPolicy
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static readonly TimeSpan SnapshotMaxAge = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan CommandTtl = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan OutcomeWait = TimeSpan.FromMinutes(2);
    public static bool IsPromptAction(string action) => action is "route" or "confirm" or "optical" or "image" or "cleanRoute" or "cleanVerify";
    public static bool IsStart(string action) => action is "manual" or "scheduled" or "scheduleApprove";
    public static bool IsUnsettled(string status) => status is "pending" or "dispatched" or "awaiting_ack";
    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static bool ValidProfile(bool rinse, int id, uint[] values)
    {
        static bool Pulse(uint value) => value is >= 1 and <= 10000;
        if (rinse)
            return values.Length == 6 && values[0] == 0 && Pulse(values[1]) && values[2] == 60000 &&
                Pulse(values[3]) && values[1] + values[3] <= 10000 && Pulse(values[4]) && values[5] == 2;
        return values.Length == (id == 2 ? 7 : 6) && values[0] == 0 && Pulse(values[1]) &&
            values.Skip(2).Take(values.Length - 4).All(x => x is >= 1 and <= 65535) && Pulse(values[^2]) && Pulse(values[^1]);
    }

    public static void Validate(WaterBenchOperatorRequest r)
    {
        if (r.RequestId == Guid.Empty || r.StationId == Guid.Empty || r.ExpectedConnectionId == Guid.Empty ||
            r.ExpectedConfigurationVersion < 0 || string.IsNullOrWhiteSpace(r.Reason) || r.Reason.Length > 200 ||
            r.Reason.Any(char.IsControl) ||
            r.ExpectedBootId is not null && !WaterBenchBatchTimeline.Hex16(r.ExpectedBootId) ||
            r.ExpectedBatchId is not null && !WaterBenchBatchTimeline.Hex16(r.ExpectedBatchId) ||
            r.ExpectedPromptId == Guid.Empty || r.SlotId == Guid.Empty)
            throw AppException.BadRequest("Invalid supervised request identity, binding or reason.");

        var values = r.Values ?? [];
        bool id = r.Id is >= 1 and <= 3;
        bool valid = r.Action switch
        {
            "manual" => r.Id == 0 && r.Mask is >= 1 and <= 7,
            "scheduled" => r.Id == 0 && r.Mask == 7,
            "route" or "confirm" or "optical" or "image" => id && r.Mask == 0,
            "cleanStart" => r.Id == 0 && r.Mask == 7,
            "cleanRoute" => r.Id == 1 && r.Mask == 0,
            "cleanVerify" => id && r.Mask == 0,
            "assayProfile" or "cleanProfile" => id && r.Mask == 0 && ValidProfile(r.Action == "cleanProfile", r.Id, values),
            "stop" or "batchReset" or "batchStatus" or "cleanStatus" or "cleanReset" or "recovery" or "scheduleApprove" => r.Id == 0 && r.Mask == 0,
            _ => false
        };
        if (!valid || r.Action is not ("assayProfile" or "cleanProfile") && values.Length != 0 ||
            (r.Action == "image" ? r.CaptureId is < 1 or > 65536 : r.CaptureId != 0) ||
            (r.Action == "recovery" ? !r.InspectionConfirmed : r.Action is not ("batchReset" or "cleanReset") && r.InspectionConfirmed) ||
            (r.Action == "scheduleApprove" ? r.SlotId is null : r.SlotId is not null) ||
            IsPromptAction(r.Action) && r.ExpectedPromptId is null ||
            r.Action is "route" or "confirm" or "optical" or "image" && r.ExpectedBatchId is null)
            throw AppException.BadRequest("Unsupported WaterBench action or parameters.");
    }

    public static bool Fresh(WaterBenchControlSnapshot? s, int configurationVersion, DateTime now) =>
        s is not null && s.ConfigurationVersion == configurationVersion && s.ReceivedAt <= now.AddSeconds(5) &&
        now - s.ReceivedAt <= SnapshotMaxAge && s.ObservedAt <= now.AddSeconds(5) && now - s.ObservedAt <= SnapshotMaxAge;

    public static void EnsureBinding(WaterBenchOperatorRequest r, WaterBenchControlSnapshot? s, int version, DateTime now)
    {
        if (r.ExpectedConfigurationVersion != version || !Fresh(s, version, now))
            throw AppException.Conflict("Fresh synchronized Kiosk status required. Refresh before sending a command.");
        if (s!.ConnectionId != r.ExpectedConnectionId || s.BootId != r.ExpectedBootId)
            throw AppException.Conflict("Kiosk connection or firmware boot changed. Refresh and inspect the current state.");
        using var document = JsonDocument.Parse(s.StatusJson);
        var status = document.RootElement;
        if (!status.TryGetProperty("remoteControlEnabled", out var remote) || remote.ValueKind != JsonValueKind.True ||
            !status.TryGetProperty("controlEnabled", out var control) || control.ValueKind != JsonValueKind.True)
            throw AppException.Conflict("Remote supervised control is disabled on this Kiosk.");
        string? active = status.TryGetProperty("activeBatch", out var batch) && batch.ValueKind == JsonValueKind.String ? batch.GetString() : null;
        if (r.ExpectedBatchId != active)
            throw AppException.Conflict("The active batch changed. Refresh before continuing.");
        if (IsPromptAction(r.Action))
        {
            if (!status.TryGetProperty("operatorPrompt", out var prompt) || prompt.ValueKind != JsonValueKind.Object ||
                !prompt.TryGetProperty("promptId", out var promptId) || promptId.ValueKind != JsonValueKind.String || !promptId.TryGetGuid(out var actualId) || actualId != r.ExpectedPromptId ||
                !prompt.TryGetProperty("action", out var action) || action.ValueKind != JsonValueKind.String || action.GetString() != r.Action ||
                !prompt.TryGetProperty("channel", out var channel) || channel.ValueKind != JsonValueKind.Number || !channel.TryGetInt32(out var actualChannel) || actualChannel != r.Id ||
                r.Action == "image" && (!prompt.TryGetProperty("captureId", out var capture) || capture.ValueKind != JsonValueKind.Number || !capture.TryGetUInt32(out var captureId) || captureId != r.CaptureId))
                throw AppException.Conflict("The operator prompt changed. Refresh and confirm the current step.");
        }
        if (IsStart(r.Action) || r.Action is "cleanStart" or "cleanProfile" or "assayProfile")
        {
            if (!status.TryGetProperty("master", out var master) || master.ValueKind != JsonValueKind.Object ||
                !master.TryGetProperty("revision", out var revision) || revision.ValueKind != JsonValueKind.Number ||
                !revision.TryGetInt32(out var rev) || rev != 3)
                throw AppException.Conflict("Shared pump control requires EITEK revision 3.");
            if (IsStart(r.Action) || r.Action == "cleanStart")
                RequireTimings(status, r.Action == "cleanStart", r.Action == "manual" ? r.Mask : 7);
        }
        if (IsStart(r.Action) &&
            (!status.TryGetProperty("scheduleReadiness", out var ready) || ready.ValueKind != JsonValueKind.String || ready.GetString() != "ready"))
            throw AppException.Conflict("The Kiosk is not ready to start an assay.");
    }

    private static void RequireTimings(JsonElement status, bool rinse, int mask)
    {
        if (!status.TryGetProperty("pumpProfiles", out var profiles) || profiles.ValueKind != JsonValueKind.Object ||
            !profiles.TryGetProperty(rinse ? "clean" : "assay", out var bank) || bank.ValueKind != JsonValueKind.Object)
            throw AppException.Conflict("Waiting for confirmed pump profiles.");
        uint? fill = null, total = null;
        for (int id = 1; id <= 3; id++)
        {
            if ((mask & (1 << (id - 1))) == 0) continue;
            if (!bank.TryGetProperty(id.ToString(System.Globalization.CultureInfo.InvariantCulture), out var row) ||
                row.ValueKind != JsonValueKind.Array || row.GetArrayLength() is not (6 or 7) ||
                row.EnumerateArray().Any(v => v.ValueKind != JsonValueKind.Number || !v.TryGetUInt32(out _)))
                throw AppException.Conflict("Missing or invalid confirmed pump profile.");
            var values = row.EnumerateArray().Select(v => v.GetUInt32()).ToArray();
            if (!ValidProfile(rinse, id, values) || fill.HasValue &&
                (fill != values[1] || total != (rinse ? values[4] : values[^1])))
                throw AppException.Conflict("Invalid or mismatched shared pump timings.");
            fill = values[1];
            total = rinse ? values[4] : values[^1];
        }
    }

    public static void ValidateSync(WaterBenchControlSyncRequest r, DateTime now)
    {
        if (r.StationId == Guid.Empty || r.ConnectionId == Guid.Empty || r.ConfigurationVersion < 0 ||
            r.BootId is not null && !WaterBenchBatchTimeline.Hex16(r.BootId) ||
            r.ObservedAt == default || r.ObservedAt.UtcDateTime > now.AddMinutes(1) || r.ObservedAt.UtcDateTime < now.AddMinutes(-2) ||
            r.Status.ValueKind != JsonValueKind.Object || r.Schedule.ValueKind != JsonValueKind.Object ||
            Encoding.UTF8.GetByteCount(r.Status.GetRawText()) > 65536 || Encoding.UTF8.GetByteCount(r.Schedule.GetRawText()) > 16384 ||
            r.Outcomes?.Count > 100 || r.Outcomes is not null &&
                (r.Outcomes.Any(x => x is null) || r.Outcomes.Select(x => x.RequestId).Distinct().Count() != r.Outcomes.Count))
            throw AppException.BadRequest("Invalid Kiosk control snapshot.");
        if (!r.Status.TryGetProperty("connection", out var connection) || connection.ValueKind != JsonValueKind.String || !connection.TryGetGuid(out var connectionId) || connectionId != r.ConnectionId ||
            !r.Status.TryGetProperty("gatewayBootId", out var boot) ||
            (boot.ValueKind == JsonValueKind.Null ? null : boot.ValueKind == JsonValueKind.String ? boot.GetString() : "invalid") != r.BootId)
            throw AppException.BadRequest("Snapshot connection and boot identity mismatch.");
        foreach (var outcome in r.Outcomes ?? []) ValidateOutcome(outcome);
    }

    public static void ValidateOutcome(WaterBenchOperatorOutcome outcome)
    {
        if (outcome is null || outcome.RequestId == Guid.Empty || outcome.Status is not
            ("awaiting_ack" or "acknowledged" or "accepted" or "rejected" or "unknown_no_replay") ||
            outcome.Message?.Length > 500 || outcome.Message?.Any(char.IsControl) == true)
            throw AppException.BadRequest("Invalid command outcome.");
    }

    public static void Expire(WaterBenchOperatorCommand command, DateTime now)
    {
        if (command.Status == "pending" && command.ExpiresAt <= now)
        {
            command.Status = "expired";
            command.ResultMessage = "Expired before delivery; nothing was dispatched.";
            command.OutcomeAt = now;
        }
        else if (command.Status is "dispatched" or "awaiting_ack" && command.DispatchedAt <= now - OutcomeWait)
        {
            command.Status = "unknown_no_replay";
            command.ResultMessage = "No definitive outcome. Inspect Kiosk and hardware; the request will not be replayed.";
            command.OutcomeAt = now;
        }
    }

    public static void ApplyOutcome(WaterBenchOperatorCommand command, WaterBenchOperatorOutcome outcome, DateTime now)
    {
        ValidateOutcome(outcome);
        if (command.RequestId != outcome.RequestId || command.DispatchedAt is null || command.Status is "pending" or "expired")
            throw AppException.Conflict("The Kiosk cannot acknowledge an undispatched command.");
        if (command.Status is "accepted" or "acknowledged" or "rejected")
        {
            if (command.Status != outcome.Status) throw AppException.Conflict("The terminal command outcome is immutable.");
            return;
        }
        // Late journal evidence may resolve uncertainty, but can never cause another dispatch.
        if (command.Status == "unknown_no_replay" && outcome.Status == "awaiting_ack") return;
        command.Status = outcome.Status;
        command.ResultMessage = outcome.Message;
        command.OutcomeAt = now;
    }

    public static JsonElement View(WaterBenchOperatorCommand command)
    {
        var value = JsonNode.Parse(command.RequestJson)!.AsObject();
        value["status"] = command.Status;
        value["createdAt"] = command.CreatedAt;
        value["expiresAt"] = command.ExpiresAt;
        value["dispatchedAt"] = command.DispatchedAt;
        value["outcomeAt"] = command.OutcomeAt;
        value["resultMessage"] = command.ResultMessage;
        value["physicalCompletionConfirmed"] = false;
        return JsonSerializer.SerializeToElement(value, Json);
    }
}
