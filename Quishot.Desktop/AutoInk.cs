using Avalonia;
using Avalonia.Media;
using SkiaSharp;

namespace Quishot.Desktop;

internal static class Contrast
{
    private static readonly double[] Linear = Enumerable.Range(0, 256).Select(i =>
    {
        double s = i / 255d;
        return s <= .04045 ? s / 12.92 : Math.Pow((s + .055) / 1.055, 2.4);
    }).ToArray();

    public static double Luminance(int bgra) =>
        .2126 * Linear[(bgra >> 16) & 255] + .7152 * Linear[(bgra >> 8) & 255] + .0722 * Linear[bgra & 255];

    public static double Luminance(Color c) => Luminance(c.R << 16 | c.G << 8 | c.B);

    public static double Ratio(double a, double b) => (Math.Max(a, b) + .05) / (Math.Min(a, b) + .05);
}

// Sample the original screenshot. Sampling never includes the live
// preview of the mark, which would otherwise make its own color oscillate.
internal sealed class AutoInk
{
    private static readonly ISolidColorBrush[] Palette =
        [SolidColorBrush.Parse("#5525BD"), SolidColorBrush.Parse("#FFDA56"), SolidColorBrush.Parse("#100C20"), SolidColorBrush.Parse("#FFFDFF")];
    private static readonly double[] Light = Palette.Select(b => Contrast.Luminance(b.Color)).ToArray();
    private readonly SKBitmap pixels;
    public AutoInk(SKBitmap image) => pixels = image;

    public IBrush Choose(InkTool tool, List<Point> points, double line, IBrush? previous)
    {
        var scores = new double[Palette.Length];
        int count = 0;
        void Sample(Point p)
        {
            int x = Math.Clamp((int)p.X, 0, pixels.Width - 1);
            int y = Math.Clamp((int)p.Y, 0, pixels.Height - 1);
            var pixel = pixels.GetPixel(x, y);
            double background = Contrast.Luminance(pixel.Red << 16 | pixel.Green << 8 | pixel.Blue);
            for (int i = 0; i < scores.Length; ++i)
            {
                var ratio = Contrast.Ratio(background, Light[i]);
                // A bright patch shouldn't outweigh a disappearing arrowhead.
                // Favor the first (colored) choices when they are already clear.
                if (ratio >= 3) scores[i] += Math.Min(ratio, 7);
            }
            count++;
        }
        void Segment(Point from, Point to)
        {
            Vector delta = to - from;
            int steps = Math.Clamp((int)Math.Ceiling(delta.Length / 4), 2, 96);
            for (int i = 0; i <= steps; i++) Sample(from + delta * (i / (double)steps));
        }

        var a = points[0];
        var b = points[^1];
        if (tool == InkTool.Box)
        {
            var box = new Rect(a, b).Normalize();
            Segment(box.TopLeft, box.TopRight);
            Segment(box.TopRight, box.BottomRight);
            Segment(box.BottomRight, box.BottomLeft);
            Segment(box.BottomLeft, box.TopLeft);
        }
        else if (tool == InkTool.Arrow && ((Vector)(b - a)).Length > 0)
        {
            Segment(a, b);
            var (left, right) = ArrowHead(a, b, line);
            Segment(b, left);
            Segment(b, right);
            for (int i = 0, n = count / 3; i < n; i++) Sample(b);
        }
        else if (tool == InkTool.Step)
        {
            for (int i = 0; i < 16; i++)
                Sample(a + new Vector(Math.Cos(i * Math.PI / 8), Math.Sin(i * Math.PI / 8)) * (line * 5));
        }
        else
        {
            for (int i = 0; i < points.Count; i += Math.Max(1, points.Count / 128)) Sample(points[i]);
        }
        int best = Array.IndexOf(scores, scores.Max());
        int current = Array.FindIndex(Palette, brush => brush == previous);
        return current >= 0 && scores[current] + count * .2 >= scores[best] ? Palette[current] : Palette[best];
    }

    public static (Point Left, Point Right) ArrowHead(Point start, Point tip, double line)
    {
        Vector delta = tip - start;
        delta *= Math.Min(.45, line * 5 / delta.Length);
        var normal = new Vector(-delta.Y, delta.X) * .6;
        return (tip - delta + normal, tip - delta - normal);
    }
}
