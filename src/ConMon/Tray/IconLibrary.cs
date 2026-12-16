using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using ConMon.Interop;

namespace ConMon.Tray;

/// <summary>
/// The tray icons from src/ConMon/Icons, embedded in the exe at build time.
/// <list type="bullet">
/// <item><c>battery-000.ico</c> … <c>battery-100.ico</c>: level in 10% steps</item>
/// <item><c>charging-000.ico</c> … <c>charging-100.ico</c>: the same while charging</item>
/// <item><c>none.ico</c>: no controller connected</item>
/// <item><c>Light/*.ico</c>: optional overrides used on a light taskbar</item>
/// </list>
/// Each .ico holds several sizes; the one matching the tray icon size is used.
/// </summary>
internal static class IconLibrary
{
    private const string ResourcePrefix = "Icons/";
    private const string LightFolder = "Light/";

    // Lower-cased file name (e.g. "light/charging-050.ico") -> manifest resource name.
    private static readonly Dictionary<string, string> resources = IndexResources();

    /// <summary>Icon file name (without extension) for a battery state.</summary>
    /// <param name="percent">0..100, or negative when no controller is connected.</param>
    public static string NameFor(int percent, bool charging)
    {
        if (percent < 0) return "none";
        int level = Math.Min(100, percent) / 10 * 10; // round down: never show more than there is
        return $"{(charging ? "charging" : "battery")}-{level:000}";
    }

    /// <summary>Loads an icon at the given pixel size. The caller owns (must DestroyIcon) the result.</summary>
    public static IntPtr Load(string name, bool lightTaskbar, int size)
    {
        string resource = null;
        if (lightTaskbar) resources.TryGetValue((LightFolder + name + ".ico").ToLowerInvariant(), out resource);
        if (resource == null) resources.TryGetValue((name + ".ico").ToLowerInvariant(), out resource);

        IntPtr icon = resource != null ? FromIco(ReadResource(resource), size) : IntPtr.Zero;
        // Missing or unreadable file: fall back to the standard application icon rather than nothing.
        return icon != IntPtr.Zero ? icon : NativeMethods.CopyIcon(NativeMethods.LoadIcon(IntPtr.Zero, NativeMethods.IDI_APPLICATION));
    }

    private static Dictionary<string, string> IndexResources()
    {
        var index = new Dictionary<string, string>();
        foreach (string name in Assembly.GetExecutingAssembly().GetManifestResourceNames())
        {
            string normalized = name.Replace('\\', '/');
            if (normalized.StartsWith(ResourcePrefix, StringComparison.OrdinalIgnoreCase))
                index[normalized.Substring(ResourcePrefix.Length).ToLowerInvariant()] = name;
        }
        return index;
    }

    private static byte[] ReadResource(string name)
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>Picks the best frame of an .ico file (exact size, else the next larger) and creates an HICON.</summary>
    private static IntPtr FromIco(byte[] ico, int size)
    {
        if (ico.Length < 6 || BitConverter.ToUInt16(ico, 2) != 1) return IntPtr.Zero; // not an icon
        int count = BitConverter.ToUInt16(ico, 4);

        int best = -1, bestSize = 0, bestBpp = 0;
        for (int i = 0; i < count; i++)
        {
            int entry = 6 + 16 * i;
            if (entry + 16 > ico.Length) break;
            int frameSize = ico[entry] == 0 ? 256 : ico[entry];
            int bpp = BitConverter.ToUInt16(ico, entry + 6);
            if (best < 0 || IsBetter(frameSize, bpp, bestSize, bestBpp, size))
            {
                best = i;
                bestSize = frameSize;
                bestBpp = bpp;
            }
        }
        if (best < 0) return IntPtr.Zero;

        int length = BitConverter.ToInt32(ico, 6 + 16 * best + 8);
        int offset = BitConverter.ToInt32(ico, 6 + 16 * best + 12);
        if (offset < 0 || length <= 0 || offset + length > ico.Length) return IntPtr.Zero;

        byte[] frame = new byte[length];
        Buffer.BlockCopy(ico, offset, frame, 0, length);
        return NativeMethods.CreateIconFromResourceEx(frame, (uint)length, true, NativeMethods.ICON_RESOURCE_VERSION, size, size, 0);
    }

    // Exact size beats everything; otherwise the smallest frame larger than wanted (scaled down
    // looks better than scaled up), otherwise the largest available. Ties go to more colours.
    private static bool IsBetter(int candidate, int candidateBpp, int current, int currentBpp, int wanted)
    {
        int Rank(int s) => s == wanted ? 0 : s > wanted ? 1 : 2;
        int rc = Rank(candidate), rb = Rank(current);
        if (rc != rb) return rc < rb;
        if (candidate != current) return rc == 1 ? candidate < current : candidate > current;
        return candidateBpp > currentBpp;
    }
}
