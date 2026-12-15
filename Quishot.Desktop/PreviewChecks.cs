using System.IO.Compression;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;

namespace Quishot.Desktop;

// Explicit developer checks run inside the packaged app so macOS authorizes
// the same application that the user launches. Never persist the desktop.
internal sealed partial class MainWindow
{
    private bool checkingPattern;
    internal void RunChecks(IClassicDesktopStyleApplicationLifetime lifetime, string checkMode)
    {
        var output = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "QuishotPreview", "checks", Guid.NewGuid().ToString("N"));
        folder = Path.Combine(output, "captures");
        Directory.CreateDirectory(output);
        var log = Path.Combine(output, "result.txt");
        void Log(string line) => File.AppendAllText(log, line + Environment.NewLine);
        void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException(label);
            Log("PASS " + label);
        }
        void RenderAt(string name, double scale, bool measure = false)
        {
            var size = PixelSize.FromSize(Bounds.Size, scale);
            using var image = new RenderTargetBitmap(size, new Vector(96 * scale, 96 * scale));
            image.Render(this);
            image.Save(Path.Combine(output, name + ".png"), PngBitmapEncoderOptions.Default);
            if (measure) CheckButtonPixels(image, scale, Log);
        }
        void RenderPanel(string name) => RenderAt(name, 2);
        Opened += CheckOnce;
        async void CheckOnce(object? sender, EventArgs e)
        {
            Opened -= CheckOnce;
            try
            {
                await Task.Delay(500);
                var screen = Screens.ScreenFromWindow(this)!;
                Log($"Panel {Bounds.Size}, display {screen.Bounds}, scaling {screen.Scaling}, desktop {DesktopScaling}");
                RenderPanel("panel");
                Check(Bounds.Height is > 160 and < 320, "Panel has expected size");
                var display = PlatformCapture.Display(this);
                Check(display != 0, "Resolved active display");
                if (checkMode == "--check-finish") await CheckFinish(screen, display, Log, Check);
                else if (checkMode == "--check-freeze") await CheckFreeze(lifetime, output, Check);
                else if (checkMode == "--check-speed")
                {
                    settingsRoot = Path.Combine(output, "speed-settings");
                    var isolated = new PreviewPreferences { Folder = folder };
                    isolated.Keys[BarAction.Quick] = default;
                    Check(isolated.Save(settingsRoot), "Isolated timing profile");
                    StartSession();
                    HidePanel();
                    for (int i = 0; i < 6; i++)
                    {
                        var opening = System.Diagnostics.Stopwatch.StartNew();
                        var invocation = ToggleQuick();
                        await WaitForPalette();
                        Log($"Quick {i + 1}: visible {opening.ElapsedMilliseconds} ms");
                        await Task.Delay(120);
                        var quick = palette ?? throw new IOException("Quick menu missing");
                        var watch = System.Diagnostics.Stopwatch.StartNew();
                        quick.AcceptCurrent();
                        Selection? picker;
                        do
                        {
                            await Task.Delay(4);
                            picker = lifetime.Windows.OfType<Selection>().FirstOrDefault(w => w.IsVisible);
                        } while (picker == null && watch.ElapsedMilliseconds < 5000);
                        if (picker == null || quick.Selected != BarAction.Region) throw new IOException("Region picker missing");
                        var shown = watch.ElapsedMilliseconds;
                        var tick = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
                        picker.RequestAnimationFrame(_ => tick.TrySetResult(watch.ElapsedMilliseconds));
                        var next = await tick.Task.WaitAsync(TimeSpan.FromSeconds(2));
                        while (!picker.FrameReady && watch.ElapsedMilliseconds < 5000) await Task.Delay(4);
                        if (!picker.FrameReady) throw new IOException("Missing backdrop");
                        Log($"Region {i + 1}: visible {shown} ms, next animation frame {next} ms, frozen {watch.ElapsedMilliseconds} ms");
                        await Task.Delay(120);
                        picker.Close();
                        await invocation;
                        await Task.Delay(200);
                    }
                    Check(!Directory.Exists(folder), "Cancelled before saving");
#if !WINDOWS
                    // Compare the same quiet area before and during selection in memory.
                    // Release the drag before the first frame callback can run.
                    using var reference = await PlatformCapture.TakeDisplay(display, true);
                    using var desktop = new DesktopPick();
                    var selection = desktop.PickRegion([screen], false);
                    var early = lifetime.Windows.OfType<Selection>().Single();
                    Check(!early.FrameReady, "Drag starts before freeze");
                    early.Press(new Point(340, 300));
                    early.Release(new Point(140, 160));
                    Check(await selection, "Fast reverse drag accepted");
                    var expected = FramePlan.Map(new PixelRect(screen.Bounds.X + 140, screen.Bounds.Y + 160, 200, 140),
                        [new DisplayMap(display, screen.Bounds, reference.PixelSize)]);
                    Check(desktop.Plan!.Tiles.Single() == expected.Tiles.Single(), "Early drag mapped to native pixels");
                    using var before = Selection.Crop(reference, expected.Tiles.Single().Source);
                    using var after = desktop.Compose();
                    using var a = Raster.Read(before);
                    using var b = Raster.Read(after);
                    int same = 0, total = 0;
                    for (int y = 0; y < a.Height; y += 8)
                        for (int x = 0; x < a.Width; x += 8)
                        {
                            total++;
                            if (a.GetPixel(x,y) == b.GetPixel(x,y)) same++;
                        }
                    Check(same > total * .95, "Selected pixels match uncovered desktop");
                    using var cancelled = new DesktopPick();
                    var cancel = cancelled.PickRegion([screen], false);
                    lifetime.Windows.OfType<Selection>().Single().Close();
                    Check(!await cancel, "Cancel before freeze discards frame");
#endif
                }
                else if (checkMode == "--check-features") await CheckFeatures(lifetime, output, Check);
                else if (checkMode == "--check-shell")
                {
                    await CheckShell(output, Check);
                }
                else if (checkMode is "--check-layout" or "--check-layout-native")
                {
                    await CheckLayout(RenderAt, Check, checkMode == "--check-layout-native" ? output : null);
                }
                else if (checkMode == "--check-updates")
                {
#if !WINDOWS
                    var about = NativeShell.CheckAbout();
                    Check(about == 0, $"Native Quishot application menu opens About Quishot (status {about})");
#endif
                    updates = ReleaseCheck.ForApp(typeof(App).Assembly, output, Package);
                    var live = await updates.Check(true);
                    Check(!live.Failed, "GitHub answered the packaged app");
                    Log("Live result: " + live.Message);
                    var feed = System.Text.Json.JsonSerializer.Serialize(new[]
                    {
                        new { tag_name = "v0.7.0-preview.2", draft = false, prerelease = true,
                            assets = new[] { new { name = Package, size = 1, state = "uploaded" } } }
                    });
                    updates = new ReleaseCheck(output, Package, "0.7.0-preview.1", () => Task.FromResult(feed));
                    await CheckUpdates(true);
                    await Task.Delay(250);
                    Check(UpdateRow.IsVisible && ViewRelease.IsVisible && UpdateMessage.Text!.Contains("v0.7.0-preview.2"),
                        "Manual check shows a compatible test release");
                    RenderPanel("update");
                    await CheckUpdates(false);
                    Check(UpdateRow.IsVisible && ViewRelease.IsVisible, "Daily check retains the link");
                }
                else if (checkMode != "--check-preview") await LiveChecks(lifetime, screen, display, Log, Check, RenderPanel, checkMode);
                else
                {
                    using var sample = new WriteableBitmap(new PixelSize(2, 2), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
                    var picker = new Selection(screen, display, sample, null);
                    var picked = picker.Pick();
                    await Task.Delay(400);
                    Log($"Overlay {picker.Bounds.Size} at {picker.Position}, scale {picker.RenderScaling}");
                    Check(picker.Position == screen.Bounds.Position &&
                          Math.Abs(picker.Bounds.Height * picker.DesktopScaling - screen.Bounds.Height) <= 1 &&
                          Math.Abs(picker.Bounds.Width * picker.DesktopScaling - screen.Bounds.Width) <= 1,
                        "Entire display covered, including the menu bar");
                    picker.Close();
                    await picked;
                }
                Log("PASS");
                lifetime.Shutdown(0);
            }
            catch (Exception ex)
            {
                Log("FAIL " + ex);
                lifetime.Shutdown(1);
            }
        }
    }

    private async Task LiveChecks(IClassicDesktopStyleApplicationLifetime lifetime, Screen screen,
        nint display, Action<string> log, Action<bool, string> check, Action<string> renderPanel, string checkMode)
    {
        checkingPattern = true;
        if (checkMode == "--check-video")
        {
            settingsRoot = Path.Combine(Path.GetDirectoryName(folder)!, "test-settings");
            var isolated = new PreviewPreferences { Folder = folder, RecordScope = Scope.Window };
            isolated.Keys[BarAction.Quick] = default;
            check(isolated.Save(settingsRoot), "Isolated recording preferences");
            StartSession();
        }
        if (checkMode is "--check-video" or "--check-effects" or "--check-mic")
        {
            if (checkMode == "--check-effects") prefs.Smooth = prefs.Demo = true;
            Mode(true);
            Select(Scope.Window);
            Mic.IsChecked = checkMode == "--check-mic";
            await Task.Delay(230);
            renderPanel("setup");
        }
        var pattern = new Window
        {
            Title = "Quishot test pattern",
            Width = 480,
            Height = 300,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            // macOS floating panels are deliberately excluded from normal window picking.
            WindowDecorations = WindowDecorations.None,
            CanResize = false,
            Topmost = OperatingSystem.IsWindows(),
            Content = new Grid
            {
                Background = Brushes.Blue,
                Children = { new Border { Background = Brushes.Red, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, Width = 240 } }
            }
        };
        Hide();
        pattern.Show();
        pattern.Activate();
        try
        {
            await Task.Delay(750);
            log("Reading native display frame");
            using var reference = await PlatformCapture.Take(display);
            var candidates = await PlatformCapture.Windows(display, screen, reference.PixelSize);
            var test = candidates.FirstOrDefault(w => w.Pid == Environment.ProcessId) ??
                throw new InvalidOperationException("Test window not found");
            log($"Native pixels {reference.PixelSize}, pattern {test.Bounds}");
            var area = new PixelRect(test.X + test.Width / 4, test.Y + test.Height / 4, test.Width / 2, test.Height / 2);
            using var sample = Selection.Crop(reference, area);
            check(HasPattern(sample), "Screen contains the test pattern");

            async Task SelectFromPanel(Scope scope, bool cancel = false)
            {
                Select(scope);
                var capture = Run(CaptureSelection);
                Selection? picker = null;
                for (int n = 0; n < 150 && picker == null && !capture.IsCompleted; n++)
                {
                    await Task.Delay(40);
                    picker = lifetime.Windows.OfType<Selection>().SingleOrDefault();
                }
                if (picker == null) { await capture; throw new InvalidOperationException("Picker did not open. " + Notice.Text); }
                await Task.Delay(250);
                log($"Picker {picker.Bounds.Size} at {picker.Position} scaling {picker.RenderScaling}");
                check(Math.Abs(picker.Bounds.Width * picker.RenderScaling - reference.PixelSize.Width) <= 2 &&
                    Math.Abs(picker.Bounds.Height * picker.RenderScaling - reference.PixelSize.Height) <= 2,
                    "Picker and display pixels align");
                Point Local(int x, int y) => new(x / picker.RenderScaling, y / picker.RenderScaling);
                if (scope == Scope.App)
                {
                    picker.ShowList();
                    for (int i = 0; i < 50 && !lifetime.Windows.OfType<ApplicationList>().Any(); i++) await Task.Delay(30);
                    var list = lifetime.Windows.OfType<ApplicationList>().Single();
                    var target = list.Apps.Items.OfType<Candidate>().Single(w => w.Id == test.Id && w.Pid == Environment.ProcessId);
                    list.Accept(target);
                }
                else if (cancel) picker.Close();
                else
                {
                    picker.Press(Local(area.Right, area.Bottom));
                    picker.Move(Local(area.X, area.Y));
                    picker.Release(Local(area.X, area.Y));
                }
                await capture.WaitAsync(TimeSpan.FromSeconds(70));
                if (Notice.IsVisible) throw new InvalidOperationException(Notice.Text);
            }

            if (checkMode is "--check-video" or "--check-effects" or "--check-mic")
            {
                await SelectFromPanel(Scope.Window);
                check(movie != null, "Native recording started");
                async Task MenuAction(BarAction action, Func<bool> complete)
                {
                    check(shell!.InvokeMenu(action), $"Native recording menu accepted {action}");
                    for (int count = 0; count < 350 && (busy || !complete()) && !Notice.IsVisible; count++)
                        await Task.Delay(40);
                    check(!busy && !Notice.IsVisible && complete(), $"Recording menu completed {action} " + Notice.Text);
                }
                try
                {
                    await Task.Delay(950);
                    if (shell == null) await AddMark();
                    else await MenuAction(BarAction.Mark, () => movie?.Count == 1);
                    renderPanel("recording");
                    await Task.Delay(350);
                    ((Grid)pattern.Content!).Background = Brushes.Lime;
                    await Task.Delay(950);
                    await AddMark();
                    await Task.Delay(800);
                    if (shell != null) await MenuAction(BarAction.Stop, () => movie == null && saved != null);
                }
                finally { if (movie != null && !busy) await FinishMovie(); }
                var output = saved ?? throw new InvalidOperationException("No completed movie");
                var marks = output.Marks!;
                check(output.Current && marks.Count == 2 && marks[1].Time > marks[0].Time &&
                    File.ReadAllText(Path.ChangeExtension(output.Path, "txt")) == output.Brief(), "Final video identity, marks and brief");
                using var first = new Bitmap(marks[0].Path);
                using var second = new Bitmap(marks[1].Path);
                log($"Video {output.Width} x {output.Height}, marks at {marks[0].Time} and {marks[1].Time}");
                check(HasPattern(first) && ((SampleColors(second).Right >> 8) & 255) > 190 &&
                    first.PixelSize == new PixelSize(output.Width, output.Height) && second.PixelSize == first.PixelSize,
                    "Blue and green frames at video resolution");
                if (checkMode == "--check-effects" && OperatingSystem.IsMacOS())
                    check(output.Width > test.Width && output.Height > test.Height, "Gradient frame adds margins around the isolated window");
                await Task.Delay(200);
                renderPanel("finished");
                if (checkMode == "--check-mic") return;
                if (checkMode == "--check-effects")
                {
                    await CopyMovie(output);
                    using var movieFile = await SystemClipboard.TryGetFileAsync();
                    check(movieFile?.TryGetLocalPath() == output.Path, "Finished MP4 can be pasted as a file");
                    toast?.Close();
                }
                var movieZip = AgentExport.Create(output, folder, true);
                using var archive = ZipFile.OpenRead(movieZip);
                using var reader = new StreamReader(archive.GetEntry("timeline.txt")!.Open());
                var text = reader.ReadToEnd();
                check(archive.Entries.Count == 4 && archive.GetEntry("recording.mp4")?.Length == new FileInfo(output.Path).Length &&
                    marks.Select((m, i) => text.Contains($"{m.Time:hh\\:mm\\:ss\\.fff}  moments/{i + 1:000}.png") &&
                        archive.GetEntry($"moments/{i + 1:000}.png")?.Length == new FileInfo(m.Path).Length).All(ok => ok),
                    "Agent ZIP includes MP4 and both timestamped frames");
                return;
            }

            prefs.SaveImages = false;
            await SelectFromPanel(Scope.Region, true);
            check(last == null && !Directory.Exists(folder), "Cancel discards selection");
            pattern.Activate();
            await Task.Delay(200);
            await SelectFromPanel(Scope.Region);
            check(last != null && HasPattern(last) && last.PixelSize == area.Size && !Directory.Exists(folder),
                "Reverse drag and clipboard-only mode");
            using var copied = await SystemClipboard.TryGetBitmapAsync();
            check(copied != null && HasPattern(copied) && copied.PixelSize == area.Size, "Clipboard pixel round trip");
            await ExportLast();
            check(saved?.Current == true && saved.Width == area.Width, "Save clipboard-only capture on request");
            pattern.Activate();
            await Task.Delay(180);
            await SelectFromPanel(Scope.App);
            check(lastMode == Scope.App && HasPattern(last!), "Tab list captures the isolated application window");
            prefs.SaveImages = true;
            pattern.Activate();
            await Task.Delay(200);
            await SelectFromPanel(Scope.Window);
            check(saved?.Current == true && saved.Scope == Scope.Window && saved.Width >= area.Width * 1.9 &&
                HasPattern(last!), "Window capture includes both halves and is isolated from the picker");
            await Task.Delay(200);
            renderPanel("saved");
            var originalPath = saved!.Path;
            var reopen = EditLast();
            await Task.Delay(320);
            var editor = lifetime.Windows.OfType<ReviewWindow>().Single();
            editor.Ink.Tool = InkTool.Cover;
            editor.Ink.Begin(new Point(10.2, 10.7));
            editor.Ink.End(new Point(70.1, 80.8));
            editor.Submit();
            await reopen;
            toast?.Close();
            using (var changed = new Bitmap(originalPath))
            using (var after = Raster.Read(changed))
            using (var clip = await SystemClipboard.TryGetBitmapAsync())
            using (var paste = Raster.Read(clip!))
                check(saved?.Current == true && saved.Path == originalPath &&
                    after.GetPixel(11, 11) == SkiaSharp.SKColors.Black && paste.GetPixel(11, 11) == SkiaSharp.SKColors.Black,
                    "Confirmed edit replaces only the original screenshot and updates the clipboard");
            await ExportLast();
            using var file = await SystemClipboard.TryGetFileAsync();
            var path = Directory.GetFiles(folder, "*.zip").Single();
            check(file?.TryGetLocalPath() == path, "Clipboard contains the ZIP file");
            using var zip = ZipFile.OpenRead(path);
            using var png = zip.GetEntry("screenshot.png")!.Open();
            using var buffer = new MemoryStream();
            png.CopyTo(buffer);
            buffer.Position = 0;
            using var image = new Bitmap(buffer);
            using var timeline = new StreamReader(zip.GetEntry("timeline.txt")!.Open());
            using var exportedPixels = Raster.Read(image);
            check(exportedPixels.GetPixel(11, 11) == SkiaSharp.SKColors.Black, "Agent ZIP contains the flattened edit");
            check(HasPattern(image) && image.PixelSize == last!.PixelSize &&
                timeline.ReadToEnd().ReplaceLineEndings("\n") == $"Window screenshot · {image.PixelSize.Width} × {image.PixelSize.Height} px\nscreenshot.png\n",
                "Exported pixels, scope and dimensions");
        }
        finally { pattern.Close(); }
    }

    private static (int Left, int Right) SampleColors(Bitmap source)
    {
        var size = source.PixelSize;
        using var pixels = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using var locked = pixels.Lock();
        source.CopyPixels(locked);
        int Pixel(int x) => Marshal.ReadInt32(locked.Address, (size.Height / 2) * locked.RowBytes + x * 4);
        return (Pixel(size.Width / 4), Pixel(3 * size.Width / 4));
    }

    private static bool HasPattern(Bitmap source)
    {
        var (left, right) = SampleColors(source);
        return ((left >> 16) & 255) > 190 && (left & 255) < 100 &&
            (right & 255) > 190 && ((right >> 16) & 255) < 100;
    }
}
