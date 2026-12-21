using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Quishot;
using Forms = System.Windows.Forms;
using RectI = System.Drawing.Rectangle;

[assembly: System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]

internal static partial class Checks
{
    private static readonly string Dir = Path.GetFullPath("artifacts/proof");
    [STAThread]
    static int Main(string[] args)
    {
        Directory.CreateDirectory(Dir);
        var profile = args.Contains("--security") ? "security-" + Guid.NewGuid().ToString("N")
            : args.Contains("--colors") || args.Contains("--controls") || args.Contains("--quality") ? "isolated-" + Guid.NewGuid().ToString("N")
            : "test-profile";
        Environment.SetEnvironmentVariable("QUISHOT_HOME", Path.GetFullPath(Path.Combine("artifacts", profile)));
        Forms.Application.SetHighDpiMode(Forms.HighDpiMode.PerMonitorV2);
        var app = new App { TestMode = true };
        app.InitializeComponent();
        app.Startup += async (_, _) =>
        {
            try
            {
                await Run(args);
                Console.WriteLine("PASS");
                app.Shutdown(0);
            }
            catch (Exception e) { Console.Error.WriteLine(e); app.Shutdown(1); }
        };
        return app.Run();
    }

    private static void Assert(bool pass, string reason)
    {
        if (!pass) throw new Exception(reason);
        Console.WriteLine("OK  " + reason);
    }

    private static Window Fixture(bool layered = false)
    {
        var area = Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;
        var window = new Window
        {
            Title = "Quishot capture test",
            AllowsTransparency = layered,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            Width = 800,
            Height = 500,
            Topmost = true,
            ShowInTaskbar = false,
            ShowActivated = false,
            Background = new LinearGradientBrush(Color.FromRgb(70, 55, 136), Color.FromRgb(248, 174, 149), 65)
        };
        var sky = new Grid { ClipToBounds = true };
        sky.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = 110,
            Height = 110,
            Fill = new SolidColorBrush(Color.FromRgb(255, 235, 194)),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 96, 175, 0)
        });
        foreach (var (shape, color) in new[]{
            ("M0,280 L120,188 210,254 285,200 470,315 655,217 800,248 800,500 0,500Z", "#875C91"),
            ("M0,229 L176,300 314,257 555,351 800,221 800,500 0,500Z","#564678"),
            ("M0,296 Q142,269 350,399 Q590,310 800,342 L800,500 0,500Z","#2D284B"),
            ("M0,327 Q310,471 550,399 Q680,358 800,398 L800,500 0,500Z","#1D1B36")})
            sky.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse(shape), Fill = (Brush)new BrushConverter().ConvertFromString(color)! });
        window.Content = sky;
        var p = Forms.Cursor.Position;
        Native.Place(window, new RectI(Math.Clamp(p.X - 400, area.Left, area.Right - 800), Math.Clamp(p.Y - 250, area.Top, area.Bottom - 500), 800, 500));
        window.Show();
        return window;
    }

    private static async Task Proof(Window window, string name)
    {
        await Task.Delay(200);
        var bitmap = new RenderTargetBitmap((int)window.Width, (int)window.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(window);
        File.WriteAllBytes(Path.Combine(Dir, name + ".png"), Capture.Png(bitmap));
    }

    private static async Task UIProof()
    {
        var logHome = Path.Combine(Settings.Root, Guid.NewGuid().ToString("N"));
        var log = new SessionLog(logHome, true);
        try { throw new InvalidOperationException("Private fixture content"); }
        catch (Exception error) { log.Fault(error); }
        var next = new SessionLog(logHome, false);
        var previous = File.ReadAllText(Path.Combine(logHome, "session.previous.log"));
        Assert(previous.Contains("unhandled InvalidOperationException") && !previous.Contains("Private fixture content") &&
            File.ReadAllText(Path.Combine(logHome, "session.log")).Contains("no completed exit"),
            "An incomplete session is flagged and exception messages are omitted");
        next.Write("exit-complete code=0");
        _ = new SessionLog(logHome, true);
        Assert(!File.ReadAllText(Path.Combine(logHome, "session.log")).Contains("no completed exit")
            && Directory.GetFiles(logHome).Length == 2, "Only two sessions retained and normal exit recognized");
        _ = new SessionLog(Path.Combine(logHome, "session.log"), false);

        var path = @"Software\QuishotTest-" + Guid.NewGuid().ToString("N");
        try
        {
            var startup = new StartupRegistration(path);
            Assert(!startup.Enabled, "Start with Windows is off by default");
            startup.Enabled = true;
            using (var test = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(path))
                Assert((string?)test!.GetValue("Quishot") == $"\"{Environment.ProcessPath}\" --tray", "Quoted login command uses tray mode");
            startup.Enabled = false;
            Assert(!startup.Enabled, "Start with Windows can be turned back off");
        }
        finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKey(path, false); }
        var window = Fixture();
        var area = Native.Frame(new WindowInteropHelper(window).Handle);
        await Task.Delay(300);
        var prefs = new Settings();
        var bar = new CaptureBar(prefs);
        var panelBody = (Border)bar.Content;
        Assert(PanelWindow.Shadow == 0 && panelBody.Effect == null &&
            panelBody.Background is SolidColorBrush barBg && barBg.Color == Color.FromRgb(0, 0, 0) &&
            panelBody.BorderBrush is SolidColorBrush barRim && barRim.Color == Color.FromArgb(0x40, 255, 255, 255),
            "Capture bar uses flat Black theme with crisp white floating outline and no drop shadow");
        bar.Present(area);
        await Proof(bar, "capture-bar");
        bar.Mode(true);
        await Proof(bar, "record-bar");
        var previousHeight = bar.Height;
        bar.ShowUpdate(new ReleaseResult("v0.6.1"));
        await Proof(bar, "available-update");
        Assert(bar.Height > previousHeight && Descendants(bar).OfType<Button>().Any(b =>
            b.IsVisible && b.Content is string text && text.Contains("v0.6.1")), "New release has a quiet link");
        bar.ShowUpdate(new ReleaseResult(null));
        Assert(bar.Height == previousHeight, "No empty update row on the current release");
        bar.Hide();
        var screen = Forms.Screen.FromRectangle(area).WorkingArea;
        foreach (bool recording in new[] { false, true })
        {
            var tray = new TrayMenu(prefs, recording, false);
            TrayAction? action = null;
            tray.Selected += choice => action = choice;
            tray.ShowAt(new System.Drawing.Point(screen.Right - 8, screen.Bottom - 8));
            await Task.Delay(120);
            var frame = Native.Frame(new WindowInteropHelper(tray).Handle);
            Assert(screen.Contains(RectI.Inflate(frame, -PanelWindow.Shadow, -PanelWindow.Shadow)), "Tray menu fits above the taskbar");
            var buttons = Descendants(tray).OfType<Button>().ToDictionary(System.Windows.Automation.AutomationProperties.GetName);
            Assert(buttons.ContainsKey("Stop recording") == recording && buttons["Settings"].IsEnabled == !recording,
                "Tray commands match recording state");
            Assert(!buttons["Copy details for agent"].IsEnabled, "Tray disables handoff before a capture");
            buttons["Quick menu"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(!tray.IsVisible && action == TrayAction.Quick, "Tray closes and dispatches the selected command");
        }
        using (var keys = new Hotkeys(bar, prefs))
        {
            Console.WriteLine("Conflicts: " + string.Join(", ", keys.Failed));
            bool forgotten = false;
            var settings = new Preferences(prefs, keys, () => { }, () => forgotten = true,
                () => Task.FromResult(new ReleaseResult("v0.6.1")));
            settings.Present(screen);
            Assert(Descendants(settings).OfType<TextBlock>().Any(t => t.Text == "v" + ReleaseCheck.AppVersion(typeof(App).Assembly)),
                "Settings shows the installed version without the commit hash");
            int index = 0;
            foreach (var name in new[] { "settings", "settings-capture", "shortcuts" })
            {
                settings.SelectTab(index++);
                await Proof(settings, name);
                foreach (var button in Descendants(settings).OfType<Button>().Where(b => b.IsVisible))
                {
                    var p = button.TranslatePoint(new Point(button.ActualWidth, button.ActualHeight), settings);
                    if (p.X > settings.ActualWidth - PanelWindow.Shadow || p.Y > settings.ActualHeight - PanelWindow.Shadow)
                        throw new Exception($"Button overflow on {name} at {p}");
                }
                Assert(!Descendants(settings).OfType<TextBlock>().Any(t => t.IsVisible && t.ActualHeight < 1),
                    $"Settings page {name} fits the panel");
            }
            settings.SelectTab(0);
            settings.UpdateLayout();
            var polling = Descendants(settings).OfType<Switch>().Single(b =>
                Descendants(b).OfType<TextBlock>().Any(t => t.Text == "Check for updates automatically"));
            polling.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(!Settings.Load().AutomaticUpdates, "Automatic check opt-out survives restart");
            settings.SelectTab(1);
            settings.UpdateLayout();
            var check = Descendants(settings).OfType<Button>().Single(b =>
                System.Windows.Automation.AutomationProperties.GetName(b) == "Check for updates");
            check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(check.Content is string updated && updated.Contains("View update"), "Manual check offers release details");
            foreach (var toggle in Descendants(settings).OfType<Switch>().Where(t => t.IsVisible).ToList())
                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var saved = Settings.Load();
            Assert(forgotten && !saved.RememberRegion && saved.Privacy && !saved.HighlightWindows && !saved.IncludeVideo && !saved.SaveScreenshots,
                "Capture settings persist and disabling region memory clears the selection");
            Assert(!QuickMenu.Actions(false, saved.RememberRegion).Any(c => c.Action == Command.Repeat), "Repeat leaves quick menu when disabled");
            settings.SelectTab(2);
            settings.UpdateLayout();
            Assert(!Descendants(settings).OfType<Button>().Single(b =>
                System.Windows.Automation.AutomationProperties.GetName(b) == "Change shortcut for Repeat last region").IsEnabled,
                "Repeat shortcut follows region memory");
            settings.Close();
        }
        // Keep the physical pointer from hovering a row during the proof delay.
        // This test drives the wheel directly, starting from Region.
        var quick = new QuickMenu(QuickMenu.Actions(false)) { IsHitTestVisible = false };
        quick.Present(screen);
        await Proof(quick, "quick-menu");
        quick.Wheel(-120);
        quick.Wheel(-120);
        Assert(quick.Index == 2, "Wheel moves selection to App");
        quick.Wheel(360);
        Assert(quick.Index == QuickMenu.Actions(false).Count - 1 && QuickMenu.Actions(false)[quick.Index] == QuickMenu.SettingsItem,
            "Wheel wraps to the separate Settings row");
        quick.Wheel(120);
        Assert(QuickMenu.Actions(false)[quick.Index].Action == Command.PinLast, "Pin last screenshot above Settings");
        quick.Wheel(120);
        Assert(QuickMenu.Actions(false)[quick.Index].Action == Command.EditLast, "Edit last screenshot above Pin");
        quick.Wheel(120);
        Assert(QuickMenu.Actions(false)[quick.Index].Action == Command.Text, "Copy text above Edit");
        quick.Close();
        var toast = new Feedback("Screenshot copied", () => { }, () => { }, () => { }, () => { }, () => { });
        toast.Present(screen);
        await Proof(toast, "feedback");
        toast.Close();
        await Task.Delay(200);
        var shot = Native.Pixels(area);
        var editor = new Editor(shot, Forms.Screen.FromRectangle(area).WorkingArea);
        editor.Present(Forms.Screen.FromRectangle(area).WorkingArea);
        var canvas = editor.Canvas;
        canvas.Begin(new Point(395, 105));
        canvas.Move(new Point(548, 150));
        canvas.End();
        canvas.Begin(new Point(497, 79), System.Windows.Input.MouseButton.Right);
        canvas.Move(new Point(640, 222));
        canvas.End();
        Assert(canvas.Tool == Tool.Arrow, "Right-drag preserves the left arrow tool");
        canvas.Tool = Tool.Step;
        canvas.Begin(new Point(366, 99));
        canvas.End();
        canvas.Undo();
        canvas.Redo();
        await Proof(editor, "editor");
        File.WriteAllBytes(Path.Combine(Dir, "annotated.png"), Capture.Png(canvas.Flatten()));
        editor.Close();
        bar.Quitting = true;
        bar.Close();
        window.Close();
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject item)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(item); ++i)
        {
            var child = VisualTreeHelper.GetChild(item, i);
            yield return child;
            foreach (var next in Descendants(child)) yield return next;
        }
    }

    private static async Task Run(string[] args)
    {
        if (args.Contains("--pointer")) { await PointerChecks(); return; }
        if (args.Contains("--quality")) { await QualityChecks(); return; }
        if (args.Contains("--controls")) { await ControlsCheck(); return; }
        if (args.Contains("--colors")) { await ColorChecks(); return; }
        if (args.Contains("--security")) { SecurityChecks(); return; }
        if (args.Contains("--gallery")) { await Gallery(); return; }
        if (args.Contains("--demo-video")) { await DemoVideo(); return; }
        if (args.Contains("--ocr")) { await OcrChecks(); return; }
        if (args.Contains("--contrast")) { await ContrastChecks(); return; }
        if (args.Contains("--demo")) { await DemoChecks(); return; }
        if (args.Contains("--ui")) { await UIProof(); return; }
        if (args.Contains("--package")) { await Package(); return; }
        if (args.Contains("--package-demo")) { await Package(demoOnly: true); return; }
        if (args.Contains("--workflows")) { await Package(workflows: true); return; }
        if (args.Contains("--region-lifetime")) { await Package(regionLifetime: true); return; }
        if (args.Contains("--app-picker")) { await Package(appPicker: true); return; }
        if (args.Contains("--popup")) { await Package(popup: true); return; }
        if (args.Contains("--pins")) { await Package(pins: true); return; }
        if (args.Contains("--sources")) { await Sources(); return; }
        var window = Fixture();
        await Task.Delay(450);
        var hwnd = new WindowInteropHelper(window).Handle;
        var bounds = Native.Frame(hwnd);
        var target = new Target(Scope.Window, bounds, hwnd);
        Console.WriteLine($"Window {bounds} · cursor {Forms.Cursor.Position} · inputs {Recording.Mics().Count}");
        if (args.Contains("--mic"))
        {
            var mic = Path.Combine(Dir, $"mic-check-{Guid.NewGuid():N}.mp4");
            try
            {
                using var clip = new Recording(target, mic, true, null);
                await clip.Start();
                double peak = 0;
                for (int i = 0; i < 30; i++) { await Task.Delay(95); peak = Math.Max(peak, clip.Peak); }
                clip.Stop();
                await clip.Finished.WaitAsync(TimeSpan.FromSeconds(8));
                Console.WriteLine("Peak " + peak);
                Probe(mic, true);
            }
            finally { File.Delete(mic); Console.WriteLine("Microphone test deleted: " + !File.Exists(mic)); }
            return;
        }
        var still = await WindowShot.Take(target);
        File.WriteAllBytes(Path.Combine(Dir, "window.png"), Capture.Png(still));
        Assert(Math.Abs(still.PixelWidth - bounds.Width) < 4, "Window screenshot size");
        Assert(IsSun(still, 570, 150), "Window contains the expected pixels");
        var region = new Target(Scope.Region, RectI.Inflate(bounds, -48, -48));
        var crop = Native.Pixels(region.Bounds);
        File.WriteAllBytes(Path.Combine(Dir, "region.png"), Capture.Png(crop));
        Assert(crop.PixelWidth == bounds.Width - 96, "Region screenshot size");
        Assert(IsSun(crop, 522, 102), "Region contains the expected pixels");
        var oldCursor = Forms.Cursor.Position;
        var testCursor = new System.Drawing.Point(bounds.Left + 525, bounds.Top + 175);
        Forms.Cursor.Position = testCursor;
        try
        {
            foreach (var subject in new[] { target, region })
            {
                var path = Path.Combine(Dir, subject.Scope + ".mp4");
                // These fixtures use fixed names. Clear both test outputs so a
                // repeat run exercises the same create-only path as a new capture.
                File.Delete(path);
                var brief = Path.ChangeExtension(path, ".txt");
                File.Delete(brief);
                using var video = new Recording(subject, path, false, null);
                await video.Start();
                await Task.Delay(750);
                Console.WriteLine("cursor " + Forms.Cursor.Position); await video.MarkAsync();
                await Task.Delay(750);
                video.Stop();
                await video.Finished.WaitAsync(TimeSpan.FromSeconds(10));
                var output = video.Output;
                output.SaveBrief();
                Assert(File.ReadAllText(brief) == output.Brief(), "Saved brief matches this recording");
                Console.WriteLine(output.Brief());
                Assert(File.Exists(output.Marks!.Single().Path), "Marked PNG");
                Probe(path, false);
            }
        }
        finally { if (Forms.Cursor.Position == testCursor) Forms.Cursor.Position = oldCursor; }
        window.Close();
    }

    private static void Probe(string path, bool audio)
    {
        var start = new System.Diagnostics.ProcessStartInfo("ffprobe") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
        foreach (var arg in new[] { "-v", "error", "-show_entries", "stream=codec_name,width,height,duration", "-of", "csv=p=0", path }) start.ArgumentList.Add(arg);
        using var probe = System.Diagnostics.Process.Start(start)!;
        var data = probe.StandardOutput.ReadToEnd();
        probe.WaitForExit();
        Console.WriteLine(data);
        Assert(probe.ExitCode == 0 && data.Contains("h264") && data.Contains("aac") == audio, "H.264 and requested audio tracks");
    }
}
