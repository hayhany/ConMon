using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using ConMon.Devices;
using ConMon.Diagnostics;

namespace ConMon.Controllers;

/// <summary>
/// "Rainbow road" mode: smoothly cycles the lightbar of every connected PlayStation controller
/// through the colour wheel, on a background thread that only runs while the mode is on.
/// Start, Stop and DevicesChanged are called from the UI thread.
/// </summary>
internal sealed class RainbowLightbar
{
    private const int FrameMs = 33;             // ~30 colour updates per second
    private const int CycleMs = 4_000;        // one full trip around the colour wheel
    private const int WriteTimeoutMs = 100;
    private const int MaxFailures = 15;         // consecutive failed writes before giving up on a device
    private static readonly (byte R, byte G, byte B) RestoreColour = (0, 0, 255); // the controllers' default blue

    private Thread thread;
    private volatile bool running;
    private volatile bool devicesChanged;

    public bool IsRunning => running;

    public void Start()
    {
        if (running) return;
        running = true;
        devicesChanged = true;
        thread = new Thread(Loop, maxStackSize: 256 * 1024) { IsBackground = true, Name = "Rainbow" };
        thread.Start();
    }

    /// <summary>Stops the animation and puts the lightbars back to blue.</summary>
    public void Stop()
    {
        if (!running) return;
        running = false;
        thread.Join(2_000);
        thread = null;
    }

    /// <summary>Controllers may have been connected or removed: look for them again.</summary>
    public void DevicesChanged() => devicesChanged = true;

    private sealed class Target : IDisposable
    {
        public HidDeviceInfo Device;
        public HidWriter Writer;
        public byte[] Buffer;
        public bool Released;           // DualSense startup animation ended
        public bool UseControlChannel;  // WriteFile refused: use HidD_SetOutputReport
        public int Sequence, Failures;

        public void Dispose() => Writer.Dispose();
    }

    private void Loop()
    {
        var targets = new Dictionary<string, Target>(StringComparer.OrdinalIgnoreCase);
        var clock = Stopwatch.StartNew();
        try
        {
            while (running)
            {
                if (devicesChanged)
                {
                    devicesChanged = false;
                    try { SyncTargets(targets); }
                    catch (Exception ex) { DebugLog.Write($"Rainbow: device scan failed: {ex.Message}"); }
                }

                double hue = clock.ElapsedMilliseconds % CycleMs / (double)CycleMs;
                (byte r, byte g, byte b) = HueToRgb(hue);
                SendAll(targets, r, g, b);
                Thread.Sleep(FrameMs);
            }
        }
        finally
        {
            SendAll(targets, RestoreColour.R, RestoreColour.G, RestoreColour.B);
            foreach (Target t in targets.Values) t.Dispose();
        }
    }

    private static void SyncTargets(Dictionary<string, Target> targets)
    {
        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (HidDeviceInfo device in HidEnumerator.Enumerate())
        {
            if (!device.IsGameController || PlayStationController.GetModelName(device.VendorId, device.ProductId) == null) continue;
            if (ControllerScanner.IsVirtual(device.DevInst)) continue;
            present.Add(device.Path);
            if (targets.ContainsKey(device.Path)) continue;

            int length = PlayStationController.LightbarBufferLength(device);
            HidWriter writer = HidWriter.Open(device.Path, length);
            if (writer == null)
            {
                DebugLog.Write($"Rainbow: cannot open {device.Path} for writing");
                continue;
            }
            targets[device.Path] = new Target { Device = device, Writer = writer, Buffer = new byte[length] };
        }

        var gone = new List<string>();
        foreach (string path in targets.Keys)
            if (!present.Contains(path)) gone.Add(path);
        foreach (string path in gone)
        {
            targets[path].Dispose();
            targets.Remove(path);
        }
    }

    private static void SendAll(Dictionary<string, Target> targets, byte r, byte g, byte b)
    {
        List<string> failed = null;
        foreach (KeyValuePair<string, Target> pair in targets)
        {
            Target t = pair.Value;
            if (Send(t, r, g, b))
            {
                t.Failures = 0;
                continue;
            }
            if (++t.Failures >= MaxFailures) (failed ??= new List<string>()).Add(pair.Key);
        }

        // Dropped until the next device change; usually the controller was just switched off.
        if (failed == null) return;
        foreach (string path in failed)
        {
            DebugLog.Write($"Rainbow: giving up on {path}");
            targets[path].Dispose();
            targets.Remove(path);
        }
    }

    private static bool Send(Target t, byte r, byte g, byte b)
    {
        int length = PlayStationController.BuildLightbarReport(t.Device, t.Buffer, r, g, b, !t.Released, t.Sequence);
        t.Sequence = (t.Sequence + 1) & 0x0F;

        bool ok;
        if (!t.UseControlChannel)
        {
            // WriteFile needs the full declared output length; the extra bytes stay zero.
            ok = t.Writer.Write(t.Buffer, Math.Max(length, t.Device.OutputReportLength), WriteTimeoutMs);
            if (!ok && t.Writer.SetOutputReport(t.Buffer, length))
            {
                t.UseControlChannel = true;
                ok = true;
            }
        }
        else
        {
            ok = t.Writer.SetOutputReport(t.Buffer, length);
        }
        if (ok) t.Released = true;
        return ok;
    }

    /// <summary>Fully saturated, full brightness colour for a hue in [0, 1).</summary>
    private static (byte R, byte G, byte B) HueToRgb(double hue)
    {
        double h = hue * 6;
        int sector = (int)h % 6;
        double f = h - Math.Floor(h);
        byte up = (byte)Math.Round(255 * f), down = (byte)Math.Round(255 * (1 - f));
        return sector switch
        {
            0 => (255, up, 0),
            1 => (down, 255, 0),
            2 => (0, 255, up),
            3 => (0, down, 255),
            4 => (up, 0, 255),
            _ => (255, 0, down),
        };
    }
}
