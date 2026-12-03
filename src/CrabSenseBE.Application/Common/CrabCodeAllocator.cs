using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Interfaces;

namespace CrabSenseBE.Application.Common;

/// <summary>
/// Cấp mã cua hệ thống CRAB-0001… dùng chung cho mọi luồng thả cua.
/// <para>
/// <c>Crabs.Code</c> có unique index và không được NULL, mà default của entity là chuỗi rỗng.
/// Luồng mobile (<c>POST /api/boxes/{id}/crabs</c>) từng bỏ qua bước cấp mã, nên con cua đầu tiên
/// lưu với Code = "" còn mọi lần thả sau đó vi phạm IX_Crabs_Code -> 500.
/// </para>
/// </summary>
public static class CrabCodeAllocator
{
    private const string Prefix = "CRAB-";

    /// <summary>Số kế tiếp chưa dùng, tính theo cả Code lẫn Tag để không đụng mã cũ.</summary>
    public static async Task<int> NextNumberAsync(
        IRepository<Crab> crabs, CancellationToken ct = default)
    {
        var all = await crabs.GetAllAsync(ct);
        var used = new HashSet<int>();
        var max = 0;
        foreach (var c in all)
        {
            foreach (var raw in new[] { c.Code, c.Tag })
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                if (!raw.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) continue;
                // Tag của mobile là CRAB-<epoch millis>: tràn int nên bị bỏ qua, không nhiễm vào dãy.
                if (!int.TryParse(raw[Prefix.Length..], out var n)) continue;
                used.Add(n);
                if (n > max) max = n;
            }
        }

        for (var i = 1; i <= max + 1; i++)
        {
            if (!used.Contains(i)) return i;
        }

        return max + 1;
    }

    /// <summary>Mã dự kiến kế tiếp — chỉ để hiển thị trước, không giữ chỗ.</summary>
    public static async Task<string> PeekNextAsync(
        IRepository<Crab> crabs, CancellationToken ct = default)
        => $"{Prefix}{await NextNumberAsync(crabs, ct):D4}";

    /// <summary>Mã chắc chắn chưa tồn tại trong bảng Crabs.</summary>
    public static async Task<string> AllocateAsync(
        IRepository<Crab> crabs, CancellationToken ct = default)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var code = await PeekNextAsync(crabs, ct);
            if (!await crabs.AnyAsync(c => c.Code == code, ct))
                return code;
        }

        throw AppException.Conflict("Could not allocate a unique crab code. Retry.");
    }

    /// <summary>
/// Allocates distinct candidate crab codes for a complete
/// canonical stocking registration request.
///
/// Existing crab codes, legacy tags, crab QR values, and
/// traceability QR codes are considered when allocating
/// candidates.
///
/// This method does not reserve identifiers or persist
/// changes. The caller must execute allocation inside the
/// existing serializable transaction and rely on database
/// uniqueness constraints for final concurrency protection.
/// </summary>
internal static async Task<IReadOnlyList<string>>
    AllocateRegistrationBatchAsync(
        IUnitOfWork uow,
        int quantity,
        CancellationToken ct = default)
{
    ArgumentNullException.ThrowIfNull(uow);

    if (quantity < 1 ||
        quantity > CrabLotStockingRegistrationGuard.MaxBatchSize)
    {
        throw AppException.BadRequest(
            "Invalid registration batch quantity.");
    }

    ct.ThrowIfCancellationRequested();

    var existingCrabs =
        await uow.Crabs.GetAllAsync(ct);

    var existingQrCodes =
        await uow.QrCodes.GetAllAsync(ct);

    var occupiedNumbers = new HashSet<int>();

    foreach (var crab in existingCrabs)
    {
        ct.ThrowIfCancellationRequested();

        AddOccupiedRegistrationNumber(
            occupiedNumbers,
            crab.Code);

        AddOccupiedRegistrationNumber(
            occupiedNumbers,
            crab.Tag);

        AddOccupiedRegistrationNumber(
            occupiedNumbers,
            crab.QrCode);
    }

    foreach (var qr in existingQrCodes)
    {
        ct.ThrowIfCancellationRequested();

        AddOccupiedRegistrationNumber(
            occupiedNumbers,
            qr.Code);
    }

    var result = new List<string>(quantity);

    // Use a wider counter to avoid integer overflow
    // while searching the supported identifier range.
    for (long candidate = 1;
         candidate <= int.MaxValue &&
         result.Count < quantity;
         candidate++)
    {
        ct.ThrowIfCancellationRequested();

        var number = (int)candidate;

        if (!occupiedNumbers.Add(number))
        {
            continue;
        }

        result.Add(
            Prefix +
            number.ToString(
                "D4",
                System.Globalization.CultureInfo.InvariantCulture));
    }

    if (result.Count != quantity)
    {
        throw AppException.Conflict(
            "Could not allocate enough unique crab codes.");
    }

    return result.AsReadOnly();
}

/// <summary>
/// Reserves a numeric crab identity represented by an
/// existing CRAB- identifier or its QR-CRAB- equivalent.
/// </summary>
private static void AddOccupiedRegistrationNumber(
    HashSet<int> occupiedNumbers,
    string? raw)
{
    if (string.IsNullOrWhiteSpace(raw))
    {
        return;
    }

    var value = raw.Trim();

    const string qrPrefix = "QR-";

    if (value.StartsWith(
            qrPrefix,
            StringComparison.OrdinalIgnoreCase))
    {
        value = value[qrPrefix.Length..];
    }

    if (!value.StartsWith(
            Prefix,
            StringComparison.OrdinalIgnoreCase))
    {
        return;
    }

    if (int.TryParse(
            value[Prefix.Length..],
            System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture,
            out var number) &&
        number > 0)
    {
        occupiedNumbers.Add(number);
    }
}

}
