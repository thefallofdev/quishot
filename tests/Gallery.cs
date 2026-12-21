using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Quishot;
using Forms = System.Windows.Forms;
using RectI = System.Drawing.Rectangle;
using PointI = System.Drawing.Point;

internal static partial class Checks
{
    private const int Width = 2880, Height = 1800;
    private static readonly string Screens = Path.GetFullPath("docs/screenshots");

    private static BitmapSource Scene(double span, params (Window Window, double X, double Y)[] panels)
    {
        var brushes = new List<VisualBrush>(panels.Length);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(span / 960, span / 960));
            DemoBackdrop.Wallpaper(dc);
            dc.Pop();
            foreach (var (window, x, y) in panels)
            {
                window.UpdateLayout();
                var brush = new VisualBrush(window) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, window.Width, window.Height), Stretch = Stretch.Fill };
                brushes.Add(brush);
                dc.DrawRectangle(brush, null, new Rect((span - window.Width) / 2 + x, (span * Height / Width - window.Height) / 2 + y, window.Width, window.Height));
            }
        }
        var dpi = 96 * Width / span;
        var shot = new RenderTargetBitmap(Width, Height, dpi, dpi, PixelFormats.Pbgra32);
        shot.Render(visual);
        foreach (var brush in brushes) brush.Visual = null;
        shot.Freeze();
        return shot;
    }

    private static void SaveShot(string name, BitmapSource shot)
    {
        var data = Capture.Png(shot);
        var path = Path.Combine(Screens, name + ".png");
        if (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(data))
            File.WriteAllBytes(path, data);
        Console.WriteLine($"{name} {shot.PixelWidth} × {shot.PixelHeight} ({data.Length} bytes)");
    }

    private static async Task ShowPanel(Window window)
    {
        // Display mode snaps glyphs to the monitor's pixel grid. Use WPF's
        // scalable font metrics for the higher DPI of the PNG surface.
        TextOptions.SetTextFormattingMode(window, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(window, TextRenderingMode.Grayscale);
        window.ShowActivated = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = Forms.SystemInformation.VirtualScreen.Left - 3000;
        window.Top = 200;
        window.Show();
        await Task.Delay(100);
        window.UpdateLayout();
    }

    private static async Task Gallery()
    {
        Directory.CreateDirectory(Screens);
        var prefs = new Settings { Edit = true, Voice = true, RecordScope = Scope.Window, DemoBackground = true, SmoothPointer = true };
        var bar = new CaptureBar(prefs) { CanCopy = true, Quitting = true };
        await ShowPanel(bar);
        var main = Scene(640, (bar, 0, 0));
        SaveShot("capture", main);
        bar.Mode(true);
        await Task.Delay(60);
        SaveShot("record", Scene(640, (bar, 0, 0)));
        bar.Hide();

        var choices = QuickMenu.Actions(false);
        var quick = new QuickMenu(choices, choices.FindIndex(choice => choice.Action == Command.EditLast));
        await ShowPanel(quick);
        SaveShot("quick-menu", Scene(1120, (quick, 0, 0)));
        quick.Close();

        var apps = new QuickMenu(new List<Choice> {
            new("Code","App",Subtitle:"App.xaml  —  Quishot"),
            new("Explorer","App",Subtitle:"Pictures"),
            new("Notes","App",Subtitle:"Feedback for the next build"),
            new("Photos","App",Subtitle:"Peach & lavender.png"),
            new("Terminal","App",Subtitle:"dotnet build")
        }, 2, true);
        await ShowPanel(apps);
        SaveShot("apps", Scene(736, (apps, 0, 0)));
        apps.Close();

        using (var keys = new Hotkeys(bar, prefs))
        {
            keys.Failed.Clear();
            var settings = new Preferences(prefs, keys, () => { });
            await ShowPanel(settings);
            int i = 0;
            foreach (var page in new[] { "settings", "settings-capture", "shortcuts" })
            {
                settings.SelectTab(i++);
                await Task.Delay(70);
                SaveShot(page, Scene(1220, (settings, 0, 0)));
            }
            settings.Close();
        }
        bar.Close();

        var tray = new TrayMenu(prefs, false, true);
        await ShowPanel(tray);
        SaveShot("tray", Scene(644, (tray, 0, 0)));
        tray.Close();

        var edit = new Editor(main, new RectI(0, 0, 1200, 810));
        await ShowPanel(edit);
        var ink = edit.Canvas;
        ink.Begin(new Point(815, 1590));
        ink.Move(new Point(655, 1305));
        ink.End();
        ink.Begin(new Point(1884, 610), MouseButton.Right);
        ink.Move(new Point(2292, 1038));
        ink.End();
        ink.Tool = Tool.Step;
        ink.Begin(new Point(855, 1634));
        ink.End();
        ink.Begin(new Point(2344, 569));
        ink.End();
        await Task.Delay(80);
        SaveShot("editor", Scene(1216, (edit, 0, 0)));
        edit.Close();

        var sample = Raster(OcrContent(true, 26, "Deploy preview    /    atlas\r\n\r\nContact     robin@example.org\r\nStatus       Awaiting review"), 720, 305);
        var review = new Editor(sample, new RectI(0, 0, 1440, 900), privacy: true);
        await ShowPanel(review);
        review.Canvas.Begin(new Point(277, 148));
        review.Canvas.Move(new Point(550, 191));
        review.Canvas.End();
        await Task.Delay(70);
        SaveShot("privacy", Scene(978, (review, 0, 0)));
        review.Close();

        var feedback = new Feedback("Recording copied", () => { }, () => { });
        await ShowPanel(feedback);
        SaveShot("handoff", Scene(568, (feedback, 0, 0)));
        feedback.Close();
        var screenshot = new Feedback("Screenshot copied", () => { }, () => { }, () => { }, () => { }, () => { });
        await ShowPanel(screenshot);
        SaveShot("copy-text", Scene(666, (screenshot, 0, 0)));
        screenshot.Close();
        if (Environment.GetEnvironmentVariable("QUISHOT_SKIP_DESKTOP") != "1")
        {
            await DesktopScenes();
            await DemoScene();
            await PinScene();
        }
    }

    private static async Task PinScene()
    {
        var original = Forms.Cursor.Position;
        var sample = Fixture();
        try
        {
            var handle = new WindowInteropHelper(sample).Handle;
            var image = await WindowShot.Take(new Target(Scope.Window, Native.Frame(handle), handle));
            sample.Close();
            var pin = new PinnedScreenshot(image);
            var choices = QuickMenu.Actions(false);
            var quick = new QuickMenu(choices, choices.FindIndex(choice => choice.Action == Command.PinLast));
            try
            {
                pin.Open(Forms.Screen.PrimaryScreen!.WorkingArea, 0);
                var frame = Native.Frame(new WindowInteropHelper(pin).Handle);
                Forms.Cursor.Position = new PointI(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2);
                await ShowPanel(quick);
                SaveShot("pin", Scene(1270, (quick, -435, 0), (pin, 145, 0)));
            }
            finally { quick.Close(); pin.Close(); }
        }
        finally
        {
            if (sample.IsVisible) sample.Close();
            Forms.Cursor.Position = original;
        }
    }

    private static async Task DemoScene()
    {
        var window = Fixture(layered: true);
        var landscape = (FrameworkElement)window.Content;
        window.Content = null;
        landscape.Width = 800;
        landscape.Height = 500;
        window.Content = new Viewbox { Child = landscape };
        var area = Forms.Screen.PrimaryScreen!.Bounds;
        var hwnd = new WindowInteropHelper(window).Handle;
        window.MinWidth = 2304;
        window.MinHeight = 1440;
        Native.SetWindowPos(hwnd, -1, area.Left, area.Top, 2304, 1440, 0x10);
        await Task.Delay(300);
        var rect = Native.Frame(hwnd);
        string file = Capture.NewPath(Settings.Root, "mp4");
        try
        {
            var cursor = new PointI(rect.Left + 1515, rect.Top + 610);
            using var demo = new Recording(new Target(Scope.Window, rect, hwnd), file, false, null,
                () => cursor, demoBackground: true, smoothPointer: true);
            await demo.Start();
            await Task.Delay(650);
            await demo.MarkAsync();
            demo.Stop();
            await demo.Finished.WaitAsync(TimeSpan.FromSeconds(8));
            var image = Capture.LoadImage(demo.Output.Marks![0].Path);
            Assert(Pixel(image, 2350, 1480) != 0, "Complete demo window rendered");
            SaveShot("demo", image);
        }
        finally
        {
            window.Close();
            File.Delete(file);
            File.Delete(Path.ChangeExtension(file, null) + " - 01.png");
        }
    }

    private static async Task DesktopScenes()
    {
        var original = Forms.Cursor.Position;
        var area = Forms.Screen.PrimaryScreen!.Bounds;
        var wallpaper = new Image { Source = Capture.LoadImage(Path.Combine(Screens, "capture.png")), Stretch = Stretch.Fill };
        var backdrop = new Window
        {
            Title = "Quishot wallpaper",
            AllowsTransparency = true,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            Width = 1280,
            Height = 800,
            Content = wallpaper
        };
        Native.Place(backdrop, area);
        backdrop.Show();
        await Task.Delay(300);
        var hwnd = new WindowInteropHelper(backdrop).Handle;
        // Preserve the 16:10 recording surface on smaller desktops. WPF
        // otherwise caps the window at the current display's track size.
        backdrop.MinWidth = 2304;
        backdrop.MinHeight = 1440;
        Native.SetWindowPos(hwnd, -1, area.Left, area.Top, 2304, 1440, 0x10);
        await Task.Delay(160);
        var rect = Native.Frame(hwnd);
        var cursor = new PointI(rect.Left + 530, rect.Top + 993);
        try
        {
            Forms.Cursor.Position = cursor;
            var file = Capture.NewPath(Settings.Root, "mp4");
            using var video = new Recording(new Target(Scope.Window, rect, hwnd), file, false, null);
            await video.Start();
            var controls = new RecordingBar(video, new Settings(), async () => await video.MarkAsync(), video.Stop);
            await ShowPanel(controls);
            await Task.Delay(1100);
            await video.MarkAsync();
            controls.Marked(1);
            var mark = Capture.LoadImage(video.Output.Marks![0].Path);
            var quick = new QuickMenu(QuickMenu.Actions(true));
            await ShowPanel(quick);
            SaveShot("recording", Scene(530, (controls, 0, -72), (quick, 0, 40)));
            quick.Close();
            video.Stop();
            await video.Finished.WaitAsync(TimeSpan.FromSeconds(8));
            controls.Close();
            // Keep a true, unscaled frame from the encoder as a separate example.
            Assert(Pixel(mark, 2250, 1390) != 0, "Complete pointer example rendered");
            SaveShot("pointer", mark);
            File.Delete(file);
            File.Delete(video.Output.Marks[0].Path);
            backdrop.MinWidth = backdrop.MinHeight = 0;
            wallpaper.Source = Scene(960);
            Native.SetWindowPos(hwnd, -1, area.Left + 100, area.Top + 52, 1440, 900, 0x10);
            await Task.Delay(250);
            await RegionScene(Native.Frame(hwnd));
            await WindowScene(Native.Frame(hwnd));
        }
        finally { Forms.Cursor.Position = original; backdrop.Close(); }
    }

    private static async Task WindowScene(RectI rect)
    {
        var view = Fixture();
        var handle = new WindowInteropHelper(view).Handle;
        try
        {
            Native.Place(view, rect);
            Forms.Cursor.Position = new PointI(rect.Left + 690, rect.Top + 315);
            await Task.Delay(220);
            if (WindowFromPoint(Forms.Cursor.Position) != handle) throw new Exception("Sample window obscured");
            foreach (var scope in new[] { Scope.Window, Scope.App })
            {
                var target = new Target(scope, Native.Frame(handle), handle);
                var picker = new Picker(scope, candidates: [(target, "Alpine dusk")]);
                TextOptions.SetTextFormattingMode(picker, TextFormattingMode.Ideal);
                picker.Show();
                await Task.Delay(250);
                SaveShot(scope == Scope.App ? "app-hover" : "window", PickerImage(picker, rect));
                picker.Close();
            }
        }
        finally { view.Close(); }
    }

    private static BitmapSource PickerImage(Picker picker, RectI rect)
    {
        var bounds = Forms.SystemInformation.VirtualScreen;
        var visual = new DrawingVisual();
        VisualBrush brush;
        using (var dc = visual.RenderOpen())
        {
            var crop = new Rect(rect.X - bounds.X, rect.Y - bounds.Y, rect.Width, rect.Height);
            brush = new VisualBrush(picker) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = crop, Stretch = Stretch.Fill };
            dc.DrawRectangle(brush, null, new Rect(0, 0, 1440, 900));
        }
        var shot = new RenderTargetBitmap(Width, Height, 192, 192, PixelFormats.Pbgra32);
        shot.Render(visual);
        brush.Visual = null;
        shot.Freeze();
        return shot;
    }

    private static async Task RegionScene(RectI rect)
    {
        var picker = new Picker(Scope.Region);
        TextOptions.SetTextFormattingMode(picker, TextFormattingMode.Ideal);
        var result = new TaskCompletionSource<BitmapSource>();
        picker.Loaded += async (_, _) =>
        {
            bool pressed = false;
            try
            {
                await Task.Delay(140);
                var start = new PointI(rect.X + 242, rect.Y + 165);
                Forms.Cursor.Position = start;
                if (WindowFromPoint(start) != new WindowInteropHelper(picker).Handle)
                    throw new Exception("The region picker must be visible");
                mouse_event(2, 0, 0, 0, 0);
                pressed = true;
                await Task.Delay(80);
                Forms.Cursor.Position = new PointI(start.X + 916, start.Y + 526);
                await Task.Delay(130);
                result.TrySetResult(PickerImage(picker, rect));
            }
            catch (Exception ex) { result.TrySetException(ex); }
            finally
            {
                if (pressed) mouse_event(4, 0, 0, 0, 0);
                if (picker.IsVisible) picker.Close();
            }
        };
        picker.ShowDialog();
        SaveShot("region", await result.Task.WaitAsync(TimeSpan.FromSeconds(4)));
    }
}
