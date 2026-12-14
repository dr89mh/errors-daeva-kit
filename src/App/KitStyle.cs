using System.Drawing;
using System.Drawing.Drawing2D;
using DpsMeter.App;

namespace DaevaKit;

/// <summary>
/// The look of the kit's own windows: the dark colours of the meter (<see cref="Theme"/>) with the red of the guild
/// logo (Error's red X) as the accent.
/// </summary>
internal static class KitStyle
{
    public static readonly Color Red = Color.FromArgb(228, 36, 44);
    public static readonly Color RedDeep = Color.FromArgb(140, 14, 22);
    public static readonly Color RedText = Color.FromArgb(255, 110, 110);
    public static readonly Color Ok = Theme.Live;

    /// <summary>The red X (512 px with glow), drawn scaled.</summary>
    public static Image Logo { get; } = LoadLogo();

    private static Image LoadLogo()
    {
        using var s = typeof(KitStyle).Assembly.GetManifestResourceStream("errorx.png");
        return s is null ? new Bitmap(1, 1) : new Bitmap(s);
    }

    public static void DrawLogo(Graphics g, Rectangle r)
    {
        var mode = g.InterpolationMode;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(Logo, r);
        g.InterpolationMode = mode;
    }

    /// <summary>A red line that fades out to both sides (under the header, the quick bar's active items).</summary>
    public static void Glow(Graphics g, Rectangle r, int alpha = 255, bool vertical = false)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        using var brush = new LinearGradientBrush(r, Color.Transparent, Color.Transparent,
            vertical ? LinearGradientMode.Vertical : LinearGradientMode.Horizontal)
        {
            InterpolationColors = new ColorBlend
            {
                Colors = [Color.FromArgb(0, Red), Color.FromArgb(alpha, Red), Color.FromArgb(alpha, Red), Color.FromArgb(0, Red)],
                Positions = [0f, 0.25f, 0.75f, 1f],
            },
        };
        g.FillRectangle(brush, r);
    }

    /// <summary>Icon of a switched-off module: grey and faint.</summary>
    public static void DrawDimmed(Graphics g, Image image, Rectangle r, float alpha = 0.4f)
    {
        var m = new System.Drawing.Imaging.ColorMatrix(
        [
            [0.3f, 0.3f, 0.3f, 0, 0],
            [0.59f, 0.59f, 0.59f, 0, 0],
            [0.11f, 0.11f, 0.11f, 0, 0],
            [0, 0, 0, alpha, 0],
            [0, 0, 0, 0, 1],
        ]);
        using var attributes = new System.Drawing.Imaging.ImageAttributes();
        attributes.SetColorMatrix(m);
        g.DrawImage(image, r, 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, attributes);
    }
}
