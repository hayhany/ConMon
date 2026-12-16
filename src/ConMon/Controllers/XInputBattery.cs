using System;
using System.Collections.Generic;
using ConMon.Diagnostics;
using ConMon.Interop;

namespace ConMon.Controllers;

/// <summary>
/// Xbox controllers via XInput (e.g. on the Xbox Wireless Adapter). XInput only reports
/// Empty/Low/Medium/Full, so these readings are approximate.
/// </summary>
internal static class XInputBattery
{
    private const uint MaxControllers = 4;

    /// <param name="alreadyShown">How many Xbox controllers were already found with an exact
    /// Bluetooth percentage; that many XInput entries are skipped to avoid duplicates.</param>
    public static IEnumerable<ControllerStatus> Read(int alreadyShown)
    {
        for (uint slot = 0; slot < MaxControllers; slot++)
        {
            if (NativeMethods.XInputGetBatteryInformation(slot, NativeMethods.BATTERY_DEVTYPE_GAMEPAD, out var info) != 0) continue;
            DebugLog.Write($"XInput slot {slot}: type={info.BatteryType} level={info.BatteryLevel}");

            // Disconnected, wired (incl. virtual pads from DS4Windows/Steam) and unknown types have no battery to show.
            if (info.BatteryType != NativeMethods.BATTERY_TYPE_ALKALINE && info.BatteryType != NativeMethods.BATTERY_TYPE_NIMH) continue;
            if (alreadyShown > 0)
            {
                alreadyShown--;
                DebugLog.Write("  -> already shown via Bluetooth");
                continue;
            }

            (int percent, string level) = info.BatteryLevel switch
            {
                NativeMethods.BATTERY_LEVEL_EMPTY => (5, "Empty"),
                NativeMethods.BATTERY_LEVEL_LOW => (20, "Low"),
                NativeMethods.BATTERY_LEVEL_MEDIUM => (50, "Medium"),
                _ => (100, "Full"),
            };

            yield return new ControllerStatus
            {
                Key = "xinput" + slot,
                Name = "Xbox Controller",
                Percent = percent,
                ApproximateLevel = level,
                SeenUtc = DateTime.UtcNow,
            };
        }
    }
}
