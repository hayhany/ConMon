using System;

namespace ConMon.IconGenerator;

/// <summary>
/// Draws the tray icon: a gray game controller spanning the full width, with a battery-shaped hole
/// cut through its middle. Everything else lives inside that hole:
/// the charge level (coloured fill), a lightning bolt while charging, a red X with no controller.
/// Shapes are defined in a 32x32 design space and supersampled; the hole is snapped to whole pixels.
/// </summary>
internal static class ControllerIcon
{
    private const uint ControllerGray = 0xFF8C8C8C;  // readable on dark and light taskbars
    private const uint Red = 0xFFFF3B30;
    private const uint DarkText = 0xFF1C1C1C, LightText = 0xFFFFFFFF;
    private const int Supersample = 4;

    // Controller placement: scaled to the full icon width, centred.
    private const float PadScale = 31f / ControllerShape.Width;

    // Battery hole (design units, from the mock-up) before pixel snapping.
    private const float HoleL = 4.32f, HoleR = 27.45f, HoleT = 8.89f, HoleB = 19.32f;
    private const float NubW = 1.0f, NubT = 11.91f, NubB = 16.28f;

    // Lightning bolt outline (design centre 14,16; 18 units tall).
    private static readonly float[] BoltX = { 17f, 9f, 14f, 11f, 19f, 14f };
    private static readonly float[] BoltY = { 7f, 17.5f, 17.5f, 25f, 14.5f, 14.5f };

    /// <summary>Battery colour: green / yellow / orange / red.</summary>
    public static uint ColorFor(int percent) => percent switch
    {
        >= 60 => 0xFF34C759,
        >= 30 => 0xFFFFCC00,
        >= 15 => 0xFFFF9500,
        _ => Red,
    };

    /// <summary>Renders straight-alpha ARGB pixels (row-major, top-down).</summary>
    /// <param name="percent">Battery level 0..100, or negative when no controller is connected.</param>
    public static int[] Render(int size, int percent, bool charging, bool lightTaskbar)
    {
        var frame = new Frame(size, percent, charging && percent >= 0, lightTaskbar);
        int[] pixels = new int[size * size];
        float unitsPerPixel = 32f / size;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float a = 0, r = 0, g = 0, b = 0;
                for (int sy = 0; sy < Supersample; sy++)
                {
                    for (int sx = 0; sx < Supersample; sx++)
                    {
                        uint c = frame.Sample((x + (sx + 0.5f) / Supersample) * unitsPerPixel,
                                              (y + (sy + 0.5f) / Supersample) * unitsPerPixel);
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

    /// <summary>Layout for one render size, plus the per-sample shading.</summary>
    private sealed class Frame
    {
        private readonly bool none, charging;
        private readonly uint fill, textColor;
        private readonly float holeL, holeR, holeT, holeB, nubR, nubT, nubB;
        private readonly float fillL, fillT, fillB, fillRight;
        private readonly float centerX, centerY, boltScale, boltGap, crossArm, crossHalfWidth;

        public Frame(int size, int percent, bool charging, bool lightTaskbar)
        {
            float u = 32f / size; // design units per pixel
            none = percent < 0;
            this.charging = charging;
            fill = none ? 0u : ColorFor(percent);
            textColor = lightTaskbar ? DarkText : LightText;

            // Hole snapped to whole pixels, keeping at least 1px of controller above and below it.
            float padTop = ControllerShape.CenterY + (ControllerShape.TopAtCenter - ControllerShape.CenterY) * PadScale;
            float padBottom = ControllerShape.CenterY + (ControllerShape.BottomAtCenter - ControllerShape.CenterY) * PadScale;
            holeL = Snap(HoleL, u);
            holeR = Snap(HoleR, u);
            holeT = Math.Max(Snap(HoleT, u), (float)Math.Ceiling((padTop + u) / u) * u);
            holeB = Math.Min(Snap(HoleB, u), (float)Math.Floor((padBottom - u) / u) * u);
            nubR = holeR + Math.Max(u, Snap(NubW, u));
            nubT = Snap(NubT, u);
            nubB = Snap(NubB, u);
            if (nubB - nubT < 2 * u)
            {
                nubT = Snap((NubT + NubB) / 2, u) - u;
                nubB = nubT + 2 * u;
            }

            // Fill: flush with the hole at small sizes, 1px gap from 24px up; at least 1px wide.
            float gap = size >= 24 ? u : 0;
            fillL = holeL + gap;
            float fillR = holeR - gap;
            fillT = holeT + gap;
            fillB = holeB - gap;
            fillRight = fillL;
            if (!none)
            {
                float units = (fillR - fillL) * Math.Min(100, percent) / 100f;
                fillRight = Math.Min(fillR, fillL + Math.Max(1, (float)Math.Round(units / u)) * u);
            }

            centerX = (holeL + holeR) / 2;
            centerY = (holeT + holeB) / 2;
            float holeHeight = holeB - holeT;
            boltScale = holeHeight * 0.95f / 18f;
            boltGap = Math.Max(u * 0.75f, 0.8f);
            crossArm = holeHeight * 0.32f;
            crossHalfWidth = Math.Max(holeHeight * 0.12f, u * 0.6f);
        }

        public uint Sample(float x, float y)
        {
            bool inHole = (x >= holeL && x < holeR && y >= holeT && y < holeB) ||
                          (x >= holeR && x < nubR && y >= nubT && y < nubB);
            if (inHole)
            {
                if (none)
                {
                    bool onCross =
                        DistanceToSegment(x, y, centerX - crossArm, centerY - crossArm, centerX + crossArm, centerY + crossArm) <= crossHalfWidth ||
                        DistanceToSegment(x, y, centerX + crossArm, centerY - crossArm, centerX - crossArm, centerY + crossArm) <= crossHalfWidth;
                    return onCross ? Red : 0u;
                }
                if (charging && InBolt(x, y)) return textColor;
                if (x >= fillL && x < fillRight && y >= fillT && y < fillB)
                    return charging && BoltDistance(x, y) < boltGap ? 0u : fill; // gap around the bolt
                return 0;
            }

            float padX = (x - ControllerShape.CenterX) / PadScale + ControllerShape.CenterX;
            float padY = (y - ControllerShape.CenterY) / PadScale + ControllerShape.CenterY;
            return ControllerShape.Contains(padX, padY) ? ControllerGray : 0u;
        }

        private bool InBolt(float x, float y)
        {
            float lx = (x - centerX) / boltScale + 14, ly = (y - centerY) / boltScale + 16;
            bool inside = false;
            for (int i = 0, j = BoltX.Length - 1; i < BoltX.Length; j = i++)
            {
                if ((BoltY[i] > ly) != (BoltY[j] > ly) &&
                    lx < (BoltX[j] - BoltX[i]) * (ly - BoltY[i]) / (BoltY[j] - BoltY[i]) + BoltX[i])
                    inside = !inside;
            }
            return inside;
        }

        private float BoltDistance(float x, float y)
        {
            float lx = (x - centerX) / boltScale + 14, ly = (y - centerY) / boltScale + 16;
            float best = float.MaxValue;
            for (int i = 0, j = BoltX.Length - 1; i < BoltX.Length; j = i++)
                best = Math.Min(best, DistanceToSegment(lx, ly, BoltX[j], BoltY[j], BoltX[i], BoltY[i]));
            return best * boltScale;
        }
    }

    private static float Snap(float value, float unit) => (float)Math.Round(value / unit) * unit;

    private static float DistanceToSegment(float x, float y, float ax, float ay, float bx, float by)
    {
        float vx = bx - ax, vy = by - ay;
        float t = ((x - ax) * vx + (y - ay) * vy) / (vx * vx + vy * vy);
        t = Math.Max(0, Math.Min(1, t));
        float dx = x - (ax + t * vx), dy = y - (ay + t * vy);
        return (float)Math.Sqrt(dx * dx + dy * dy);
    }
}
