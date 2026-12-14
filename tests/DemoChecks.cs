using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Quishot;
using Forms = System.Windows.Forms;
using PointI = System.Drawing.Point;

internal static partial class Checks
{
    private static async Task PackagedDemo(nint bar, PointI center)
    {
        async Task Click(int x, int y)
        {
            var rect = Native.Frame(bar);
            var p = new PointI(rect.X + x, rect.Y + y);
            Assert(WindowFromPoint(p) == bar, "Options are inside the capture bar");
            await Drag(p, p);
        }
        await Click(198, 55); // Record
        await Click(184, 121); // Window
        await Click(60, 199); // Demo background
        await Click(223, 199); // Smooth pointer
        var prefs = Settings.Load();
        Assert(prefs.RecordScope == Scope.Window && prefs.DemoBackground && prefs.SmoothPointer && !prefs.Voice,
            "Both options persisted and microphone remains off");
        File.WriteAllBytes(Path.Combine(Dir, "record-options.png"), Capture.Png(Native.Pixels(Native.Frame(bar))));
        await Click(348, 245);
        await WaitFor("Select Window");
        await Drag(center, center);
        await WaitFor("Recording");
        await Task.Delay(440);
        var goal = new PointI(center.X + 146, center.Y - 87);
        var end = new PointI(center.X + 65, center.Y - 15);
        Native.SetForegroundWindow(fixtureHandle);
        if (WindowFromPoint(goal) != fixtureHandle || WindowFromPoint(end) != fixtureHandle)
            throw new Exception("Demo target is obscured");
        Forms.Cursor.Position = goal;
        if (Forms.Cursor.Position != goal) throw new Exception("Pointer moved outside the test");
        mouse_event(2, 0, 0, 0, 0);
        try
        {
            await Task.Delay(50);
            KeyPress(0x38);
            await Task.Delay(330);
            Forms.Cursor.Position = end;
            await Task.Delay(50);
            KeyPress(0x38);
            await Task.Delay(300);
            Assert(Forms.Cursor.Position == end, "Physical pointer stays at drag target");
        }
        finally { mouse_event(4, 0, 0, 0, 0); }
        await Task.Delay(300);
        KeyPress(0x37);
        for (int i = 0; i < 60 && !Clipboard.ContainsFileDropList(); i++) await Task.Delay(100);
        Assert(Clipboard.ContainsFileDropList(), "Window demo saved to clipboard");
        var file = Clipboard.GetFileDropList()[0]!;
        Probe(file, false);
        File.Copy(file, Path.Combine(Dir, "window-demo.mp4"), true);
        int index = 0;
        foreach (var p in new[] { goal, end })
        {
            var path = Path.ChangeExtension(file, null) + $" - {++index:00}.png";
            File.Copy(path, Path.Combine(Dir, $"demo-click-{index}.png"), true);
            var frame = Capture.LoadImage(path);
            int x = frame.PixelWidth / 2 + p.X - center.X;
            int y = frame.PixelHeight / 2 + p.Y - center.Y;
            Assert(frame.PixelWidth == 924 && frame.PixelHeight == 624, "Demo dimensions match");
            Assert(Pixel(frame, x + 26, y) == 0xffa649 && (Pixel(frame, 4, 4) & 255) > 200,
                "Click highlight uses the pointer hotspot and leaves the corner clean");
            Assert(Pixel(frame, x + 4, y + 8) == 0xffffff && Contrast.Luminance(Pixel(frame, x, y)) < .1,
                $"Recorded arrow hotspot at {x}, {y}");
        }
    }

    private static async Task DemoChecks()
    {
        var defaults = new Settings();
        Assert(!defaults.DemoBackground && !defaults.SmoothPointer, "Both recording effects are opt-in");
        var filter = new PointerMotion();
        var a = new PointI(0, 30);
        var b = new PointI(100, 30);
        Assert(filter.Follow(a, .1, false) == a, "No fly-in");
        var result = filter.Follow(b, .116, false);
        Assert(result.X is >= 68 and < 100, "Smoothed motion has bounded lag");
        Assert(filter.Follow(a, .132, true) == a && filter.Follow(b, .148, true) == b, "Clicks and drags are exact");
        Assert(filter.Follow(a, .17, false) == a, "No overshoot after releasing");
        filter.Reset();
        Assert(filter.Follow(b, .29, false) == b, "Re-entry starts at the actual pointer");

        var fixture = Fixture();
        var screen = Forms.Screen.AllScreens.FirstOrDefault(s => !s.Bounds.Contains(Forms.Cursor.Position)) ?? Forms.Screen.PrimaryScreen!;
        Native.Place(fixture, screen.WorkingArea);
        await Task.Delay(250);
        var hwnd = new WindowInteropHelper(fixture).Handle;
        var bounds = Native.Frame(hwnd);
        var cover = new Window
        {
            Width = 310,
            Height = 285,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            Topmost = true,
            ShowActivated = false,
            ShowInTaskbar = false,
            Background = Brushes.Teal
        };
        Native.Place(cover, bounds, 0, 1);
        cover.Show();
        await Task.Delay(160);
        try
        {
            Assert(!IsSun(Native.Pixels(bounds), 570, 150), "Another window covers the test image");
            PointI At(int x, int y) => new(bounds.X + x, bounds.Y + y);
            var point = At(200, 330);
            var file = Path.Combine(Dir, "demo.mp4");
            File.Delete(file);
            {
                using var video = new Recording(new Target(Scope.App, bounds, hwnd), file, false, null,
                    () => point, demoBackground: true, smoothPointer: true);
                await video.Start();
                await Task.Delay(350);
                for (int i = 0; i <= 54; i++)
                {
                    point = At(200 + i * 6, 330 - (int)(115 * Math.Sin(i * Math.PI / 108)));
                    await Task.Delay(16);
                }
                await Task.Delay(460);
                await video.MarkAsync();
                await Task.Delay(210);
                video.Stop();
                await video.Finished.WaitAsync(TimeSpan.FromSeconds(10));
                Probe(file, false);
                var image = Capture.LoadImage(video.Output.Marks!.Single().Path);
                Assert(image.PixelWidth == 924 && image.PixelHeight == 624, "Window keeps its 800 by 500 pixels inside the frame");
                Assert(IsSun(image, 632, 212), "Backdrop preserves the isolated window");
                Assert(Contrast.Luminance(Pixel(image, 12, 12)) > .35 && Pixel(image, 12, 12) != Pixel(image, 901, 12), "Gradient reaches the canvas edges");
                Assert(Contrast.Luminance(Pixel(image, 590, 285)) > .8, "White arrow lands on padded target");
            }
            foreach (var (scope, smooth) in new[] { (Scope.Window, false), (Scope.Region, true) })
            {
                string path = Path.Combine(Dir, $"demo-{scope}.mp4");
                File.Delete(path);
                var target = new Target(scope, bounds, smooth ? 0 : hwnd);
                using var clip = new Recording(target, path, false, null, () => At(250, 320),
                    demoBackground: true, smoothPointer: smooth);
                await clip.Start();
                await Task.Delay(440);
                await clip.MarkAsync();
                clip.Stop();
                await clip.Finished.WaitAsync(TimeSpan.FromSeconds(8));
                var still = Capture.LoadImage(clip.Output.Marks!.Single().Path);
                if (scope == Scope.Region)
                    Assert(still.PixelWidth == 800 && still.PixelHeight == 500 && Pixel(still, 254, 328) == 0xffffff,
                        "Region keeps its dimensions with smoothing and ignores Demo background");
                else
                    Assert(still.PixelWidth == 924 && IsSun(still, 632, 212) && Pixel(still, 316, 390) != 0xffffff,
                        "Demo background works with the original cursor");
            }
        }
        finally { cover.Close(); fixture.Close(); }
    }
}
