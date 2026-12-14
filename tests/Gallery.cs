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

    // A private demo desktop. Everything above it is drawn by Quishot itself.
    private static void Wallpaper(DrawingContext dc)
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

    private static BitmapSource Scene(double span, params (Window Window, double X, double Y)[] panels)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(span / 960, span / 960));
            Wallpaper(dc);
            dc.Pop();
            foreach (var (window, x, y) in panels)
            {
                window.UpdateLayout();
                var brush = new VisualBrush(window) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, window.Width, window.Height), Stretch = Stretch.Fill };
                dc.DrawRectangle(brush, null, new Rect((span - window.Width) / 2 + x, (span * Height / Width - window.Height) / 2 + y, window.Width, window.Height));
            }
        }
        var dpi = 96 * Width / span;
        var shot = new RenderTargetBitmap(Width, Height, dpi, dpi, PixelFormats.Pbgra32);
        shot.Render(visual);
        shot.Freeze();
        return shot;
    }

    private static void SaveShot(string name, BitmapSource shot)
    {
        var data = Capture.Png(shot);
        File.WriteAllBytes(Path.Combine(Screens, name + ".png"), data);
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
        var prefs = new Settings { Edit = true, Voice = true, RecordScope = Scope.Window };
        var bar = new CaptureBar(prefs) { CanCopy = true, Quitting = true };
        await ShowPanel(bar);
        var main = Scene(640, (bar, 0, 0));
        SaveShot("capture", main);
        bar.Mode(true);
        await Task.Delay(60);
        SaveShot("record", Scene(640, (bar, 0, 0)));
        bar.Hide();

        var choices = QuickMenu.Actions(false);
        var quick = new QuickMenu(choices, choices.FindIndex(choice => choice.Icon == "text"));
        await ShowPanel(quick);
        SaveShot("quick-menu", Scene(849, (quick, 0, 0)));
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
            var settings = new Preferences(prefs, keys, () => { });
            await ShowPanel(settings);
            SaveShot("settings", Scene(1110, (settings, 0, 0)));
            settings.Close();
        }
        bar.Close();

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

        var feedback = new Feedback("Recording copied", () => { }, () => { });
        await ShowPanel(feedback);
        SaveShot("handoff", Scene(568, (feedback, 0, 0)));
        feedback.Close();
        var screenshot = new Feedback("Screenshot copied", () => { }, () => { }, () => { });
        await ShowPanel(screenshot);
        SaveShot("copy-text", Scene(666, (screenshot, 0, 0)));
        screenshot.Close();
        if (Environment.GetEnvironmentVariable("QUISHOT_SKIP_DESKTOP") != "1") await DesktopScenes();
    }

    private static async Task DesktopScenes()
    {
        var original = Forms.Cursor.Position;
        var area = Forms.Screen.PrimaryScreen!.Bounds;
        var wallpaper = new Image { Source = Capture.LoadImage(Path.Combine(Screens, "capture.png")), Stretch = Stretch.Fill };
        var backdrop = new Window
        {
            Title = "Quishot wallpaper",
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
            SaveShot("pointer", mark);
            File.Delete(file);
            File.Delete(video.Output.Marks[0].Path);
            wallpaper.Source = Scene(960);
            Native.SetWindowPos(hwnd, -1, area.Left + 100, area.Top + 52, 1440, 900, 0x10);
            await Task.Delay(250);
            await RegionScene(Native.Frame(hwnd));
        }
        finally { Forms.Cursor.Position = original; backdrop.Close(); }
    }

    private static async Task RegionScene(RectI rect)
    {
        var picker = new Picker(Scope.Region);
        var bounds = Forms.SystemInformation.VirtualScreen;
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
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                {
                    var crop = new Rect(rect.X - bounds.X, rect.Y - bounds.Y, rect.Width, rect.Height);
                    var brush = new VisualBrush(picker) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = crop, Stretch = Stretch.Fill };
                    dc.DrawRectangle(brush, null, new Rect(0, 0, 1440, 900));
                }
                var shot = new RenderTargetBitmap(Width, Height, 192, 192, PixelFormats.Pbgra32);
                shot.Render(visual);
                shot.Freeze();
                result.TrySetResult(shot);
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
