using ScreenRecorderLib;
using static Quishot.UI;

namespace Quishot;

internal sealed class Picker : Window
{
    private readonly RectI desktop = Forms.SystemInformation.VirtualScreen;
    private readonly Scope scope;
    private readonly bool textOnly;
    private readonly PointI origin;
    private readonly List<(Target Target, string Name)> windows = [];
    private readonly System.Windows.Shapes.Path shade = new() { Fill = Color("#75090910") };
    private readonly Border outline = new() { BorderBrush = White, BorderThickness = new Thickness(1.5) };
    private readonly TextBlock hint = Label("", 13, White, true);
    private readonly Border badge;
    private PointI? start;
    private Target? hovered;
    public Target? Chosen { get; private set; }
    public BitmapSource Frozen { get; }

    public Picker(Scope scope, bool textOnly = false)
    {
        this.scope = scope;
        this.textOnly = textOnly;
        Title = "Select " + scope;
        origin = desktop.Location;
        if (scope == Scope.Window)
        {
            foreach (var w in Recorder.GetWindows().Where(w => w.Pid != Environment.ProcessId && !Native.IsIconic(w.Handle)))
                windows.Add((new Target(Scope.Window, Native.Frame(w.Handle), w.Handle), w.Title));
        }
        Frozen = Native.Pixels(desktop);
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Black;
        Cursor = scope == Scope.Region ? Cursors.Cross : Cursors.Hand;
        var image = new Image { Source = Frozen, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
        badge = new Border
        {
            Background = Color("#F5242429"),
            CornerRadius = new CornerRadius(9),
            BorderBrush = Hairline,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(13, 7, 13, 7),
            Child = hint,
            MaxWidth = 430
        };
        var canvas = new Canvas { Children = { shade, outline, badge } };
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
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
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

    public BitmapSource Crop(RectI rect)
    {
        var bitmap = new CroppedBitmap(Frozen, new Int32Rect(rect.X - origin.X, rect.Y - origin.Y, rect.Width, rect.Height));
        bitmap.Freeze();
        return bitmap;
    }

    private void Update()
    {
        var p = Forms.Cursor.Position;
        string text;
        if (scope == Scope.Window)
        {
            var match = windows.FirstOrDefault(item => item.Target.Bounds.Contains(p));
            hovered = match.Target;
            text = match.Name ?? "Click a window";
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
        shade.Data = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(screen), new RectangleGeometry(area));
        Canvas.SetLeft(outline, area.X);
        Canvas.SetTop(outline, area.Y);
        outline.Width = area.Width;
        outline.Height = area.Height;
        hint.Text = text + "     ·     Esc to cancel";
        badge.Measure(new Size(430, 80));
        var display = Forms.Screen.FromPoint(p).Bounds;
        var x = Math.Clamp((p.X - origin.X) / dpi + 18, (display.Left - origin.X) / dpi + 8, (display.Right - origin.X) / dpi - badge.DesiredSize.Width - 8);
        var y = (p.Y - origin.Y) / dpi + 23;
        if (y + badge.DesiredSize.Height > (display.Bottom - origin.Y) / dpi - 8) y -= badge.DesiredSize.Height + 42;
        Canvas.SetLeft(badge, x);
        Canvas.SetTop(badge, y);
    }
}
