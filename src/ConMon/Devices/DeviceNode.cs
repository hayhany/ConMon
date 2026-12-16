using System.Collections.Generic;
using System.Text;
using ConMon.Interop;

namespace ConMon.Devices;

/// <summary>Helpers for the PnP device tree (cfgmgr32): parents, instance ids and properties.</summary>
internal static class DeviceNode
{
    /// <summary>Battery percentage Windows tracks for Bluetooth devices (DEVPKEY_Bluetooth_Battery).</summary>
    public static readonly NativeMethods.DEVPROPKEY BluetoothBattery = new("104EA319-6EE2-4701-BD47-8DDBF425BBE5", 2);

    /// <summary>DEVPKEY_NAME: the device's display name.</summary>
    public static readonly NativeMethods.DEVPROPKEY Name = new("b725f130-47ef-101a-a5f1-02608c9eebac", 10);

    /// <summary>DEVPKEY_Device_HardwareIds.</summary>
    public static readonly NativeMethods.DEVPROPKEY HardwareIds = new("a45c254e-df1c-4efd-8020-67d146a850e0", 3);

    public static bool TryGetParent(uint devInst, out uint parent) =>
        NativeMethods.CM_Get_Parent(out parent, devInst, 0) == NativeMethods.CR_SUCCESS;

    /// <summary>The node itself followed by up to <paramref name="maxAncestors"/> ancestors.</summary>
    public static IEnumerable<uint> SelfAndAncestors(uint devInst, int maxAncestors)
    {
        uint current = devInst;
        yield return current;
        for (int i = 0; i < maxAncestors && TryGetParent(current, out uint parent); i++)
        {
            current = parent;
            yield return current;
        }
    }

    public static string GetInstanceId(uint devInst)
    {
        var sb = new StringBuilder(512);
        return NativeMethods.CM_Get_Device_ID(devInst, sb, sb.Capacity, 0) == NativeMethods.CR_SUCCESS
            ? sb.ToString()
            : "devnode:" + devInst;
    }

    /// <summary>A string (or string list, joined by NULs) property, or null if the node lacks it.</summary>
    public static string GetString(uint devInst, NativeMethods.DEVPROPKEY key)
    {
        byte[] buffer = new byte[1024];
        int size = buffer.Length;
        if (NativeMethods.CM_Get_DevNode_PropertyW(devInst, ref key, out _, buffer, ref size, 0) != NativeMethods.CR_SUCCESS)
            return null;
        return Encoding.Unicode.GetString(buffer, 0, size).TrimEnd('\0');
    }

    /// <summary>A single-byte property, or -1 if the node lacks it.</summary>
    public static int GetByte(uint devInst, NativeMethods.DEVPROPKEY key)
    {
        byte[] buffer = new byte[8];
        int size = buffer.Length;
        if (NativeMethods.CM_Get_DevNode_PropertyW(devInst, ref key, out _, buffer, ref size, 0) != NativeMethods.CR_SUCCESS || size < 1)
            return -1;
        return buffer[0];
    }
}
