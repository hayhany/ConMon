using System;

namespace ConMon.IconGenerator;

/// <summary>
/// The plain battery icon: an outlined battery (white on dark taskbars, near-black on light ones)
/// filled with the level colour; a lightning bolt while charging; a red X when no controller.
/// Shapes are defined in a 32x32 design space and supersampled.
/// </summary>
internal static class BatteryIcon
{
    private const uint Red = 0xFFFF3B30;
    private const uint DarkText = 0xFF1C1C1C, LightText = 0xFFFFFFFF;
    private const int Supersample = 4;

    // Lightning bolt outline, in design units.
    private static readonly float[] BoltX = { 17f, 9f, 14f, 11f, 19f, 14f };
    private static readonly float[] BoltY = { 7f, 17.5f, 17.5f, 25f, 14.5f, 14.5f };

    /// <param name="percent">Battery level 0..100, or negative when no controller is connected.</param>
    public static int[] Render(int size, int percent, bool charging, bool lightTaskbar)
    {
        int[] pixels = new int[size * size];
        float unitsPerPixel = 32f / size;
        uint line = lightTaskbar ? DarkText : LightText;
        bool cross = percent < 0;
        bool bolt = charging && percent >= 0;
        uint fill = percent < 0 ? 0u : ControllerIcon.ColorFor(percent);
        float fillRight = 4f + 20f * Math.Max(0, Math.Min(100, percent)) / 100f;
        if (percent >= 0 && fillRight < 6f) fillRight = 6f; // always show a sliver

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float a = 0, r = 0, g = 0, b = 0;
                for (int sy = 0; sy < Supersample; sy++)
                {
                    for (int sx = 0; sx < Supersample; sx++)
                    {
                        uint c = Sample((x + (sx + 0.5f) / Supersample) * unitsPerPixel,
                                        (y + (sy + 0.5f) / Supersample) * unitsPerPixel,
                                        line, fill, fillRight, bolt, cross);
                        float ca = (c >> 24) / 255f;
                        a += ca;
                        r += ca * ((c >> 16) & 0xFF);
                        g += ca * ((c >> 8) & 0xFF);
                        b += ca * (c & 0xFF);
                    }
                }
                if (a <= 0) continue;
                int A = (int)(a / (Supersample * Supersample) * 255f + 0.5f);
                int R = (int)(r / a + 0.5f), G = (int)(g / a + 0.5f), B = (int)(b / a + 0.5f);
                pixels[y * size + x] = (A << 24) | (R << 16) | (G << 8) | B;
            }
        }
        return pixels;
    }

    private static uint Sample(float x, float y, uint line, uint fill, float fillRight, bool bolt, bool cross)
    {
        if (bolt && InBolt(x, y)) return line;
        if (cross && (DistanceToSegment(x, y, 9.5f, 11.5f, 18.5f, 20.5f) <= 1.8f ||
                      DistanceToSegment(x, y, 18.5f, 11.5f, 9.5f, 20.5f) <= 1.8f))
            return Red;
        // body outline
        if (InRoundRect(x, y, 0, 6, 28, 26, 4) && !InRoundRect(x, y, 2, 8, 26, 24, 2)) return line;
        // terminal nub
        if (x >= 28 && InRoundRect(x, y, 25, 12, 32, 20, 1.5f)) return line;
        // charge level, with a gap around the bolt
        if (fill != 0 && x >= 4 && x <= fillRight && y >= 10 && y <= 22)
            return bolt && BoltDistance(x, y) < 2f ? 0u : fill;
        return 0;
    }

    private static bool InRoundRect(float x, float y, float l, float t, float r, float b, float radius)
    {
        if (x < l || x > r || y < t || y > b) return false;
        float dx = Math.Max(Math.Max(l + radius - x, x - (r - radius)), 0);
        float dy = Math.Max(Math.Max(t + radius - y, y - (b - radius)), 0);
        return dx * dx + dy * dy <= radius * radius;
    }

    private static bool InBolt(float x, float y)
    {
        bool inside = false;
        for (int i = 0, j = BoltX.Length - 1; i < BoltX.Length; j = i++)
        {
            if ((BoltY[i] > y) != (BoltY[j] > y) &&
                x < (BoltX[j] - BoltX[i]) * (y - BoltY[i]) / (BoltY[j] - BoltY[i]) + BoltX[i])
                inside = !inside;
        }
        return inside;
    }

    private static float BoltDistance(float x, float y)
    {
        float best = float.MaxValue;
        for (int i = 0, j = BoltX.Length - 1; i < BoltX.Length; j = i++)
            best = Math.Min(best, DistanceToSegment(x, y, BoltX[j], BoltY[j], BoltX[i], BoltY[i]));
        return best;
    }

    private static float DistanceToSegment(float x, float y, float ax, float ay, float bx, float by)
    {
        float vx = bx - ax, vy = by - ay;
        float t = ((x - ax) * vx + (y - ay) * vy) / (vx * vx + vy * vy);
        t = Math.Max(0, Math.Min(1, t));
        float dx = x - (ax + t * vx), dy = y - (ay + t * vy);
        return (float)Math.Sqrt(dx * dx + dy * dy);
    }
}
