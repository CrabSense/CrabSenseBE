using CrabSenseBE.Application.Common;

namespace CrabSenseBE.Application.Services;

/// <summary>Empty rack dimensions, in meters. Only the two counts are stored alongside existing capacity.</summary>
internal sealed record RowFrame(int Tiers, int Columns)
{
    // 336 mm per box, 15 mm between boxes, 80 mm at either end.
    public decimal Length => (Columns * 336 + (Columns - 1) * 15 + 160) / 1000m;
    public decimal Width => 0.55m;
    // The first shelf sits 780 mm above the floor. Allow 330 mm above the last shelf.
    public decimal Height => (780 + (Tiers - 1) * 320 + 330) / 1000m;
    public int Capacity => Tiers * Columns;

    public static RowFrame? FromCounts(int? tiers, int? columns)
    {
        if (tiers is null && columns is null) return null;
        if (tiers is not > 0 || columns is not > 0)
            throw AppException.BadRequest("Vui lòng nhập cả số tầng và số cột là số nguyên dương.");
        if ((long)tiers.Value * columns.Value > 500)
            throw AppException.BadRequest("Sức chứa tối đa của một dãy là 500 hộp.");
        return new(tiers.Value, columns.Value);
    }
}
