using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace Quishot.Desktop;

internal record Tile(long Display, PixelRect Source, PixelRect Destination);
internal record DisplayMap(long Id, PixelRect Bounds, PixelSize Pixels);
internal record FramePlan(PixelSize Size, Tile[] Tiles)
{
    // One desktop coordinate system for drag selection, native pixels for each source.
    // Round shared edges only after translating, so adjacent tiles never leave a seam.
    internal static FramePlan Map(PixelRect region, DisplayMap[] screens)
    {
        var used = screens.Where(s => s.Bounds.Intersects(region)).ToArray();
        if (used.Length == 0) throw new IOException("Select an area on a connected display.");
        double density = used.Max(s => (double)s.Pixels.Width / s.Bounds.Width);
        static PixelRect Convert(PixelRect part, PixelPoint origin, double sx, double sy)
        {
            int X(int v) => (int)Math.Round((v - origin.X) * sx);
            int Y(int v) => (int)Math.Round((v - origin.Y) * sy);
            return new(X(part.X), Y(part.Y), X(part.Right) - X(part.X), Y(part.Bottom) - Y(part.Y));
        }
        var size = Convert(region, region.Position, density, density).Size;
        var tiles = used.Select(s =>
        {
            var part = region.Intersect(s.Bounds);
            return new Tile(s.Id, Convert(part, s.Bounds.Position, (double)s.Pixels.Width / s.Bounds.Width,
                (double)s.Pixels.Height / s.Bounds.Height), Convert(part, region.Position, density, density));
        }).Where(t => t.Source.Width > 0 && t.Source.Height > 0).ToArray();
        if (tiles.Length == 0) throw new IOException("Select a larger area.");
        return new FramePlan(tiles.Length == 1 ? tiles[0].Source.Size : size, tiles);
    }

    public Bitmap Compose(Func<long, Bitmap> source)
    {
        if (Tiles.Length == 1) return Selection.Crop(source(Tiles[0].Display), Tiles[0].Source);
        if ((long)Size.Width * Size.Height > 100_000_000) throw new IOException("Choose a smaller region.");
        using var buffer = new SKBitmap(Size.Width, Size.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(buffer);
        canvas.Clear(SKColors.Black);
        foreach (var t in Tiles)
        {
            using var part = Selection.Crop(source(t.Display), t.Source);
            using var bitmap = Raster.Read(part);
            using var image = SKImage.FromBitmap(bitmap);
            var d = t.Destination;
            canvas.DrawImage(image, new SKRect(d.X, d.Y, d.Right, d.Bottom), new SKSamplingOptions(SKFilterMode.Linear));
        }
        return Raster.Copy(buffer);
    }
}

internal static class Raster
{
    public static SKBitmap Read(Bitmap source)
    {
        var size = source.PixelSize;
        var pixels = new SKBitmap(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var target = new LockedFramebuffer(pixels.GetPixels(), size, pixels.RowBytes,
            new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul, null);
        source.CopyPixels(target);
        return pixels;
    }
    public static Bitmap Copy(SKBitmap pixels) => new(pixels.ColorType == SKColorType.Rgba8888 ? PixelFormat.Rgba8888 : PixelFormat.Bgra8888,
        AlphaFormat.Premul, pixels.GetPixels(),
        new PixelSize(pixels.Width, pixels.Height), new Vector(96, 96), pixels.RowBytes);
}

internal sealed class DesktopPick : IDisposable
{
    private sealed record Surface(Screen Screen, nint Display, Bitmap Image, Candidate[]? Windows)
    {
        internal PixelRect Bounds { get; } = Screen.Bounds;
        internal double Scaling { get; } = Screen.Scaling;
    }
    private readonly List<Surface> surfaces = [];
    private readonly List<Selection> overlays = [];
    private readonly List<Window> backdrops = [];
    private readonly TaskCompletionSource<bool> completed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal FramePlan? Plan { get; private set; }
    internal Candidate? Window { get; private set; }
    internal nint Display { get; private set; }
    private bool list;
    private PixelRect? selectedRegion;
    internal DisplayMap[] Maps => surfaces.Select(s => new DisplayMap(s.Display, s.Bounds, s.Image.PixelSize)).ToArray();
    internal Bitmap Compose() => Plan!.Compose(id => surfaces.First(s => s.Display == id).Image);

    public async Task Load(IEnumerable<Screen> screens, bool windows, bool testing)
    {
        async Task<Surface> ReadScreen(Screen screen)
        {
            var id = PlatformCapture.DisplayAt(screen.Bounds.Center);
            if (id == 0) throw new IOException("The display configuration changed.");
#if WINDOWS
            var frame = await PlatformCapture.Take(id);
#else
            var frame = await PlatformCapture.TakeDisplay(id, excludeSelf: !testing);
#endif
            try
            {
                var candidates = windows ? (await PlatformCapture.Windows(id, screen, frame.PixelSize))
                    .Where(w => testing ? w.Pid == Environment.ProcessId : w.Pid != Environment.ProcessId).ToArray() : null;
                return new Surface(screen, id, frame, candidates);
            }
            catch { frame.Dispose(); throw; }
        }
        if (OperatingSystem.IsMacOS() && !windows)
        {
            // A focus change can dismiss menus on any display. Finish all screens
            // before activating a window and keep their original order for Repeat.
            var pending = screens.Select(ReadScreen).ToArray();
            try { surfaces.AddRange(await Task.WhenAll(pending)); }
            catch
            {
                foreach (var task in pending)
                    if (task.IsCompletedSuccessfully) task.Result.Image.Dispose();
                throw;
            }
        }
        else foreach (var screen in screens) surfaces.Add(await ReadScreen(screen));
    }

    internal void ValidateScreens(IReadOnlyList<Screen> screens)
    {
        if (screens.Count != surfaces.Count || surfaces.Any(s => !screens.Any(screen =>
            screen.Bounds == s.Bounds && screen.Scaling == s.Scaling &&
            PlatformCapture.DisplayAt(screen.Bounds.Center) == s.Display)))
            throw new IOException("The display configuration changed.");
    }

#if !WINDOWS
    internal void ShowBehindMenu(Action dismiss)
    {
        foreach (var surface in surfaces)
        {
            var window = new Window
            {
                Title = $"Quishot selection {(uint)surface.Display}",
                WindowDecorations = WindowDecorations.None, CanResize = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Position = surface.Bounds.Position, Width = surface.Bounds.Width, Height = surface.Bounds.Height,
                ShowActivated = false, ShowInTaskbar = false, Topmost = true,
                Content = new Image { Source = surface.Image, Stretch = Stretch.Fill }
            };
            window.PointerPressed += (_, _) => dismiss();
            backdrops.Add(window);
            window.Show();
            PlatformCapture.PresentPicker((uint)surface.Display);
        }
    }
#endif

    internal void HideBackdrops()
    {
        foreach (var window in backdrops) window.Close();
        backdrops.Clear();
    }

    public void Complete(Selection origin, PixelRect? region, Candidate? target = null, bool showList = false)
    {
        if (completed.Task.IsCompleted) return;
        Display = origin.Display;
        Window = target;
        list = showList;
        selectedRegion = region;
        completed.TrySetResult(true);
        // A very fast drag can finish before ScreenCaptureKit returns its frame.
        // Remove all shading now, even if mapping the selection has to wait.
        if (OperatingSystem.IsMacOS() && overlays.Any(o => !o.FrameReady))
            foreach (var overlay in overlays) if (overlay.IsVisible) overlay.Hide();
    }

    public void Highlight(PixelRect? global)
    {
        foreach (var overlay in overlays) overlay.Highlight(global);
    }

#if !WINDOWS
    internal async Task<bool> PickRegion(Screen[] screens, bool textOnly)
    {
        // Only use this path when the native filter excludes our own overlays.
        // Keep the drag in desktop coordinates until every native frame is available.
        try
        {
            foreach (var screen in screens)
            {
                var id = PlatformCapture.DisplayAt(screen.Bounds.Center);
                if (id == 0) throw new IOException("The display configuration changed.");
                var overlay = new Selection(screen, id, null, null, this, textOnly: textOnly);
                overlays.Add(overlay);
                _ = overlay.Pick();
            }
            var frames = await Task.WhenAll(overlays.Select(async (overlay, index) =>
            {
                var frame = await PlatformCapture.TakeDisplay(overlay.Display, excludeSelf: true);
                var surface = new Surface(screens[index], overlay.Display, frame, null);
                surfaces.Add(surface); // Dispose even if another display fails.
                if (overlay.IsVisible) overlay.Freeze(frame);
                return surface;
            }));
            // Keep the original monitor order for Repeat Region.
            surfaces.Clear();
            surfaces.AddRange(frames);
            await completed.Task;
            if (selectedRegion == null) return false;
            Plan = FramePlan.Map(selectedRegion.Value, Maps);
            return true;
        }
        finally { foreach (var overlay in overlays) overlay.Close(); }
    }
#endif

    public async Task<bool> Pick(Scope mode, bool highlight, bool textOnly, FramePlan? repeat = null)
    {
        if (repeat != null) { Plan = repeat; Display = (nint)repeat.Tiles[0].Display; return true; }
        list = mode == Scope.App && !highlight;
        if (!list)
        {
            try
            {
                foreach (var surface in surfaces)
                {
                    var overlay = new Selection(surface.Screen, surface.Display, surface.Image, surface.Windows,
                        this, mode, highlight, textOnly);
                    overlays.Add(overlay);
                    _ = overlay.Pick();
                }
                await completed.Task;
                if (selectedRegion is { } region) Plan = FramePlan.Map(region, Maps);
            }
            finally { foreach (var overlay in overlays) overlay.Close(); }
        }
        if (list)
        {
            var choices = surfaces.SelectMany(s => s.Windows!.Select(w => (s.Display, Item: w)))
                .DistinctBy(p => p.Item.Id).OrderBy(p => p.Item.AppName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(p => p.Item.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();
            if (choices.Length == 0) throw new IOException("No application windows available.");
            var chooser = new ApplicationList(choices.Select(c => c.Item).ToArray());
            var choice = await chooser.Pick();
            if (choice == null) return false;
            Window = choice;
            Display = choices.First(c => c.Item == choice).Display;
        }
        return Window != null || Plan != null;
    }
    public void Dispose()
    {
        HideBackdrops();
        foreach (var surface in surfaces) surface.Image.Dispose();
        surfaces.Clear();
        overlays.Clear();
    }
}

internal sealed partial class ApplicationList : Window
{
    private readonly TaskCompletionSource<Candidate?> result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal ApplicationList(Candidate[] choices)
    {
        InitializeComponent();
        Apps.ItemsSource = choices;
        Apps.SelectionChanged += (_, _) => Heading.Text = $"Choose an app     {Apps.SelectedIndex + 1} / {Apps.ItemCount}";
        Apps.SelectedIndex = 0;
        Closed += (_, _) => result.TrySetResult(null);
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
            if (e.Key == Key.Enter && Apps.SelectedItem is Candidate choice) Accept(choice);
        };
    }
    private void SelectWindow(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton == MouseButton.Left && sender is Control { DataContext: Candidate choice })
            Accept(choice);
    }
    internal void Accept(Candidate choice) { result.TrySetResult(choice); Close(); }
    internal Task<Candidate?> Pick()
    {
        NativeShell.Activate();
        Show();
        Activate();
        Apps.Focus();
        return result.Task;
    }
    private void Dismiss(object? sender, Avalonia.Interactivity.RoutedEventArgs args) => Close();
}
