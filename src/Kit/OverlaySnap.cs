using System.Drawing;

namespace DaevaKit.Kit;

/// <summary>Where a dragged overlay snaps to: the screen's edges (working area and the whole screen) and the edges of the
/// other overlays, side by side or aligned, within <c>range</c> pixels. The nearest edge wins, per axis.</summary>
public static class OverlaySnap
{
    public static Point Snap(Rectangle r, IEnumerable<Rectangle> others, Rectangle workArea, Rectangle screen, int range)
    {
        var xs = new List<int>();
        var ys = new List<int>();
        foreach (var area in new[] { workArea, screen })
        {
            xs.Add(area.Left);
            xs.Add(area.Right - r.Width);
            ys.Add(area.Top);
            ys.Add(area.Bottom - r.Height);
        }
        foreach (var b in others)
        {
            // side by side only where they are level with each other
            if (r.Bottom >= b.Top - range && r.Top <= b.Bottom + range)
            {
                xs.Add(b.Right);
                xs.Add(b.Left - r.Width);
            }
            if (r.Right >= b.Left - range && r.Left <= b.Right + range)
            {
                ys.Add(b.Bottom);
                ys.Add(b.Top - r.Height);
            }
            // aligned edges
            xs.Add(b.Left);
            xs.Add(b.Right - r.Width);
            ys.Add(b.Top);
            ys.Add(b.Bottom - r.Height);
        }
        return new Point(Nearest(r.X, xs, range), Nearest(r.Y, ys, range));
    }

    private static int Nearest(int value, List<int> candidates, int range)
    {
        var best = value;
        var bestDistance = range + 1;
        foreach (var c in candidates)
        {
            var d = Math.Abs(c - value);
            if (d < bestDistance)
            {
                best = c;
                bestDistance = d;
            }
        }
        return best;
    }
}
