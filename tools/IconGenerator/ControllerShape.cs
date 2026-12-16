using System.Collections.Generic;

namespace ConMon.IconGenerator;

/// <summary>
/// The game controller silhouette: a traced outline smoothed with a Catmull-Rom spline.
/// Coordinates are "pad units": x 1.5..30.5, y 6.5..25.5, centred on (16, 16).
/// </summary>
internal static class ControllerShape
{
    public const float CenterX = 16f, CenterY = 16f;
    public const float Width = 29f;

    /// <summary>Where the top dip and the bottom arch cross the vertical centre line.</summary>
    public const float TopAtCenter = 7.75f, BottomAtCenter = 20f;

    // Right half of the outline on a 512px grid (clockwise from the top centre); mirrored for the left half.
    private static readonly float[] RightHalf =
    {
        256,124, 290,120, 320,112, 350,106, 372,104, 395,108, 418,120, 437,140, 452,165, 463,195,
        472,230, 480,270, 486,310, 488,345, 484,372, 474,392, 458,404, 438,408, 414,402, 390,388,
        364,368, 338,346, 312,330, 284,322, 256,320,
    };

    private const int SplineSteps = 8;
    private static readonly float[] xs, ys;

    static ControllerShape()
    {
        var px = new List<float>();
        var py = new List<float>();
        int n = RightHalf.Length / 2;
        for (int i = 0; i < n; i++)
        {
            px.Add(RightHalf[2 * i] / 16f);
            py.Add(RightHalf[2 * i + 1] / 16f);
        }
        for (int i = n - 2; i >= 1; i--)
        {
            px.Add((512 - RightHalf[2 * i]) / 16f);
            py.Add(RightHalf[2 * i + 1] / 16f);
        }

        // Closed Catmull-Rom spline through the traced points, so the outline has no facets.
        int m = px.Count;
        xs = new float[m * SplineSteps];
        ys = new float[m * SplineSteps];
        for (int i = 0; i < m; i++)
        {
            float x0 = px[(i - 1 + m) % m], y0 = py[(i - 1 + m) % m];
            float x1 = px[i], y1 = py[i];
            float x2 = px[(i + 1) % m], y2 = py[(i + 1) % m];
            float x3 = px[(i + 2) % m], y3 = py[(i + 2) % m];
            for (int s = 0; s < SplineSteps; s++)
            {
                float t = s / (float)SplineSteps, t2 = t * t, t3 = t2 * t;
                xs[i * SplineSteps + s] = 0.5f * (2 * x1 + (x2 - x0) * t + (2 * x0 - 5 * x1 + 4 * x2 - x3) * t2 + (3 * x1 - x0 - 3 * x2 + x3) * t3);
                ys[i * SplineSteps + s] = 0.5f * (2 * y1 + (y2 - y0) * t + (2 * y0 - 5 * y1 + 4 * y2 - y3) * t2 + (3 * y1 - y0 - 3 * y2 + y3) * t3);
            }
        }
    }

    /// <summary>Point-in-polygon test in pad units.</summary>
    public static bool Contains(float x, float y)
    {
        bool inside = false;
        for (int i = 0, j = xs.Length - 1; i < xs.Length; j = i++)
        {
            if ((ys[i] > y) != (ys[j] > y) && x < (xs[j] - xs[i]) * (y - ys[i]) / (ys[j] - ys[i]) + xs[i])
                inside = !inside;
        }
        return inside;
    }
}
