using ScreenRecorderLib;

namespace Quishot;

internal static class DemoBackdrop
{
    // The recorder packs sources without overlap. Two tiny corner tiles reserve
    // the extra canvas while the center stays a real, isolated window capture.
    // A static top layer masks the square corners and paints only the margins.
    public static ImageOverlay Frame(List<RecordingSourceBase> sources, int width, int height, int padding)
    {
        Directory.CreateDirectory(Settings.Root);
        int w = width + padding * 2, h = height + padding * 2;
        var tile = Path.Combine(Settings.Root, "demo-corner.png");
        using (var pixel = new Drawing.Bitmap(2, 2))
            CaptureFile.WriteAtomic(tile, stream => pixel.Save(stream, Drawing.Imaging.ImageFormat.Png));
        sources.Single().Position = new ScreenPoint(padding, padding);
        sources.Single().OutputSize = new ScreenSize(width, height);
        sources.Add(new ImageRecordingSource(tile) { Position = new ScreenPoint(0, 0) });
        sources.Add(new ImageRecordingSource(tile) { Position = new ScreenPoint(w - 2, h - 2) });

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            double radius = Math.Clamp(Math.Min(width, height) * .018, 6, 26);
            var aperture = new RectangleGeometry(new Rect(padding, padding, width, height), radius, radius);
            dc.PushClip(new CombinedGeometry(GeometryCombineMode.Exclude,
                new RectangleGeometry(new Rect(0, 0, w, h)), aperture));
            dc.PushTransform(new ScaleTransform(w / 960d, h / 600d));
            Wallpaper(dc);
            dc.Pop();
            // Offset the shadow a little below the window. Draw it into the
            // one-time matte rather than running a blur on each video frame.
            for (int i = 32; i >= 1; i--)
            {
                double spread = i * padding / 48d;
                var shadow = new SolidColorBrush(Color.FromArgb((byte)(1 + (32 - i) * .21), 23, 11, 54));
                dc.DrawRoundedRectangle(shadow, null, new Rect(padding - spread, padding - spread * .58,
                    width + 2 * spread, height + 2 * spread), radius + spread, radius + spread);
            }
            dc.DrawGeometry(null, new Pen(UI.Color("#85FFFFFF"), 2), aperture);
            dc.Pop();
        }
        var image = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        string path = Path.Combine(Settings.Root, "demo-background.gif");
        OverlayImage.Save(image, path, new PointI(w / 2, h / 2));
        return new ImageOverlay { AnchorPoint = Anchor.TopLeft, Size = new ScreenSize(w, h), SourcePath = path };
    }

    internal static void Wallpaper(DrawingContext dc)
    {
        static LinearGradientBrush Gradient(double angle, params string[] stops)
        {
            var fill = new LinearGradientBrush
            {
                StartPoint = new Point(.5 - Math.Cos(angle) / 2, .5 - Math.Sin(angle) / 2),
                EndPoint = new Point(.5 + Math.Cos(angle) / 2, .5 + Math.Sin(angle) / 2)
            };
            for (int i = 0; i < stops.Length; i++)
                fill.GradientStops.Add(new GradientStop(UI.Color(stops[i]).Color, i / (double)(stops.Length - 1)));
            return fill;
        }
        dc.DrawRectangle(Gradient(.45, "#BBB3FC", "#F2D6E2", "#FFD4BB"), null, new Rect(0, 0, 960, 600));
        void Ribbon(string path, double angle, params string[] colors) => dc.DrawGeometry(Gradient(angle, colors), null, Geometry.Parse(path));
        Ribbon("M-2,0 H962 V48 C676,23 606,472 314,488 C142,499 31,335 -2,273 Z", .13,
            "#9584E6", "#CAB7F0", "#FAD1CE", "#FFBC9C");
        Ribbon("M-2,0 H745 C506,60 512,434 228,423 C88,415 51,330 -2,247 Z", .76,
            "#B7A6FC", "#D6B4DE", "#F7CCDB", "#FFF0D6");
        Ribbon("M-2,0 H565 C442,82 417,248 230,278 C113,299 44,265 -2,213 Z", 1.05,
            "#E7DAFF", "#F9D8D5", "#FFCAA7");
        Ribbon("M-2,301 C116,494 289,549 516,414 C677,318 773,79 962,78 V602 H-2 Z", .9,
            "#877CD2", "#B29FE5", "#F5C4D1", "#FB926F");
        Ribbon("M-2,429 C236,664 610,474 761,299 C848,198 893,156 962,147 V602 H-2Z", .68,
            "#6858B1", "#8476D4", "#D5AADC", "#FFBAA2");
        Ribbon("M244,602 C625,570 749,374 962,282 V602Z", .91,
            "#6357AB", "#7465C8", "#B095E8", "#FFD6CD");
        Ribbon("M590,602 C674,552 840,444 962,424 V602Z", .64,
            "#5F50A4", "#7265CF", "#9B8FEB");
    }
}
