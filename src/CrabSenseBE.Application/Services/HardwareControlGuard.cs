using CrabSenseBE.Application.Common;
using CrabSenseBE.Domain.Entities;
using Microsoft.Extensions.Configuration;

namespace CrabSenseBE.Application.Services;

/// <summary>Software deployment lock; not a physical emergency stop.</summary>
public static class HardwareControlGuard
{
    // Existing in-process test fixtures may omit configuration. All deployed
    // applications load appsettings.json, with the lock enabled by default.
    public static bool IsDisabled(IConfiguration? configuration) =>
        configuration?.GetValue("EdgeSync:ControlDisabled", false) ?? false;

    public static bool IsExplicitRelayDevice(IConfiguration? configuration, string deviceCode) =>
        configuration?.GetSection("EdgeSync:RelayControlDevices")
            .Get<string[]>()?.Contains(deviceCode, StringComparer.OrdinalIgnoreCase) ?? false;

    public static bool IsRelayDisabled(IConfiguration? configuration, string deviceCode) =>
        IsDisabled(configuration) && !IsExplicitRelayDevice(configuration, deviceCode);

    // The test controller has no GPIO or load. Keep its commissioning distinct
    // from a technician's physical verification of a real output.
    public static bool IsTestSimulator(Device device) =>
        device.DeviceCode == "CrabSense-SIM1" && device.HardwareModel == "ESP32-V1-SIM";

    public static bool IsCommissionedForRelay(Device device, ControllerPort port) =>
        port.CommissioningStatus == "Verified" ||
        (IsTestSimulator(device) && port.CommissioningStatus == "Simulated");

    public static void RequireRelayEnabled(IConfiguration? configuration, string deviceCode)
    {
        if (IsRelayDisabled(configuration, deviceCode))
            throw new AppException("Relay control is disabled for this device.", 503);
    }

    public static bool IsRailDisabled(IConfiguration? configuration, bool linkedHardwareRail) =>
        IsDisabled(configuration) && (!linkedHardwareRail
            || configuration?.GetValue("EdgeSync:RailControlEnabled", false) != true);

    public static void RequireRailEnabled(IConfiguration? configuration, bool linkedHardwareRail)
    {
        if (IsRailDisabled(configuration, linkedHardwareRail))
            throw new AppException("Hardware control is disabled for this rail.", 503);
    }

    public static void RequireEnabled(IConfiguration? configuration)
    {
        if (IsDisabled(configuration))
            throw new AppException("Hardware control is disabled: FE/App-only deployment.", 503);
    }
}
