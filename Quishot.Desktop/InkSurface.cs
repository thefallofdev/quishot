using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace Quishot.Desktop;

internal enum InkTool { Arrow, Box, Pen, Step, Cover }

internal sealed class InkSurface : Control
{
    private sealed record Stroke(InkTool Tool, List<Point> Points, IBrush? Color, int Number)
    {
        public IBrush? Automatic { get; set; }
    }
    private readonly AutoInk auto;
    private double Weight => Math.Clamp(Math.Max(Width, Height) / 370, 3, 12);
    private readonly List<Stroke> strokes = [];
    private readonly Stack<Stroke> future = [];
    private readonly Bitmap source;
    private readonly SKBitmap samples;
    private Stroke? current;
    internal InkTool Tool;
    internal IBrush? Paint;
    internal bool CanUndo => strokes.Count != 0;
    internal bool CanRedo => future.Count != 0;
    internal event Action? Changed;

    internal InkSurface(Bitmap image)
    {
        source = image;
        samples = Raster.Read(image);
        auto = new AutoInk(samples);
        Width = image.PixelSize.Width;
        Height = image.PixelSize.Height;
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Cross);
        PointerPressed += (_, e) =>
        {
            var state = e.GetCurrentPoint(this);
            if (!state.Properties.IsLeftButtonPressed && !state.Properties.IsRightButtonPressed) return;
            Begin(state.Position, state.Properties.IsRightButtonPressed);
            e.Pointer.Capture(this);
            e.Handled = true;
        };
        PointerMoved += (_, e) => Move(e.GetPosition(this));
        PointerReleased += (_, e) => { End(e.GetPosition(this)); e.Pointer.Capture(null); };
        PointerCaptureLost += (_, _) => { current = null; InvalidateVisual(); };
    }

    internal void Release() => samples.Dispose();
    internal void Begin(Point p, bool right = false)
    {
        var tool = right && Tool != InkTool.Cover ? InkTool.Box : Tool;
        current = new(tool, [p], Paint, 1 + strokes.Count(s => s.Tool == InkTool.Step));
        InvalidateVisual();
    }
    internal void Move(Point p)
    {
        if (current == null) return;
        var points = current.Points;
        p = new Point(Math.Clamp(p.X, 0, Width), Math.Clamp(p.Y, 0, Height));
        if (current.Tool == InkTool.Pen || points.Count == 1) points.Add(p);
        else points[1] = p;
        if (current.Color == null && current.Tool != InkTool.Cover)
            current.Automatic = auto.Choose(current.Tool, points, Weight, current.Automatic);
        InvalidateVisual();
    }
    internal void End(Point p)
    {
        if (current == null) return;
        Move(p);
        var delta = current.Points[^1] - current.Points[0];
        if (current.Tool is InkTool.Step or InkTool.Pen || Math.Abs(delta.X) + Math.Abs(delta.Y) > 0)
        {
            strokes.Add(current);
            future.Clear();
        }
        current = null;
        Changed?.Invoke();
        InvalidateVisual();
    }
    internal void Undo()
    {
        if (!CanUndo) return;
        future.Push(strokes[^1]);
        strokes.RemoveAt(strokes.Count - 1);
        Changed?.Invoke();
        InvalidateVisual();
    }
    internal void Redo()
    {
        if (future.TryPop(out var next)) strokes.Add(next);
        Changed?.Invoke();
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        context.DrawImage(source, new Rect(0, 0, Width, Height));
        foreach (var stroke in strokes) Draw(context, stroke);
        if (current != null) Draw(context, current);
    }
    private void Draw(DrawingContext dc, Stroke stroke)
    {
        var a = stroke.Points[0];
        var b = stroke.Points[^1];
        var rect = new Rect(a, b).Normalize();
        if (stroke.Tool == InkTool.Cover)
        {
            // Opaque and snapped outwards. The saved image never contains layers or the original bitmap.
            var x = Math.Floor(rect.X);
            var y = Math.Floor(rect.Y);
            dc.DrawRectangle(Brushes.Black, null, new Rect(x, y, Math.Max(1, Math.Ceiling(rect.Right) - x), Math.Max(1, Math.Ceiling(rect.Bottom) - y)));
            return;
        }
        double w = Weight;
        var ink = stroke.Color ?? (stroke.Automatic ??= auto.Choose(stroke.Tool, stroke.Points, w, null));
        var edge = Contrast.Luminance(((ISolidColorBrush)ink).Color) > .18 ? Brushes.Black : Brushes.White;
        if (stroke.Color == null && stroke.Tool != InkTool.Step)
        {
            using (dc.PushOpacity(.88)) PaintLine(edge, w + Math.Max(3, w * .55));
        }
        PaintLine(ink, w);

        void PaintLine(IBrush color, double thickness)
        {
            var pen = new Pen(color, thickness, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            switch (stroke.Tool)
            {
                case InkTool.Step:
                    dc.DrawEllipse(ink, new Pen(stroke.Color == null ? edge : Brushes.White, w * .55), a, 5 * w, 5 * w);
                    var text = new FormattedText(stroke.Number.ToString(), System.Globalization.CultureInfo.InvariantCulture,
                        FlowDirection.LeftToRight, new Typeface("Segoe UI, Helvetica Neue", FontStyle.Normal, FontWeight.Bold),
                        5.4 * w, edge);
                    dc.DrawText(text, new Point(a.X - text.Width / 2, a.Y - text.Height / 2));
                    break;
                case InkTool.Box: dc.DrawRectangle(null, pen, rect, 1.6 * w, 1.6 * w); break;
                case InkTool.Pen:
                    for (int i = 1; i < stroke.Points.Count; i++) dc.DrawLine(pen, stroke.Points[i - 1], stroke.Points[i]);
                    break;
                case InkTool.Arrow:
                    dc.DrawLine(pen, a, b);
                    if (((Vector)(b - a)).Length < 1) break;
                    var (left, right) = AutoInk.ArrowHead(a, b, w);
                    dc.DrawLine(pen, b, left);
                    dc.DrawLine(pen, b, right);
                    break;
            }
        }
    }

    internal Bitmap Flatten()
    {
        var size = source.PixelSize;
        using var surface = new RenderTargetBitmap(size, new Vector(96, 96));
        surface.Render(this);
        using var pixels = Raster.Read(surface);
        return Raster.Copy(pixels);
    }
}
