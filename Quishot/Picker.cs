using ScreenRecorderLib;
using System.Windows.Media.Animation;
using static Quishot.UI;

namespace Quishot;

// A menu, its backdrop and the subsequent crop all use the same physical pixels.
internal sealed class FrozenDesktop
{
    internal RectI Bounds { get; } = Forms.SystemInformation.VirtualScreen;
    internal PointI Pointer { get; } = Forms.Cursor.Position;
    internal BitmapSource Image { get; }
    private readonly RectI[] monitors = Forms.Screen.AllScreens.Select(s => s.Bounds).ToArray();

    internal FrozenDesktop() => Image = Native.Pixels(Bounds);

    internal void Validate()
    {
        if (Bounds != Forms.SystemInformation.VirtualScreen ||
            !monitors.SequenceEqual(Forms.Screen.AllScreens.Select(s => s.Bounds)))
            throw new IOException("Displays changed. Select a new region.");
    }

    internal Window Backdrop()
    {
        var window = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            Topmost = true, ShowActivated = false, Content = new Image { Source = Image, Stretch = Stretch.Fill }
        };
        window.SourceInitialized += (_, _) => Native.SetWindowPos(new WindowInteropHelper(window).Handle,
            -1, Bounds.Left, Bounds.Top, Bounds.Width, Bounds.Height, 0x10);
        return window;
    }

    internal BitmapSource Crop(RectI rect)
    {
        // A CroppedBitmap retains its entire source. Keep just the selected
        // pixels when the screenshot outlives the picker or becomes a pin.
        var crop = new CroppedBitmap(Image, new Int32Rect(rect.X - Bounds.X, rect.Y - Bounds.Y, rect.Width, rect.Height));
        var bitmap = new WriteableBitmap(crop);
        bitmap.Freeze();
        return bitmap;
    }
}

internal sealed class Picker : Window
{
    private readonly RectI desktop = Forms.SystemInformation.VirtualScreen;
    private readonly Scope scope;
    private readonly bool textOnly;
    private readonly bool highlight;
    private readonly PointI origin;
    private readonly IReadOnlyList<(Target Target, string Name)> windows = [];
    private readonly System.Windows.Shapes.Path shade = new() { Fill = Color(ThemeTokens.ScrimRegion) };
    private readonly Border outline = new() { BorderBrush = White, BorderThickness = new Thickness(1.5) };
    private readonly Border edge = new() { BorderBrush = Color(ThemeTokens.WindowEdge), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12) };
    private readonly TextBlock hint = Label("", 12.5, White, bold: false, tabular: true);
    private readonly Border badge;
    private PointI? start;
    private Target? hovered;
    private bool PicksWindow => scope is Scope.Window or Scope.App;
    public bool AppListRequested { get; private set; }
    public Target? Chosen { get; private set; }
    private readonly FrozenDesktop snapshot;
    public BitmapSource Frozen => snapshot.Image;

    private static List<(Target, string)> VisibleWindows(Scope scope)
    {
        var order = Native.WindowOrder();
        return Recorder.GetWindows().Where(w => w.Pid != Environment.ProcessId && !Native.IsIconic(w.Handle))
            .OrderBy(w => order.GetValueOrDefault(w.Handle, int.MaxValue))
            .Select(w => (new Target(scope, Native.Frame(w.Handle), w.Handle), w.Title)).ToList();
    }

    public Picker(Scope scope, bool textOnly = false, bool highlightWindows = true,
        IReadOnlyList<(Target, string)>? candidates = null, FrozenDesktop? frozen = null)
    {
        this.scope = scope;
        this.textOnly = textOnly;
        highlight = PicksWindow && highlightWindows;
        Title = "Select " + scope;
        origin = desktop.Location;
        hint.FontWeight = FontWeights.Medium;
        if (PicksWindow)
        {
            windows = candidates ?? VisibleWindows(scope);
            if (highlight)
            {
                outline.BorderBrush = White;
                outline.BorderThickness = new Thickness(2);
                outline.CornerRadius = new CornerRadius(11);
                outline.Background = Color(ThemeTokens.WindowFill);
                shade.Fill = Color(ThemeTokens.ScrimWindow);
            }
            else shade.Visibility = outline.Visibility = Visibility.Collapsed;
        }
        snapshot = frozen ?? new FrozenDesktop();
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Black;
        Cursor = scope == Scope.Region ? Cursors.Cross : Cursors.Hand;
        var image = new Image { Source = Frozen, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
        // Keep the controls visible even when the window title needs ellipsis.
        var shortcut = Label(scope == Scope.App ? "   ·   Tab for app list   ·   Esc to cancel" : "   ·   Esc to cancel", 12.5, Muted);
        shortcut.FontWeight = FontWeights.Medium;
        DockPanel.SetDock(shortcut, Dock.Right);
        badge = new Border
        {
            Background = Color(ThemeTokens.HudBg),
            CornerRadius = new CornerRadius(ThemeTokens.RadiusControl),
            BorderBrush = FloatLine,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 6, 12, 6),
            Child = new DockPanel { Children = { shortcut, hint } },
            MaxWidth = 430
        };
        edge.Visibility = Visibility.Collapsed;
        var canvas = new Canvas { Children = { shade, edge, outline, badge } };
        Content = new Grid { Children = { image, canvas } };
        SourceInitialized += (_, _) => Fit();
        Loaded += (_, _) => { Fit(); Update(); Activate(); };
        MouseMove += (_, _) => Update();
        PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (scope == Scope.Region)
            {
                start = Forms.Cursor.Position;
                Mouse.Capture(canvas);
                Update();
            }
            else { Update(); Accept(); }
            e.Handled = true;
        };
        PreviewMouseLeftButtonUp += (_, _) =>
        {
            if (start == null) return;
            Mouse.Capture(null);
            Update();
            if (hovered is { Bounds.Width: >= 3, Bounds.Height: >= 3 }) Accept();
            else { start = null; Update(); }
        };
        MouseRightButtonDown += (_, _) => Close();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; Close(); }
            else if (e.Key == Key.Tab && scope == Scope.App && Keyboard.Modifiers == ModifierKeys.None)
            {
                e.Handled = true;
                AppListRequested = true;
                DialogResult = true;
            }
        };
        Deactivated += Dismiss;
        Closing += (_, _) => Deactivated -= Dismiss;
    }

    private void Dismiss(object? sender, EventArgs e)
    {
        if (IsVisible && Chosen == null) Close();
    }

    private void Fit() => Native.SetWindowPos(new WindowInteropHelper(this).Handle, -1, desktop.Left, desktop.Top,
        desktop.Width, desktop.Height, 0x10);

    private void Accept()
    {
        if (hovered == null) return;
        Chosen = hovered;
        DialogResult = true;
    }

    public BitmapSource Crop(RectI rect) => snapshot.Crop(rect);

    private void Update()
    {
        var p = Forms.Cursor.Position;
        var before = hovered;
        string text;
        if (PicksWindow)
        {
            var match = windows.FirstOrDefault(item => item.Target.Bounds.Contains(p));
            hovered = match.Target;
            text = match.Name ?? "Click a window";
            if (text.Length > 48) text = text[..47].TrimEnd() + "…";
        }
        else if (scope == Scope.Screen)
        {
            hovered = Target.Monitor(p);
            text = $"Click to select display   ·   {hovered.Bounds.Width} × {hovered.Bounds.Height}";
        }
        else if (start is PointI anchor)
        {
            var bounds = RectI.FromLTRB(Math.Min(anchor.X, p.X), Math.Min(anchor.Y, p.Y), Math.Max(anchor.X, p.X), Math.Max(anchor.Y, p.Y));
            bounds.Intersect(desktop);
            hovered = new Target(Scope.Region, bounds);
            text = $"{bounds.Width} × {bounds.Height}";
        }
        else { hovered = null; text = textOnly ? "Drag around the text to copy" : "Drag to select a region"; }
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var screen = new Rect(0, 0, desktop.Width / dpi, desktop.Height / dpi);
        var selection = hovered?.Bounds ?? RectI.Empty;
        var area = new Rect((selection.X - origin.X) / dpi, (selection.Y - origin.Y) / dpi, selection.Width / dpi, selection.Height / dpi);
        if (!PicksWindow || before != hovered || shade.Data == null)
        {
            double radius = highlight ? 11 : 0;
            shade.Data = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(screen),
                new RectangleGeometry(area, radius, radius));
            Canvas.SetLeft(outline, area.X);
            Canvas.SetTop(outline, area.Y);
            outline.Width = area.Width;
            outline.Height = area.Height;
            if (highlight)
            {
                edge.Visibility = hovered == null ? Visibility.Collapsed : Visibility.Visible;
                Canvas.SetLeft(edge, area.X - 1);
                Canvas.SetTop(edge, area.Y - 1);
                edge.Width = area.Width + 2;
                edge.Height = area.Height + 2;
                // Never tween the bounds across other windows. Only fade the rim.
                if (hovered != null && SystemParameters.ClientAreaAnimation)
                    outline.BeginAnimation(OpacityProperty, new DoubleAnimation(.45, 1, TimeSpan.FromMilliseconds(110))
                    { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
            }
        }
        hint.Text = text;
        badge.Measure(new Size(430, 80));
        var display = Forms.Screen.FromPoint(p).Bounds;
        var x = Math.Clamp((p.X - origin.X) / dpi + 18, (display.Left - origin.X) / dpi + 8, (display.Right - origin.X) / dpi - badge.DesiredSize.Width - 8);
        var y = (p.Y - origin.Y) / dpi + 23;
        if (highlight && hovered != null)
        {
            var visible = Rect.Intersect(area, new Rect((display.Left - origin.X) / dpi, (display.Top - origin.Y) / dpi,
                display.Width / dpi, display.Height / dpi));
            x = Math.Clamp(visible.X + (visible.Width - badge.DesiredSize.Width) / 2, (display.Left - origin.X) / dpi + 8,
                (display.Right - origin.X) / dpi - badge.DesiredSize.Width - 8);
            y = Math.Max((display.Top - origin.Y) / dpi + 8, visible.Bottom - badge.DesiredSize.Height - 16);
        }
        if (y + badge.DesiredSize.Height > (display.Bottom - origin.Y) / dpi - 8) y -= badge.DesiredSize.Height + 42;
        Canvas.SetLeft(badge, x);
        Canvas.SetTop(badge, y);
    }
}
