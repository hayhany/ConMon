using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using ConMon.Interop;

namespace ConMon.Devices;

/// <summary>A HID top-level collection and its basic capabilities.</summary>
internal sealed class HidDeviceInfo
{
    private const string BluetoothHidServiceUuid = "00001124-0000-1000-8000-00805f9b34fb";

    public string Path { get; init; }
    public uint DevInst { get; init; }
    public ushort VendorId { get; init; }
    public ushort ProductId { get; init; }
    public ushort UsagePage { get; init; }
    public ushort Usage { get; init; }
    public int InputReportLength { get; init; }
    public int OutputReportLength { get; init; }
    public int FeatureReportLength { get; init; }

    /// <summary>Joystick (0x04) or gamepad (0x05) on the Generic Desktop usage page.</summary>
    public bool IsGameController => UsagePage == 0x01 && (Usage == 0x04 || Usage == 0x05);

    /// <summary>Connected over classic Bluetooth HID (otherwise USB or a dongle).</summary>
    public bool IsBluetooth => Path.IndexOf(BluetoothHidServiceUuid, StringComparison.OrdinalIgnoreCase) >= 0;
}

/// <summary>Enumerates present HID devices through SetupAPI.</summary>
internal static class HidEnumerator
{
    public static IEnumerable<HidDeviceInfo> Enumerate()
    {
        NativeMethods.HidD_GetHidGuid(out Guid hidGuid);
        IntPtr set = NativeMethods.SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero,
            NativeMethods.DIGCF_PRESENT | NativeMethods.DIGCF_DEVICEINTERFACE);
        if (set == NativeMethods.INVALID_HANDLE_VALUE) yield break;

        try
        {
            for (int i = 0; ; i++)
            {
                var data = new NativeMethods.SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<NativeMethods.SP_DEVICE_INTERFACE_DATA>() };
                if (!NativeMethods.SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hidGuid, i, ref data)) break;
                if (!TryGetInterfacePath(set, ref data, out string path, out uint devInst)) continue;

                HidDeviceInfo info = TryQuery(path, devInst);
                if (info != null) yield return info;
            }
        }
        finally
        {
            NativeMethods.SetupDiDestroyDeviceInfoList(set);
        }
    }

    /// <summary>Opens a HID device for sharing with other apps; returns INVALID_HANDLE_VALUE on failure.</summary>
    public static IntPtr Open(string path, uint access, bool overlapped = false) =>
        NativeMethods.CreateFile(path, access, NativeMethods.FILE_SHARE_READ | NativeMethods.FILE_SHARE_WRITE, IntPtr.Zero,
            NativeMethods.OPEN_EXISTING, overlapped ? NativeMethods.FILE_FLAG_OVERLAPPED : 0, IntPtr.Zero);

    /// <summary>Reads a feature report (buffer[0] = report id). Returns false and the Win32 error on failure.</summary>
    public static bool TryGetFeature(string path, byte[] buffer, int length, out int error)
    {
        error = 0;
        IntPtr handle = Open(path, NativeMethods.GENERIC_READ | NativeMethods.GENERIC_WRITE);
        if (handle == NativeMethods.INVALID_HANDLE_VALUE)
        {
            error = Marshal.GetLastWin32Error();
            return false;
        }
        try
        {
            if (NativeMethods.HidD_GetFeature(handle, buffer, length)) return true;
            error = Marshal.GetLastWin32Error();
            return false;
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    private static bool TryGetInterfacePath(IntPtr set, ref NativeMethods.SP_DEVICE_INTERFACE_DATA data, out string path, out uint devInst)
    {
        path = null;
        devInst = 0;
        var info = new NativeMethods.SP_DEVINFO_DATA { cbSize = Marshal.SizeOf<NativeMethods.SP_DEVINFO_DATA>() };
        NativeMethods.SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out int required, ref info);
        if (required <= 0) return false;

        IntPtr buffer = Marshal.AllocHGlobal(required);
        try
        {
            // cbSize of SP_DEVICE_INTERFACE_DETAIL_DATA_W: DWORD + one WCHAR, padded on 64-bit.
            Marshal.WriteInt32(buffer, IntPtr.Size == 8 ? 8 : 6);
            if (!NativeMethods.SetupDiGetDeviceInterfaceDetail(set, ref data, buffer, required, out required, ref info)) return false;
            path = Marshal.PtrToStringUni(new IntPtr(buffer.ToInt64() + 4));
            devInst = info.DevInst;
            return true;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static HidDeviceInfo TryQuery(string path, uint devInst)
    {
        // A zero-access handle is enough for attributes and capabilities, and works even when
        // another app has the device open.
        IntPtr handle = Open(path, 0);
        if (handle == NativeMethods.INVALID_HANDLE_VALUE) return null;
        try
        {
            var attributes = new NativeMethods.HIDD_ATTRIBUTES { Size = Marshal.SizeOf<NativeMethods.HIDD_ATTRIBUTES>() };
            if (!NativeMethods.HidD_GetAttributes(handle, ref attributes)) return null;
            if (!NativeMethods.HidD_GetPreparsedData(handle, out IntPtr preparsed)) return null;

            NativeMethods.HIDP_CAPS caps;
            try { NativeMethods.HidP_GetCaps(preparsed, out caps); }
            finally { NativeMethods.HidD_FreePreparsedData(preparsed); }

            return new HidDeviceInfo
            {
                Path = path,
                DevInst = devInst,
                VendorId = attributes.VendorID,
                ProductId = attributes.ProductID,
                UsagePage = caps.UsagePage,
                Usage = caps.Usage,
                InputReportLength = caps.InputReportByteLength,
                OutputReportLength = caps.OutputReportByteLength,
                FeatureReportLength = caps.FeatureReportByteLength,
            };
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }
}
