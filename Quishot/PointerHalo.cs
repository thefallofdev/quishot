using ScreenRecorderLib;
using System.Runtime.InteropServices;

namespace Quishot;

// A single overlay owns the pointer. Each additional overlay otherwise runs
// its own decoder and graphics context, even while positioned off screen.
internal sealed class PointerHalo
{
    private const int Lightest = 4;
    private static readonly string[] Colors = ["#1A1038", "#503D78", "#8C74C7", "#C7B2FF", "#F5EEFF", "#FFA649", "#B8A0FF"];
    private static readonly PointI[] Samples = Enumerable.Range(0, 16)
        .SelectMany(i => new[] { 16, 36 }.Select(radius => new PointI(
            (int)Math.Round(radius * Math.Cos(i * Math.PI / 8)),
            (int)Math.Round(radius * Math.Sin(i * Math.PI / 8))))).ToArray();
    private readonly int width, height;
    private readonly bool animate = SystemParameters.ClientAreaAnimation;
    private readonly Lock updateLock = new();
    private PointI? position;
    private int active = 3, goal = 3, candidate = -1;
    private int click;
    private long clickUntil;
    private readonly string[] paths = new string[Colors.Length];
    public ImageOverlay Layer { get; }

    public PointerHalo(int width, int height, bool smoothPointer)
    {
        this.width = width;
        this.height = height;
        Directory.CreateDirectory(Settings.Root);
        for (int i = 0; i < Colors.Length; i++)
        {
            var color = Colors[i];
            string path = Path.Combine(Settings.Root, $"pointer-{color[1..]}.gif");
            using var bitmap = new Drawing.Bitmap(128, 128);
            using var g = Drawing.Graphics.FromImage(bitmap);
            g.ScaleTransform(2, 2);
            g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var outer = new Drawing.Pen(Drawing.Color.FromArgb(215, 23, 15, 44), 7);
            using var inner = new Drawing.Pen(Drawing.Color.FromArgb(235, 252, 248, 255), 5);
            using var rim = new Drawing.Pen(Drawing.ColorTranslator.FromHtml(color), 3.5f);
            foreach (var pen in new[] { outer, inner, rim }) g.DrawEllipse(pen, 6, 6, 52, 52);
            if (smoothPointer)
            {
                // The arrow tip and the ring center share the same hotspot.
                Drawing.PointF[] arrow = [new(32, 32), new(32.7f, 51), new(37.7f, 46.6f),
                    new(40.7f, 53.3f), new(44.2f, 51.6f), new(41.1f, 45), new(47.8f, 44.6f)];
                using var border = new Drawing.Pen(Drawing.Color.FromArgb(23, 16, 39), 2.6f)
                { LineJoin = Drawing.Drawing2D.LineJoin.Round };
                g.DrawPolygon(border, arrow);
                g.FillPolygon(Drawing.Brushes.White, arrow);
            }
            using var data = new MemoryStream();
            bitmap.Save(data, Drawing.Imaging.ImageFormat.Png);
            data.Position = 0;
            var source = BitmapFrame.Create(data, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            OverlayImage.Save(source, path);
            paths[i] = path;
        }
        Layer = new ImageOverlay
        {
            AnchorPoint = Anchor.TopLeft,
            Offset = new ScreenSize(-80, -80),
            Size = new ScreenSize(64, 64),
            SourcePath = paths[active]
        };
    }

    // Runs on the encoder thread. Read only the recorded image, never another
    // window covering the target. The native buffer expires when we return.
    public void Sample(Recorder recorder, FrameBitmapData? frame)
    {
        PointI? point;
        lock (updateLock) point = position;
        if (point == null || point.Value.X < -32 || frame == null || frame.Data == 0 || frame.Width < 1 || frame.Height < 1) return;
        int cx = point.Value.X + 32, cy = point.Value.Y + 32;
        double dark = 0, light = 0;
        int count = 0;
        foreach (var offset in Samples)
        {
            // Sample both sides of the 26px rim, away from the cursor itself.
            int x = cx + offset.X, y = cy + offset.Y;
            if (x < 0 || x >= width || y < 0 || y >= height) continue;
            x = x * frame.Width / width;
            y = y * frame.Height / height;
            int index = y * frame.Stride + x * 4;
            if (index < 0 || index > frame.Length - 4) continue;
            var value = Contrast.Luminance(Marshal.ReadInt32(frame.Data, index));
            dark += Math.Min(7, Contrast.Ratio(value, .009));
            light += Math.Min(7, Contrast.Ratio(value, .88));
            count++;
        }
        // A dead band and two consecutive frames suppress flicker over text.
        // Reverse from the current shade, with no lag in pointer position.
        if (count == 0) return;
        int preferred = Math.Abs(dark - light) < count * .35 ? goal : dark > light ? 0 : Lightest;
        if (preferred == candidate) goal = preferred;
        candidate = preferred;
        // Submit at most one color change per encoded frame.
        lock (updateLock)
        {
            var desired = Environment.TickCount64 < clickUntil ? Lightest + click : goal;
            if (active == desired) return;
            active = animate && active <= Lightest && desired <= Lightest ? active + Math.Sign(desired - active) : desired;
            Layer.SourcePath = paths[active];
            recorder.GetDynamicOptionsBuilder().SetUpdatedOverlay(Layer).Apply();
        }
    }

    public void Move(Recorder recorder, PointI offset, int button)
    {
        lock (updateLock)
        {
            if (offset.X < -32) clickUntil = 0;
            else if (button != 0)
            {
                click = button;
                clickUntil = Environment.TickCount64 + 220;
            }
            if (position == offset) return;
            position = offset;
            Layer.Offset = new ScreenSize(offset.X, offset.Y);
            recorder.GetDynamicOptionsBuilder().SetUpdatedOverlay(Layer).Apply();
        }
    }
}
