using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.Services;
using CrabSenseBE.Domain.Entities;

namespace CrabSenseBE.Api.Services;

/// <summary>Operator commands only. Does not grant access to generic edge queues or automation.</summary>
public static class WaterBenchControlAccess
{
    private const string Scope = "WaterBench:SupervisedStation";

    public static bool IsDisabled(IConfiguration config, WaterBenchStation station)
    {
        if (station.RevokedAt is not null) return true;
        var grant = config.GetSection(Scope);
        if (!grant.Exists()) return HardwareControlGuard.IsDisabled(config);

        return !MatchesId(grant["StationId"], station.Id)
            || !MatchesId(grant["KioskId"], station.KioskId)
            || !MatchesBoard(grant["MasterHardwareId"], station.MasterHardwareId)
            || !MatchesBoard(grant["SlaveHardwareId"], station.SlaveHardwareId)
            || station.MasterHardwareId == station.SlaveHardwareId;
    }

    public static void RequireEnabled(IConfiguration config, WaterBenchStation station)
    {
        if (IsDisabled(config, station))
            throw new AppException("Supervised control is disabled for this WaterBench station.", 503);
    }

    private static bool MatchesId(string? value, Guid actual) =>
        actual != Guid.Empty && Guid.TryParseExact(value, "D", out var expected) && expected == actual;

    private static bool MatchesBoard(string? value, string actual) =>
        value is { Length: 12 } && value.All(char.IsAsciiHexDigit) &&
        string.Equals(value, actual, StringComparison.Ordinal);
}
