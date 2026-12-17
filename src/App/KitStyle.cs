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

    /// <summary>The guild's animated logo (the GIF of the Discord server) from its first flash on: 92 frames of 40 ms,
    /// 3.7 s. It ends with the X at rest, like <see cref="Logo"/>.</summary>
    public const int IntroFrames = 92;
    public const int IntroFrameMs = 40;
    private const int IntroColumns = 10; // errorx-intro.png: rows of 10 cells, made by tools/kit/make_logo.py

    private static readonly Lazy<Bitmap?> Intro = new(() =>
    {
        using var s = typeof(KitStyle).Assembly.GetManifestResourceStream("errorx-intro.png");
        return s is null ? null : new Bitmap(s);
    });

    /// <summary>One frame of the animated logo, drawn scaled (the still logo if the frames are missing).</summary>
    public static void DrawIntro(Graphics g, Rectangle r, int frame)
    {
        if (Intro.Value is not { } sheet)
        {
            DrawLogo(g, r);
            return;
        }
        var cell = sheet.Width / IntroColumns;
        frame = Math.Clamp(frame, 0, IntroFrames - 1);
        var mode = g.InterpolationMode;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        using var attributes = new System.Drawing.Imaging.ImageAttributes();
        attributes.SetWrapMode(WrapMode.TileFlipXY); // no bleeding from the neighbouring cells at the edges
        g.DrawImage(sheet, r, frame % IntroColumns * cell, frame / IntroColumns * cell, cell, cell, GraphicsUnit.Pixel, attributes);
        g.InterpolationMode = mode;
    }

    /// <summary>The logo's frames as a picture (development: <c>DaevaKit logo-preview &lt;png&gt;</c>): every 4th frame at
    /// the size of the window header, the still logo last.</summary>
    public static int LogoPicture(string file)
    {
        const int size = 60, gap = 8, cols = 13;
        var shots = Enumerable.Range(0, IntroFrames / 4).Select(i => i * 4).Append(IntroFrames - 1).Append(-1).ToList();
        var rows = (shots.Count + cols - 1) / cols;
        using var bmp = new Bitmap(gap + cols * (size + gap), gap + rows * (size + gap));
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Theme.Header);
            for (var i = 0; i < shots.Count; i++)
            {
                var r = new Rectangle(gap + i % cols * (size + gap), gap + i / cols * (size + gap), size, size);
                if (shots[i] < 0) DrawLogo(g, r);
                else DrawIntro(g, r, shots[i]);
            }
        }
        bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
        System.Console.WriteLine($"{file}: every 4th frame and the last ({IntroFrames - 1}), then the still logo");
        return 0;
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
