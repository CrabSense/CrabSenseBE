using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Entities;

namespace CrabSenseBE.Application.Services;

/// <summary>Physical rack bays, independent of camera calibration and map coordinates.</summary>
internal sealed class BoxPositions
{
    private readonly RowFrame? _frame;
    private readonly HashSet<(int Tier, int Column)> _taken = [];
    private int _cursor;

    public BoxPositions(RowFrame? frame, IEnumerable<Box> existing)
    {
        _frame = frame;
        foreach (var box in existing)
        {
            if (box.TierNumber == null && box.ColumnNumber == null) continue;
            if (frame == null || box.TierNumber is not > 0 || box.TierNumber > frame.Tiers
                || box.ColumnNumber is not > 0 || box.ColumnNumber > frame.Columns)
                throw AppException.BadRequest($"Hộp {box.Code} ở tầng {box.TierNumber}, cột {box.ColumnNumber} nằm ngoài kệ mới. Hãy chuyển hộp trước.");
            if (!_taken.Add((box.TierNumber.Value, box.ColumnNumber.Value)))
                throw AppException.Conflict("Có hai hộp trùng vị trí trong cùng dãy.");
        }
    }

    public void Place(Box box, int? tier = null, int? column = null)
    {
        if (tier != null || column != null)
        {
            if (_frame == null)
                throw AppException.BadRequest("Hãy khai báo số tầng và số cột cho dãy trước khi chọn vị trí.");
            if (tier is not > 0 || column is not > 0 || tier > _frame.Tiers || column > _frame.Columns)
                throw AppException.BadRequest($"Chọn tầng từ 1 đến {_frame.Tiers} và cột từ 1 đến {_frame.Columns}.");
            if (!_taken.Add((tier.Value, column.Value)))
                throw AppException.Conflict($"Tầng {tier}, cột {column} đã có hộp. Hãy chọn ô trống khác.");
            (box.TierNumber, box.ColumnNumber) = (tier, column);
            return;
        }

        // Legacy rows have a capacity but no physical dimensions yet.
        if (_frame == null) return;
        while (_cursor < _frame.Capacity)
        {
            var slot = (_cursor / _frame.Columns + 1, _cursor % _frame.Columns + 1);
            _cursor++;
            if (!_taken.Add(slot)) continue;
            (box.TierNumber, box.ColumnNumber) = slot;
            return;
        }
        throw AppException.Conflict("Dãy đã hết ô trống.");
    }
}
