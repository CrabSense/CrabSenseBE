using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.IoT;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;

namespace CrabSenseBE.Application.Services;

public sealed partial class EdgeCommandService
{
    private const string RasSource = "ras3d:";

    // Separate from the general relay endpoint: Farm Admin may address only
    // equipment in their own circuit, never supply an arbitrary board/channel.
    public async Task<ApiResponse<EdgeCommandDto>> EnqueueRasEquipmentAsync(Guid areaId, Guid equipmentId,
        RasEquipmentCommandRequest request, CancellationToken ct = default)
    {
        if (request.Command is not ("on" or "off") || request.RequestId == Guid.Empty ||
            request.WaterSystemId == Guid.Empty || request.PortId == Guid.Empty ||
            request.ControllerDeviceId == Guid.Empty || request.ConfigVersion <= 0)
            throw AppException.BadRequest("Cần xác định đúng thiết bị, cổng và lệnh bật hoặc tắt.");

        return await _uow.ExecuteSerializableAsync(async token =>
        {
            var actor = await _areas.CurrentUserAsync(token);
            if (actor?.Role != UserRole.FarmAdministrator)
                throw AppException.Forbidden("Chỉ quản trị viên trại được điều khiển thiết bị từ mô phỏng.");
            await _areas.EnsureAsync(areaId, manage: true, token);
            var snapshot = await RasEquipmentSignals.ReadAsync(_uow, _configuration, areaId, request.WaterSystemId, token);
            var output = snapshot.FirstOrDefault(r => r.EquipmentId == equipmentId)
                ?? throw AppException.NotFound("Thiết bị RAS trong khu");
            if (output.ControllerDeviceId != request.ControllerDeviceId || output.PortId != request.PortId ||
                output.ConfigVersion != request.ConfigVersion || output.Channel == null)
                throw AppException.Conflict("Liên kết thiết bị đã thay đổi. Hãy tải lại sơ đồ RAS.");
            HardwareControlGuard.RequireRelayEnabled(_configuration, output.DeviceCode);

            var channel = output.Channel.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var source = $"{RasSource}{request.WaterSystemId:N}:{equipmentId:N}:{request.PortId:N}";
            var key = request.RequestId.ToString("N");
            // Replaying a submitted request must not create a second command,
            // even if the first command has already reached its target.
            var existing = await _uow.EdgeCommands.FirstOrDefaultAsync(
                c => c.DeviceCode == output.DeviceCode && c.CorrelationId == key, token);
            if (existing is not null)
            {
                if (existing.RequestedByUserId != actor.Id || existing.RequestSource != source ||
                    existing.InventoryRevision != request.ConfigVersion || existing.Channel != channel ||
                    existing.Command != request.Command)
                    throw AppException.Conflict("Mã yêu cầu đã được sử dụng cho lệnh khác.");
                return ApiResponse<EdgeCommandDto>.Ok(Map(existing));
            }
            if (output.Control != "ready")
                throw AppException.Conflict(output.Control switch
                {
                    "unbound" => "Cổng theo dõi chưa khớp với rơ-le của thành phần RAS.",
                    "unverified" => "Cổng điều khiển chưa được nghiệm thu.",
                    "auto" => "Thiết bị đang được điều khiển tự động.",
                    "busy" => "Kênh đang chờ xác nhận lệnh trước.",
                    _ => "Chưa có tín hiệu hợp lệ từ bộ điều khiển."
                });
            if (request.Command == output.State)
                throw AppException.Conflict("Thiết bị đã ở trạng thái yêu cầu.");
            return await EnqueueCoreAsync(new EnqueueEdgeCommandRequest(output.DeviceCode, request.Command, channel, key),
                actor.Id, source, areaId, token);
        }, ct);
    }

    // The link, controller revision or owner's access may have changed while the
    // command waited for the next Kiosk heartbeat. Recheck before each delivery.
    private async Task<bool> StillBoundAsync(Device device, EdgeCommand command, CancellationToken ct)
    {
        var parts = command.RequestSource[RasSource.Length..].Split(':');
        if (parts.Length != 3 || !Guid.TryParseExact(parts[0], "N", out var systemId) ||
            !Guid.TryParseExact(parts[1], "N", out var equipmentId) || !Guid.TryParseExact(parts[2], "N", out var portId) ||
            device.FarmingAreaId is not Guid areaId || command.RequestedByUserId is not Guid actorId)
            return false;
        var actor = await _uow.Users.GetByIdAsync(actorId, ct);
        if (actor is not { Role: UserRole.FarmAdministrator, IsActive: true } ||
            !(await _areas.AssignedAreaIdsAsync(actor, ct)).Contains(areaId)) return false;
        var current = await RasEquipmentSignals.ReadAsync(_uow, _configuration, areaId, systemId, ct, includeCommands: false);
        return current.Any(r => r.EquipmentId == equipmentId && r.ControllerDeviceId == device.Id &&
            r.PortId == portId && r.ConfigVersion == command.InventoryRevision && r.Control == "ready" &&
            r.Channel?.ToString(System.Globalization.CultureInfo.InvariantCulture) == command.Channel);
    }
}
