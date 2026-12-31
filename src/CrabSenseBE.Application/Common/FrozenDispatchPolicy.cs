namespace CrabSenseBE.Application.Common;

internal static class FrozenDispatchPolicy
{
    // Ứng dụng cũ chỉ gửi barcode. Nhập tay luôn phải đối chiếu với mã cua trong kho.
    internal static string CheckMethod(string? method, string? entered, string actual)
    {
        if (method is null && entered is null || method == "Scan" && entered is null)
            return "Scan";
        if (method != "Manual" && method is not null)
            throw AppException.BadRequest("Phương thức xác nhận không hợp lệ.");
        if (string.IsNullOrWhiteSpace(entered) ||
            !string.Equals(entered.Trim(), actual, StringComparison.OrdinalIgnoreCase))
            throw AppException.BadRequest("Mã cua không khớp barcode. Vui lòng kiểm tra lại tem.");
        return "Manual";
    }

    internal sealed record Candidate(Guid Id, string Barcode, DateTime HarvestDate,
        bool? IsSoftshell, bool IsReserved, string? StorageLocation = null);

    internal sealed record Selection(IReadOnlyList<Candidate> Items, bool WholeTypeGroup);

    internal static bool CanConfirmByLocation(
        IReadOnlyCollection<Candidate> selected, IReadOnlyCollection<Candidate> onHand)
    {
        if (selected.Count == 0 || selected.Any(x => string.IsNullOrWhiteSpace(x.StorageLocation)))
            return false;

        var positions = selected.Select(x => FrozenInboundLocations.PositionKey(x.StorageLocation!)).ToHashSet();
        var ids = selected.Select(x => x.Id).ToHashSet();
        // Cua mới nhập vẫn có thể xuất sau. Nếu cùng vị trí với cua đã giữ,
        // hoặc chưa xác định vị trí, cần quét để kiểm tra chính xác.
        return onHand.All(x => ids.Contains(x.Id) ||
            (!string.IsNullOrWhiteSpace(x.StorageLocation) &&
             !positions.Contains(FrozenInboundLocations.PositionKey(x.StorageLocation))));
    }

    internal static Selection Select(
        IEnumerable<Candidate> onHand, bool isSoftshell, int quantity)
    {
        if (quantity <= 0)
            throw AppException.BadRequest("Số cua xuất phải lớn hơn 0.");

        // Chỉ chọn cua có loại đã được ghi nhận trên phiếu thu hoạch.
        var sameType = onHand.Where(item => item.IsSoftshell == isSoftshell).ToArray();
        var selected = sameType.Where(item => !item.IsReserved)
            .OrderBy(item => item.HarvestDate)
            .ThenBy(item => item.Id)
            .Take(quantity)
            .ToArray();
        if (selected.Length != quantity)
            throw AppException.Conflict("Lô không đủ cua đúng loại để giữ xuất.");

        // Cua đã giữ ở yêu cầu khác vẫn thuộc tồn thực tế của loại này.
        return new Selection(selected, selected.Length == sameType.Length);
    }

    internal static void ValidateConfirmation(
        IReadOnlyCollection<Candidate> reserved, bool wholeTypeGroup,
        bool groupChecked, IReadOnlyCollection<string> scans,
        IEnumerable<Guid> currentTypeIds)
    {
        if (reserved.Count == 0)
            throw AppException.Conflict("Yêu cầu không có cua đã giữ.");

        if (groupChecked)
        {
            if (!wholeTypeGroup || scans.Count > 0)
                throw AppException.BadRequest("Dòng này cần quét barcode từng con.");

            // Kiểm tra danh sách ID để phát hiện cả trường hợp đổi cua nhưng số lượng giữ nguyên.
            if (!reserved.Select(item => item.Id).ToHashSet().SetEquals(currentTypeIds))
                throw AppException.Conflict("Nhóm cua đã thay đổi. Hãy quét từng con đã giữ.");
            return;
        }

        var expected = reserved.Select(item => item.Barcode).ToHashSet(StringComparer.Ordinal);
        var actual = scans.Select(code => code?.Trim() ?? string.Empty)
            .ToHashSet(StringComparer.Ordinal);
        if (expected.Contains(string.Empty) || expected.Count != reserved.Count ||
            actual.Count != scans.Count || !actual.SetEquals(expected))
            throw AppException.BadRequest("Barcode bị trùng, thiếu hoặc có cua ngoài yêu cầu.");
    }
}
