namespace CrabSenseBE.Application.Common;

internal sealed record FrozenInboundLocations(string? Softshell, string? Hardshell)
{
    internal string? ForType(bool softshell) => softshell ? Softshell : Hardshell;

    internal static FrozenInboundLocations Resolve(
        IEnumerable<bool> types, string? softshell, string? hardshell, string? legacyLocation)
    {
        var groups = types.ToHashSet();
        // Client cũ chỉ có một ô vị trí. Chỉ nhận khi phiếu có đúng một loại.
        if (groups.Count == 1 && softshell is null && hardshell is null)
        {
            if (groups.Contains(true)) softshell = legacyLocation;
            else hardshell = legacyLocation;
        }

        var locations = new FrozenInboundLocations(
            groups.Contains(true) ? Require(softshell, "cua lột") : null,
            groups.Contains(false) ? Require(hardshell, "cua thịt") : null);
        if (locations.Softshell is not null && locations.Hardshell is not null &&
            SamePosition(locations.Softshell, locations.Hardshell))
            throw AppException.BadRequest("Cua lột và cua thịt phải có vị trí riêng.");
        return locations;
    }

    internal static string PositionKey(string value) =>
        string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Normalize().ToUpperInvariant();

    internal static bool SamePosition(string left, string right) =>
        PositionKey(left) == PositionKey(right);

    private static string Require(string? location, string type)
    {
        var value = location?.Trim();
        if (string.IsNullOrEmpty(value) || value.Length > 200)
            throw AppException.BadRequest($"Cần nhập vị trí cho {type}, tối đa 200 ký tự.");
        return value;
    }
}
