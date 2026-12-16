using ConMon.Devices;

namespace ConMon.Controllers;

/// <summary>
/// Battery level that Windows itself tracks for Bluetooth devices (e.g. Xbox controllers over
/// Bluetooth LE). It lives on an ancestor of the HID device node.
/// </summary>
internal static class BluetoothBattery
{
    private const int MaxAncestors = 4;

    public static bool TryFind(uint hidDevInst, out int percent, out string name, out uint batteryNode)
    {
        foreach (uint node in DeviceNode.SelfAndAncestors(hidDevInst, MaxAncestors))
        {
            int value = DeviceNode.GetByte(node, DeviceNode.BluetoothBattery);
            if (value < 0) continue;

            percent = value > 100 ? 100 : value;
            name = DeviceNode.GetString(node, DeviceNode.Name);
            batteryNode = node;
            return true;
        }

        percent = -1;
        name = null;
        batteryNode = hidDevInst;
        return false;
    }
}
