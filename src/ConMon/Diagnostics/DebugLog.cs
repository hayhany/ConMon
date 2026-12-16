using System.Text;

namespace ConMon.Diagnostics;

/// <summary>
/// Collects diagnostic lines while scanning. Only active in <c>--dump</c> mode, so the tray app
/// never allocates log strings.
/// </summary>
internal static class DebugLog
{
    private static StringBuilder buffer;

    public static bool Enabled => buffer != null;

    public static void Start() => buffer = new StringBuilder();

    public static string Text => buffer?.ToString() ?? "";

    public static void Write(string message) => buffer?.AppendLine(message);
}
