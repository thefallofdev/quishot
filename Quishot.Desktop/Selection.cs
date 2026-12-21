using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Quishot.Desktop;

internal sealed record Candidate(long Id, int Pid, int X, int Y, int Width, int Height, string AppName = "Application", string Title = "")
{
    public PixelRect Bounds => new(X, Y, Width, Height);
}

internal sealed record PickedArea(PixelRect Bounds, Candidate? Window);

// The overlay is a frozen frame. A region uses those exact pixels. A window
// receives a separate, isolated capture after the overlay is gone.
internal sealed class Selection : Window
{
    private readonly Image backdrop = new() { Stretch = Stretch.Fill };
    private PixelSize frameSize;
    private PixelPoint dragOrigin;
    internal bool FrameReady => backdrop.Source != null;
    internal void Freeze(Bitmap frame)
    {
        frameSize = frame.PixelSize;
        backdrop.Source = frame;
    }
    private readonly Candidate[]? windows;
    private readonly Border edge;
    private readonly TextBlock hint;
    private readonly Border label;
    private PixelPoint? start;
    private readonly TaskCompletionSource<PickedArea?> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly nint display;
    private bool accepted;

    internal nint Display => display;
    private readonly PixelRect desktop;
    private readonly bool highlight;
    private readonly Scope scope;
    private readonly DesktopPick? group;
    private readonly bool textOnly;
    private readonly Border[] shades = Enumerable.Range(0,4).Select(_ => new Border
        { Background = SolidColorBrush.Parse(ThemeTokens.ScrimWindow), IsHitTestVisible = false }).ToArray();

    internal Selection(Screen screen, nint display, Bitmap? frozen, Candidate[]? windows,
        DesktopPick? group = null, Scope scope = Scope.Region, bool highlight = true, bool textOnly = false)
    {
        if (frozen != null) Freeze(frozen);
        else
        {
            // Accept the drag immediately while ScreenCaptureKit prepares the backdrop.
            frameSize = screen.Bounds.Size;
            TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        }
        this.windows = windows;
        this.display = display;
        Title = "Quishot selection " + (uint)display;
        desktop = screen.Bounds;
        this.highlight = highlight;
        this.scope = scope;
        this.group = group;
        this.textOnly = textOnly;
        WindowDecorations = WindowDecorations.None;
        CanResize = false;
        ShowInTaskbar = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = screen.Bounds.Position;
        var scale = OperatingSystem.IsMacOS() ? 1 : screen.Scaling;
        Width = screen.Bounds.Width / scale;
        Height = screen.Bounds.Height / scale;
        Cursor = new Cursor(windows == null ? StandardCursorType.Cross : StandardCursorType.Hand);
        edge = new Border
        {
            BorderThickness = new Thickness(windows == null ? 1.5 : 2), BorderBrush = Brushes.White,
            CornerRadius = new CornerRadius(windows == null ? 0 : 11),
            Background = windows == null ? null : SolidColorBrush.Parse(ThemeTokens.WindowFill), IsVisible = false,
            BoxShadow = BoxShadows.Parse("0 0 0 1 #A5000000")
        };
        hint = new TextBlock { Foreground = SolidColorBrush.Parse(ThemeTokens.TextStrong), FontSize = 12.5, LineHeight = 18, FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis };
        label = new Border
        {
            Child = hint, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Background = SolidColorBrush.Parse(ThemeTokens.HudBg), Padding = new Thickness(12, 6), BorderThickness = new Thickness(1), BorderBrush = SolidColorBrush.Parse(ThemeTokens.FloatLine), MaxWidth = 430,
            CornerRadius = new CornerRadius(ThemeTokens.RadiusControl), Margin = new Thickness(18, 23, 0, 0)
        };
        var overlay = new Canvas();
        foreach (var shade in shades) overlay.Children.Add(shade);
        overlay.Children.Add(edge);
        Content = new Grid
        {
            Children = { backdrop, overlay, label }
        };
        if (windows == null)
            foreach (var shade in shades) shade.Background = SolidColorBrush.Parse(ThemeTokens.ScrimRegion);
        Background = frozen == null ? Brushes.Transparent : Brushes.Black;
        SetHint(null);
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
            if (e.Key == Key.Tab && scope == Scope.App) { e.Handled = true; ShowList(); }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Opened += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (IsVisible && group != null) Move(this.PointToClient(NativeShell.CursorPosition()));
        });
        PointerMoved += (_, e) => Move(e.GetPosition(this));
        PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { Close(); return; }
            e.Pointer.Capture(this);
            Press(e.GetPosition(this));
        };
        PointerReleased += (_, e) => Release(e.GetPosition(this));
        Closed += (_, _) => { if (!accepted) { group?.Complete(this, null); completion.TrySetResult(null); } };
    }

    private void SetHint(PixelRect? region, Candidate? hovered = null)
    {
        var title = hovered == null ? "Click a window" :
            string.IsNullOrWhiteSpace(hovered.Title) ? hovered.AppName : hovered.Title;
        if (title.Length > 42) title = title[..41] + "…";
        hint.Text = (scope == Scope.Screen ? "Click to select display" :
            windows != null ? title + (scope == Scope.App ? "   ·   Tab for app list" : "") :
            region is { } r ? $"{r.Width} × {r.Height} px" : textOnly ? "Drag around text to copy" : "Drag to select a region") +
            "    ·    Esc to cancel";
    }

    public Task<PickedArea?> Pick()
    {
        NativeShell.Activate();
        Show();
        Activate();
#if !WINDOWS
        PlatformCapture.PresentPicker((uint)display);
#endif
        return completion.Task;
    }

    private PixelPoint Pixel(Point point) => new(
        Math.Clamp((int)Math.Round(point.X / Bounds.Width * frameSize.Width), 0, frameSize.Width),
        Math.Clamp((int)Math.Round(point.Y / Bounds.Height * frameSize.Height), 0, frameSize.Height));

    private Candidate? Hit(PixelPoint p) => windows?.FirstOrDefault(w => w.Bounds.ContainsExclusive(p));
    private PixelRect? Area(PixelPoint p) => start is { } a && windows == null
        ? new PixelRect(Math.Min(a.X, p.X), Math.Min(a.Y, p.Y), Math.Abs(a.X - p.X), Math.Abs(a.Y - p.Y))
        : Hit(p)?.Bounds.Intersect(new PixelRect(frameSize));

    internal void ShowList() => group?.Complete(this, null, showList: true);

    internal void Press(Point point)
    {
        dragOrigin = this.PointToScreen(point);
        start = Pixel(point);
        Move(point);
    }

    private PixelRect Global(Point point)
    {
        // The display pixel density can become known in the middle of a drag.
        int x = dragOrigin.X, y = dragOrigin.Y;
        var end = this.PointToScreen(point);
        return new(Math.Min(x, end.X), Math.Min(y, end.Y), Math.Abs(x - end.X), Math.Abs(y - end.Y));
    }

    internal void Highlight(PixelRect? global)
    {
        var part = global?.Intersect(desktop);
        DrawArea(part is { Width: > 0, Height: > 0 } r ? new Rect(
            (r.X - desktop.X) * Bounds.Width / desktop.Width, (r.Y - desktop.Y) * Bounds.Height / desktop.Height,
            r.Width * Bounds.Width / desktop.Width, r.Height * Bounds.Height / desktop.Height) : null);
    }

    private void DrawArea(Rect? selected)
    {
        static void Place(Border b, double x, double y, double w, double h)
        {
            Canvas.SetLeft(b, x);
            Canvas.SetTop(b, y);
            b.Width = Math.Max(0, w);
            b.Height = Math.Max(0, h);
        }
        var area = selected ?? default;
        var shade = windows == null || highlight;
        foreach (var part in shades) part.IsVisible = shade;
        edge.IsVisible = selected.HasValue && shade;
        Place(shades[0], 0, 0, Bounds.Width, area.Y);
        Place(shades[1], 0, area.Bottom, Bounds.Width, Bounds.Height - area.Bottom);
        Place(shades[2], 0, area.Y, area.X, area.Height);
        Place(shades[3], area.Right, area.Y, Bounds.Width - area.Right, area.Height);
        Place(edge, area.X, area.Y, area.Width, area.Height);
    }

    private void PositionHint(Point point, Rect? selected = null)
    {
        label.Margin = default;
        label.Measure(new Size(Math.Max(1, Bounds.Width - 16), 80));
        var size = label.DesiredSize;
        double x = point.X + 18, y = point.Y + 23;
        if (windows != null && highlight && selected is { } area)
        {
            x = area.Center.X - size.Width / 2;
            y = area.Bottom - size.Height - 16;
        }
        else if (y + size.Height > Bounds.Height - 8) y -= size.Height + 42;
        label.Margin = new Thickness(Math.Clamp(x, 8, Math.Max(8, Bounds.Width - size.Width - 8)),
            Math.Clamp(y, 8, Math.Max(8, Bounds.Height - size.Height - 8)), 0, 0);
    }

    internal void Move(Point point)
    {
        if (scope == Scope.Screen) { DrawArea(new Rect(Bounds.Size)); PositionHint(point); return; }
        if (group != null && windows == null && start != null)
        {
            var rect = Global(point);
            group.Highlight(rect);
            var scale = (double)frameSize.Width / desktop.Width;
            SetHint(new PixelRect(0,0,(int)Math.Round(rect.Width * scale),(int)Math.Round(rect.Height * scale)));
            PositionHint(point);
            return;
        }
        var pixel = Pixel(point);
        var area = new Rect(Bounds.Size).Contains(point) ? Area(pixel) : null;
        SetHint(area, windows == null || area == null ? null : Hit(pixel));
        double sx = Bounds.Width / frameSize.Width, sy = Bounds.Height / frameSize.Height;
        Rect? selected = area is { } a ? new Rect(a.X * sx, a.Y * sy, a.Width * sx, a.Height * sy) : null;
        DrawArea(selected);
        PositionHint(point, selected);
    }

    internal void Release(Point point)
    {
        if (start == null || accepted) return;
        var end = Pixel(point);
        var area = Area(end);
        var target = Hit(end);
        if (group != null)
        {
            var region = scope == Scope.Screen ? desktop : Global(point);
            if (windows != null ? target == null : region.Width < 2 || region.Height < 2)
            { start = null; Move(point); return; }
            accepted = true;
            group.Complete(this, target == null ? region : null, target);
            return;
        }
        start = null;
        if (area is not { Width: > 0, Height: > 0 } r) { Move(point); return; }
        accepted = true;
        Close();
        completion.TrySetResult(new PickedArea(r, target));
    }

    internal static Bitmap Crop(Bitmap source, PixelRect rect)
    {
        var copy = new WriteableBitmap(rect.Size, new Vector(96, 96), source.Format, source.AlphaFormat);
        try
        {
            using var pixels = copy.Lock();
            source.CopyPixels(rect, pixels.Address, pixels.RowBytes * rect.Height, pixels.RowBytes);
            return copy;
        }
        catch { copy.Dispose(); throw; }
    }
}
