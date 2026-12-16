using System;
using System.IO;
using System.Linq;

namespace ConMon.IconGenerator;

/// <summary>
/// Draws every tray icon state into src/ConMon/Icons, plus the app icon in src/ConMon/Resources.
/// Replaces all existing icons there, including manual edits.
/// <code>
/// dotnet run --project tools/IconGenerator [-- [--style battery|controller] [path\to\src\ConMon]]
/// </code>
/// Styles: <c>battery</c> (default) is the plain outlined battery; <c>controller</c> is the gray
/// controller with the battery cut into it.
/// </summary>
internal static class Program
{
    private delegate int[] Renderer(int size, int percent, bool charging, bool lightTaskbar);

    // Tray icon sizes: 100%, 125%, 150%, 200%, 250% and 300% display scaling.
    private static readonly int[] TraySizes = { 16, 20, 24, 32, 40, 48 };
    private static readonly int[] AppIconSizes = { 16, 24, 32, 48 };

    private static int Main(string[] args)
    {
        string style = "battery", appDir = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--style" && i + 1 < args.Length) style = args[++i].ToLowerInvariant();
            else appDir = Path.GetFullPath(args[i]);
        }

        Renderer render = style switch
        {
            "battery" => BatteryIcon.Render,
            "controller" => ControllerIcon.Render,
            _ => null,
        };
        if (render == null)
        {
            Console.Error.WriteLine($"Unknown style '{style}'. Use battery or controller.");
            return 1;
        }

        appDir ??= FindAppProject();
        if (appDir == null || !File.Exists(Path.Combine(appDir, "ConMon.csproj")))
        {
            Console.Error.WriteLine("Could not find src/ConMon. Pass its path as an argument.");
            return 1;
        }

        string icons = Path.Combine(appDir, "Icons");
        string light = Path.Combine(icons, "Light");

        // Start clean, so no icon from another style is left behind (e.g. a stale Light/ override).
        if (Directory.Exists(icons))
            foreach (string old in Directory.GetFiles(icons, "*.ico", SearchOption.AllDirectories)) File.Delete(old);

        int count = 0;
        void Generate(string name, int percent, bool charging)
        {
            IcoWriter.Write(Path.Combine(icons, name + ".ico"), TraySizes, s => render(s, percent, charging, false));
            count++;
            // A light-taskbar version only where the style actually draws something different.
            if (TraySizes.Any(s => !render(s, percent, charging, false).SequenceEqual(render(s, percent, charging, true))))
            {
                IcoWriter.Write(Path.Combine(light, name + ".ico"), TraySizes, s => render(s, percent, charging, true));
                count++;
            }
        }

        for (int level = 0; level <= 100; level += 10)
        {
            Generate($"battery-{level:000}", level, charging: false);
            Generate($"charging-{level:000}", level, charging: true);
        }
        Generate("none", -1, charging: false);

        IcoWriter.Write(Path.Combine(appDir, "Resources", "ConMon.ico"), AppIconSizes, s => render(s, 100, false, true));
        count++;

        Console.WriteLine($"Wrote {count} '{style}' icons under {appDir}");
        return 0;
    }

    // Walk up from the current directory looking for src/ConMon/ConMon.csproj.
    private static string FindAppProject()
    {
        for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory()); dir != null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "src", "ConMon");
            if (File.Exists(Path.Combine(candidate, "ConMon.csproj"))) return candidate;
        }
        return null;
    }
}
