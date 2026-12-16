using System;
using System.Collections.Generic;
using System.Text;
using ConMon.Devices;
using ConMon.Diagnostics;
using ConMon.Interop;

namespace ConMon.Controllers;

/// <summary>
/// DualSense, DualSense Edge and DualShock 4: battery from HID input reports (USB and Bluetooth).
/// Report layouts follow the Linux hid-playstation driver.
/// </summary>
internal static class PlayStationController
{
    private const ushort SonyVendorId = 0x054C;
    private const ushort DualSense = 0x0CE6, DualSenseEdge = 0x0DF2;
    private const ushort DualShock4V1 = 0x05C4, DualShock4V2 = 0x09CC, DualShock4Dongle = 0x0BA0;

    private const byte CalibrationReport = 0x05;          // reading it enables full reports over Bluetooth
    private const byte DualSensePairingReport = 0x09;     // contains the Bluetooth MAC (USB)
    private const byte DualShock4PairingReport = 0x12;

    private static readonly Dictionary<string, string> usbMacByPath = new();

    /// <summary>Display name for a supported controller, or null if it is not one.</summary>
    public static string GetModelName(ushort vendorId, ushort productId)
    {
        if (vendorId != SonyVendorId) return null;
        return productId switch
        {
            DualSense => "DualSense",
            DualSenseEdge => "DualSense Edge",
            DualShock4V1 or DualShock4V2 or DualShock4Dongle => "DualShock 4",
            _ => null,
        };
    }

    private static bool IsDualSense(ushort productId) => productId is DualSense or DualSenseEdge;

    /// <summary>
    /// The controller's Bluetooth MAC (hex, uppercase), so one controller connected over USB and
    /// Bluetooth at the same time is recognised as the same device. Null if unknown.
    /// </summary>
    public static string GetMacAddress(HidDeviceInfo device, string parentInstanceId) =>
        device.IsBluetooth ? MacFromBluetoothInstanceId(parentInstanceId) : MacFromUsbPairingReport(device);

    /// <summary>Reads one input report and returns the battery state, or null if none could be read.</summary>
    /// <param name="enableFullReports">Over Bluetooth, switch the controller to full reports if needed.</param>
    public static ControllerStatus ReadBattery(HidDeviceInfo device, bool enableFullReports)
    {
        IntPtr handle = HidEnumerator.Open(device.Path, NativeMethods.GENERIC_READ | NativeMethods.GENERIC_WRITE, overlapped: true);
        if (handle == NativeMethods.INVALID_HANDLE_VALUE)
            handle = HidEnumerator.Open(device.Path, NativeMethods.GENERIC_READ, overlapped: true);
        if (handle == NativeMethods.INVALID_HANDLE_VALUE)
        {
            DebugLog.Write($"  -> cannot open for reading (error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()}); " +
                           "another app may hold it exclusively");
            return null;
        }

        using var reader = new HidReader(handle, device.InputReportLength);
        ControllerStatus status = TryRead(reader, device, 200);
        if (status == null && device.IsBluetooth && enableFullReports)
        {
            // Over Bluetooth the controller starts in a basic mode without battery data. Reading the
            // calibration feature report switches it to full reports (as Steam, SDL and Linux do).
            DebugLog.Write("  -> requesting full report mode");
            byte[] feature = new byte[Math.Max(device.FeatureReportLength, 64)];
            feature[0] = CalibrationReport;
            if (!HidEnumerator.TryGetFeature(device.Path, feature, feature.Length, out int error))
                DebugLog.Write($"  -> feature request failed ({error})");
            status = TryRead(reader, device, 400);
        }
        return status;
    }

    private static ControllerStatus TryRead(HidReader reader, HidDeviceInfo device, int timeoutMs)
    {
        for (int i = 0; i < 8; i++)
        {
            int n = reader.Read(timeoutMs);
            if (n <= 0)
            {
                DebugLog.Write(n == 0 ? "  -> read timed out" : "  -> read failed");
                return null;
            }

            ControllerStatus status = IsDualSense(device.ProductId)
                ? ParseDualSense(reader.Buffer, n, device.IsBluetooth)
                : ParseDualShock4(reader.Buffer, n, device.IsBluetooth);
            if (status != null) return status;
            DebugLog.Write($"  -> report 0x{reader.Buffer[0]:X2} ({n} bytes) has no battery data");
        }
        return null;
    }

    private static ControllerStatus ParseDualSense(byte[] report, int length, bool bluetooth)
    {
        int offset;
        if (!bluetooth && report[0] == 0x01 && length >= 64) offset = 53;      // USB report 0x01
        else if (bluetooth && report[0] == 0x31 && length >= 78) offset = 54;  // BT full report 0x31
        else return null;

        int level = report[offset] & 0x0F;      // 0..10
        int state = report[offset] >> 4;        // 0 discharging, 1 charging, 2 full
        var status = new ControllerStatus { Percent = Math.Min(level * 10 + 5, 100) };
        if (state == 0x1) status.Charging = true;
        else if (state == 0x2) { status.Charging = true; status.Full = true; status.Percent = 100; }
        return status;
    }

    private static ControllerStatus ParseDualShock4(byte[] report, int length, bool bluetooth)
    {
        int offset;
        if (!bluetooth && report[0] == 0x01 && length >= 64) offset = 30;      // USB report 0x01
        else if (bluetooth && report[0] == 0x11 && length >= 78) offset = 32;  // BT full report 0x11
        else return null;

        int level = report[offset] & 0x0F;
        bool cable = (report[offset] & 0x10) != 0;
        var status = new ControllerStatus();
        if (cable)
        {
            status.Charging = true;
            if (level < 10) status.Percent = level * 10 + 5;
            else { status.Percent = 100; status.Full = level >= 11; }
        }
        else
        {
            status.Percent = level < 10 ? level * 10 + 5 : 100;
        }
        return status;
    }

    // ---- lightbar ------------------------------------------------------------------------------

    private const byte DualSenseUsbOutput = 0x02, DualSenseBtOutput = 0x31;
    private const byte DualShock4UsbOutput = 0x05, DualShock4BtOutput = 0x11;
    private const int BluetoothOutputLength = 78;   // both models; ends with a CRC32

    /// <summary>Size of a buffer that can hold any lightbar report for this device.</summary>
    public static int LightbarBufferLength(HidDeviceInfo device) =>
        Math.Max(Math.Max(device.OutputReportLength, BluetoothOutputLength), 64);

    /// <summary>
    /// Fills <paramref name="report"/> with an output report that sets only the lightbar colour
    /// (rumble and other outputs are flagged as unchanged). Returns the report's protocol length.
    /// </summary>
    /// <param name="releaseLightbar">DualSense: end the startup light animation so the colour can take over.</param>
    /// <param name="sequence">DualSense over Bluetooth: a 4-bit counter, incremented per report.</param>
    public static int BuildLightbarReport(HidDeviceInfo device, byte[] report, byte red, byte green, byte blue,
        bool releaseLightbar, int sequence)
    {
        Array.Clear(report, 0, report.Length);
        bool bluetooth = device.IsBluetooth;

        if (IsDualSense(device.ProductId))
        {
            int common;  // start of dualsense_output_report_common
            if (bluetooth)
            {
                report[0] = DualSenseBtOutput;
                report[1] = (byte)((sequence & 0x0F) << 4);
                report[2] = 0x10;                       // DS_OUTPUT_TAG
                common = 3;
            }
            else
            {
                report[0] = DualSenseUsbOutput;
                common = 1;
            }
            report[common + 1] = 0x04;                  // valid_flag1: LIGHTBAR_CONTROL_ENABLE
            if (releaseLightbar)
            {
                report[common + 38] = 0x02;             // valid_flag2: LIGHTBAR_SETUP_CONTROL_ENABLE
                report[common + 41] = 0x02;             // lightbar_setup: LIGHT_OUT (fade out the startup pulse)
            }
            report[common + 44] = red;
            report[common + 45] = green;
            report[common + 46] = blue;
            if (!bluetooth) return Math.Max(common + 47, device.OutputReportLength);
        }
        else
        {
            int common;  // start of ds4_output_report_common
            if (bluetooth)
            {
                report[0] = DualShock4BtOutput;
                report[1] = 0xC0;                       // hw_control: HID | CRC32
                common = 3;
            }
            else
            {
                report[0] = DualShock4UsbOutput;
                common = 1;
            }
            report[common] = 0x02;                      // valid_flag0: LED
            report[common + 5] = red;
            report[common + 6] = green;
            report[common + 7] = blue;
            if (!bluetooth) return Math.Max(32, device.OutputReportLength);
        }

        // Bluetooth output reports end with a CRC32 of 0xA2 (HID output header) + the report.
        uint crc = Crc32(0xFFFFFFFF, 0xA2);
        for (int i = 0; i < BluetoothOutputLength - 4; i++) crc = Crc32(crc, report[i]);
        crc = ~crc;
        report[74] = (byte)crc;
        report[75] = (byte)(crc >> 8);
        report[76] = (byte)(crc >> 16);
        report[77] = (byte)(crc >> 24);
        return BluetoothOutputLength;
    }

    private static uint Crc32(uint crc, byte value)
    {
        crc ^= value;
        for (int bit = 0; bit < 8; bit++)
            crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
        return crc;
    }

    // e.g. "BTHENUM\{00001124-...}_VID&0002054C_PID&0CE6\7&6A05F28&0&48188D8B1937_C00000000"
    private static string MacFromBluetoothInstanceId(string instanceId)
    {
        int underscore = instanceId.LastIndexOf('_');
        if (underscore < 12) return null;
        string mac = instanceId.Substring(underscore - 12, 12);
        foreach (char c in mac)
            if (!Uri.IsHexDigit(c)) return null;
        return mac.ToUpperInvariant();
    }

    // The pairing-info feature report holds the MAC little-endian at bytes 1..6.
    private static string MacFromUsbPairingReport(HidDeviceInfo device)
    {
        if (usbMacByPath.TryGetValue(device.Path, out string cached)) return cached;

        bool dualSense = IsDualSense(device.ProductId);
        byte[] buffer = new byte[64];
        buffer[0] = dualSense ? DualSensePairingReport : DualShock4PairingReport;
        if (!HidEnumerator.TryGetFeature(device.Path, buffer, dualSense ? 20 : 16, out _) &&
            !HidEnumerator.TryGetFeature(device.Path, buffer, buffer.Length, out int error))
        {
            DebugLog.Write($"  -> pairing info unavailable ({error})");
            return null;
        }

        var sb = new StringBuilder(12);
        for (int i = 6; i >= 1; i--) sb.Append(buffer[i].ToString("X2"));
        string mac = sb.ToString();
        if (mac == "000000000000") return null;
        usbMacByPath[device.Path] = mac;
        return mac;
    }
}
