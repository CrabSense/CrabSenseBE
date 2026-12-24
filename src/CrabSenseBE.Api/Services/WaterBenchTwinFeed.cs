using System.Text.Json;
using System.Text.RegularExpressions;
using CrabSenseBE.Domain.Entities;
using Microsoft.Extensions.Caching.Memory;

namespace CrabSenseBE.Api.Services;

public sealed record TwinChange(long Sequence, DateTimeOffset At, int Local, int Dosing, int Vial, int? RelayMask = null);
public sealed record TwinReading(long Sequence, DateTimeOffset ObservedAt, bool Linked, int Local, int Dosing,
    int Vial, TwinChange[] Recent, int? RelayMask = null);
public sealed record TwinUpload(Guid StationId, int ConfigurationVersion, Guid ConnectionId, string BootId,
    string MasterHardwareId, string SlaveHardwareId, TwinReading Reading);
public readonly record struct TwinScope(Guid StationId, int Version, Guid ConnectionId, string BootId);

// Live-only signals are deliberately separate from control, AI and verified water evidence.
// The existing control snapshot pins the active station, paired boards and connection.
public sealed class WaterBenchTwinFeed(TimeProvider? clock = null) : IDisposable
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly MemoryCache _feeds = new(new MemoryCacheOptions { SizeLimit = 1024 });
    private sealed class Slot
    {
        public TwinReading? Value;
        public TaskCompletionSource Updated = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public static bool Matches(WaterBenchStation station, WaterBenchControlSnapshot? snapshot, DateTime now)
    {
        if (snapshot is null || snapshot.StationId != station.Id || snapshot.ConnectionId == Guid.Empty ||
            !WaterBenchOperatorPolicy.Fresh(snapshot,station.ConfigurationVersion,now) ||
            !Regex.IsMatch(snapshot.BootId ?? "", @"\A[0-9a-f]{16}\z")) return false;
        using var doc = JsonDocument.Parse(snapshot.StatusJson);
        var s = doc.RootElement;
        static bool Board(JsonElement s, string role, string id) =>
            s.TryGetProperty(role,out var board) && board.ValueKind==JsonValueKind.Object &&
            board.TryGetProperty("hardwareId",out var hw) && hw.ValueKind==JsonValueKind.String && hw.GetString()==id &&
            board.TryGetProperty("outputsEnabled",out var enabled) && enabled.ValueKind==JsonValueKind.True;
        return s.ValueKind == JsonValueKind.Object &&
            s.TryGetProperty("identified",out var identified) && identified.ValueKind==JsonValueKind.True &&
            s.TryGetProperty("recoveryRequired",out var fault) && fault.ValueKind==JsonValueKind.False &&
            Board(s,"master",station.MasterHardwareId) && Board(s,"slave",station.SlaveHardwareId);
    }

    private static bool ValidOutputs(int local, int dosing, int vial, int? relayMask)
    {
        if (local is < 0 or 1 or > 8 || dosing is < 0 or > 7 || vial is < 0 or > 3 ||
            (local != 0 && dosing != 0)) return false;
        int single = local == 0 ? 0 : 1 << (local - 1);
        if (local == 6 && vial != 0) return false;
        if (relayMask is not int mask || mask == single) return true;
        if (vial != 0 || dosing != 0 || local == 0) return false;
        // Only Y3–Y6 during the second pass, then the remaining drain valves.
        return mask == 60 ? local == 6 :
            (mask & ~28) == 0 && (mask & -mask) == single;
    }

    public static bool Valid(TwinReading? r, DateTimeOffset now)
    {
        if (r is null || r.Sequence is <1 or >9007199254740991L ||
            r.ObservedAt > now.AddMilliseconds(500) || now-r.ObservedAt>=TimeSpan.FromSeconds(3) ||
            !ValidOutputs(r.Local,r.Dosing,r.Vial,r.RelayMask) || r.Recent is null || r.Recent.Length>12 ||
            (!r.Linked && (r.Local!=0 || r.Dosing!=0 || r.Recent.Length!=0))) return false;
        long last = 0;
        foreach (var change in r.Recent)
        {
            if (change is null || change.Sequence<=last || change.Sequence>r.Sequence ||
                !ValidOutputs(change.Local,change.Dosing,change.Vial,change.RelayMask) || change.At>now.AddMilliseconds(500) ||
                change.At==default) return false;
            last = change.Sequence;
        }
        return true;
    }

    private Slot Get(TwinScope scope)
    {
        lock (_feeds)
        {
            if (_feeds.TryGetValue(scope,out Slot? current) && current is not null) return current;
            return _feeds.Set(scope,new Slot(),new MemoryCacheEntryOptions
            {
                SlidingExpiration=TimeSpan.FromMinutes(1),Size=1
            });
        }
    }

    public bool Publish(TwinScope scope,TwinReading signal,DateTimeOffset now)
    {
        if (!Valid(signal,now)) return false;
        var slot=Get(scope);
        lock (slot)
        {
            if (slot.Value is {} old && (signal.Sequence<=old.Sequence || signal.ObservedAt<old.ObservedAt))
                return false;
            slot.Value=signal;
            slot.Updated.TrySetResult();
            slot.Updated=new(TaskCreationOptions.RunContinuationsAsynchronously);
            return true;
        }
    }

    public async Task<TwinReading?> Next(TwinScope scope, long after, CancellationToken ct)
    {
        var slot=Get(scope);
        Task wait;
        lock (slot)
        {
            if (slot.Value is {} current && current.Sequence!=after && Valid(current,_clock.GetUtcNow()))
                return current;
            wait=slot.Updated.Task;
        }
        try { await wait.WaitAsync(TimeSpan.FromMilliseconds(1600),ct); }
        catch (TimeoutException) { }
        lock (slot) return Valid(slot.Value,_clock.GetUtcNow()) ? slot.Value : null;
    }

    public void Dispose() => _feeds.Dispose();
}
