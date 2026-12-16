using System;
using System.Collections.Generic;
using ConMon.Devices;
using ConMon.Diagnostics;

namespace ConMon.Controllers;

/// <summary>
/// Finds connected controllers and their battery levels. Sources, in order:
/// <list type="bullet">
/// <item>PlayStation controllers (USB + Bluetooth): parsed from HID input reports.</item>
/// <item>Other Bluetooth gamepads: the battery level Windows tracks for the device.</item>
/// <item>Xbox controllers on the wireless adapter: XInput (approximate levels).</item>
/// </list>
/// Not thread-safe: use one instance from one thread.
/// </summary>
internal sealed class ControllerScanner
{
    private const ushort MicrosoftVendorId = 0x045E;
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromMinutes(10);

    // Last good PlayStation reading per controller, used when a report can't be read this time.
    private readonly Dictionary<string, ControllerStatus> lastReadings = new();

    /// <summary>Allow switching PlayStation controllers on Bluetooth to full reports (see README).</summary>
    public volatile bool EnablePlayStationFullReports = true;

    public List<ControllerStatus> Scan()
    {
        var found = new List<ControllerStatus>();
        int xboxOverBluetooth = 0;

        try { ScanHid(found, ref xboxOverBluetooth); }
        catch (Exception ex) { DebugLog.Write($"HID scan failed: {ex.Message}"); }

        try { found.AddRange(XInputBattery.Read(xboxOverBluetooth)); }
        catch (Exception ex) { DebugLog.Write($"XInput failed: {ex.Message}"); }

        NumberDuplicateNames(found);
        return found;
    }

    private void ScanHid(List<ControllerStatus> found, ref int xboxOverBluetooth)
    {
        // A controller can expose several HID collections; handle each physical device once.
        var handledParents = new HashSet<uint>();

        foreach (HidDeviceInfo device in HidEnumerator.Enumerate())
        {
            if (!device.IsGameController) continue;
            DebugLog.Write($"Gamepad HID VID={device.VendorId:X4} PID={device.ProductId:X4} " +
                           $"in={device.InputReportLength} feat={device.FeatureReportLength}  {device.Path}");
            try
            {
                if (IsVirtual(device.DevInst))
                {
                    DebugLog.Write("  -> virtual device, skipped");
                    continue;
                }
                if (!DeviceNode.TryGetParent(device.DevInst, out uint parent)) parent = device.DevInst;
                if (!handledParents.Add(parent))
                {
                    DebugLog.Write("  -> same device already handled");
                    continue;
                }

                string modelName = PlayStationController.GetModelName(device.VendorId, device.ProductId);
                if (modelName != null)
                    AddPlayStation(found, device, modelName, DeviceNode.GetInstanceId(parent));
                else if (AddBluetoothGamepad(found, device) && device.VendorId == MicrosoftVendorId)
                    xboxOverBluetooth++;
            }
            catch (Exception ex)
            {
                DebugLog.Write($"  error: {ex.Message}");
            }
        }
    }

    private void AddPlayStation(List<ControllerStatus> found, HidDeviceInfo device, string modelName, string parentInstanceId)
    {
        // Plugged in by USB while still paired over Bluetooth, the controller shows up twice.
        // Identify it by its Bluetooth MAC so both links merge into one entry (USB preferred).
        string mac = PlayStationController.GetMacAddress(device, parentInstanceId);
        string key = mac != null ? "sony:" + mac : parentInstanceId;
        bool usb = !device.IsBluetooth;
        DebugLog.Write($"  -> identity {key} via {(usb ? "USB" : "Bluetooth")}");

        int existing = found.FindIndex(c => c.Key == key);
        if (existing >= 0 && !(usb && !found[existing].ViaUsb))
        {
            DebugLog.Write($"  -> same controller already read over {(found[existing].ViaUsb ? "USB" : "Bluetooth")}, skipped");
            return;
        }

        ControllerStatus status = PlayStationController.ReadBattery(device, EnablePlayStationFullReports);
        if (status == null && existing >= 0) return; // keep the Bluetooth reading we already have
        if (existing >= 0)
        {
            found.RemoveAt(existing);
            DebugLog.Write("  -> replaces the Bluetooth reading");
        }

        if (status != null)
        {
            status.Key = key;
            status.Name = modelName;
            status.ViaUsb = usb;
            status.SeenUtc = DateTime.UtcNow;
            lastReadings[key] = status.Clone();
        }
        else if (lastReadings.TryGetValue(key, out ControllerStatus last) && DateTime.UtcNow - last.SeenUtc < CacheLifetime)
        {
            status = last.Clone();
            DebugLog.Write("  -> no fresh report, using the last reading");
        }

        if (status != null)
        {
            found.Add(status);
            DebugLog.Write($"  -> {status.Describe()}");
        }
    }

    private static bool AddBluetoothGamepad(List<ControllerStatus> found, HidDeviceInfo device)
    {
        if (!BluetoothBattery.TryFind(device.DevInst, out int percent, out string name, out uint batteryNode))
        {
            DebugLog.Write("  -> no battery info (if this is an Xbox controller, XInput may cover it)");
            return false;
        }

        var status = new ControllerStatus
        {
            Key = DeviceNode.GetInstanceId(batteryNode),
            Name = string.IsNullOrEmpty(name) ? "Controller" : name,
            Percent = percent,
            SeenUtc = DateTime.UtcNow,
        };
        found.Add(status);
        DebugLog.Write($"  -> {status.Describe()}");
        return true;
    }

    /// <summary>Virtual pads (ViGEm / DS4Windows, Windows' synthetic gamepad) mirror real ones; skip them.</summary>
    private static bool IsVirtual(uint devInst)
    {
        foreach (uint node in DeviceNode.SelfAndAncestors(devInst, 5))
        {
            if (DeviceNode.GetInstanceId(node).StartsWith(@"SWD\SYNTHETICGAMEPAD", StringComparison.OrdinalIgnoreCase)) return true;
            string hardwareIds = DeviceNode.GetString(node, DeviceNode.HardwareIds);
            if (hardwareIds != null &&
                (hardwareIds.IndexOf("ViGEm", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 hardwareIds.IndexOf("Nefarius", StringComparison.OrdinalIgnoreCase) >= 0))
                return true;
        }
        return false;
    }

    // "DualSense", "DualSense" -> "DualSense", "DualSense #2"
    private static void NumberDuplicateNames(List<ControllerStatus> controllers)
    {
        var counts = new Dictionary<string, int>();
        foreach (ControllerStatus c in controllers)
        {
            counts.TryGetValue(c.Name, out int n);
            counts[c.Name] = ++n;
            if (n > 1) c.Name = $"{c.Name} #{n}";
        }
    }
}
