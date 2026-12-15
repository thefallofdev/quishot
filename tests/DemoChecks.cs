using System;
using System.Collections.Generic;
using System.Diagnostics;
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
        async Task Glide(PointI from, PointI to, int arc)
        {
            for (var i = 1; i <= 40; i++)
            {
                double t = i / 40d;
                var p = new PointI((int)Math.Round(from.X + (to.X - from.X) * t),
                    (int)Math.Round(from.Y + (to.Y - from.Y) * t - Math.Sin(t * Math.PI) * arc));
                if (WindowFromPoint(p) != fixtureHandle) throw new Exception("Demo path obstructed");
                Forms.Cursor.Position = p;
                await Task.Delay(13);
            }
        }
        await Glide(center, goal, 38);
        if (Forms.Cursor.Position != goal) throw new Exception("Pointer moved outside the test");
        mouse_event(2, 0, 0, 0, 0);
        try
        {
            await Task.Delay(240);
            KeyPress(0x38);
            await Task.Delay(330);
            await Glide(goal, end, -34);
            await Task.Delay(240);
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
        var confirmation = await WaitFor("Recording copied");
        var play = FindButton(confirmation, "Play recording");
        Assert(play != null && play.Current.IsEnabled && !play.Current.IsOffscreen &&
            play.Current.BoundingRectangle.Width > 20, "The saved recording popup offers Play");
        if (Environment.GetCommandLineArgs().Contains("--play"))
            await ClickButton(confirmation, "Play recording");
        Probe(file, false);
        File.Copy(file, Path.Combine(Dir, "window-demo.mp4"), true);
        CheckGlide(file);
        int index = 0;
        foreach (var p in new[] { goal, end })
        {
            var path = Path.ChangeExtension(file, null) + $" - {++index:00}.png";
            File.Copy(path, Path.Combine(Dir, $"demo-click-{index}.png"), true);
            var frame = Capture.LoadImage(path);
            int x = frame.PixelWidth / 2 + p.X - center.X;
            int y = frame.PixelHeight / 2 + p.Y - center.Y;
            Assert(frame.PixelWidth == 924 && frame.PixelHeight == 624, "Demo dimensions match");
            Assert(Pixel(frame, x + 8 + 26, y + 11) == 0xffa649 && Pixel(frame, x + 8 - 26, y + 11) == 0xffa649 &&
                Pixel(frame, x + 8, y + 11 - 26) == 0xffa649 && Pixel(frame, x + 8, y + 11 + 26) == 0xffa649 &&
                (Pixel(frame, 4, 4) & 255) > 200, "Click ring is centered on the arrow and leaves the corner clean");
            Assert(Pixel(frame, x + 4, y + 8) == 0xffffff && Contrast.Luminance(Pixel(frame, x, y)) < .1,
                $"Recorded arrow hotspot at {x}, {y}");
        }
    }

    private static void CheckGlide(string path)
    {
        // Recover the arrow from the encoded image. The moving ring and sun can
        // both be as bright as the cursor, so match its dark outline as well.
        var start = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
        foreach (var arg in new[] { "-v", "error", "-i", path, "-vf", "crop=250:180:410:170", "-pix_fmt", "gray", "-f", "rawvideo", "-" })
            start.ArgumentList.Add(arg);
        using var decoder = Process.Start(start)!;
        using var buffer = new MemoryStream();
        decoder.StandardOutput.BaseStream.CopyTo(buffer);
        decoder.WaitForExit();
        const int stride = 250, length = stride * 180;
        var pixels = buffer.ToArray();
        var points = new List<PointI>();
        PointI? Locate(int frame)
        {
            for (int y = 0; y < 160; y++)
            for (int x = 0; x < 230; x++)
            {
                int i = frame + y * stride + x;
                if (pixels[i] < 108 && pixels[i + 3 * stride + 1] > 210 && pixels[i + 8 * stride + 4] > 222 &&
                    pixels[i + 9 * stride + 5] > 210 && pixels[i + 16 * stride] < 90 && pixels[i + 10 * stride + 2] > 210 &&
                    pixels[i + 8 * stride + 11] < 80 && pixels[i + 5 * stride + 8] < 80 && pixels[i + stride + 3] < 80)
                {
                    return new PointI(x + 410, y + 170);
                }
            }
            return null;
        }
        for (int frame = 0; frame + length <= pixels.Length; frame += length)
            if (Locate(frame) is PointI point) points.Add(point);
        Assert(decoder.ExitCode == 0 && points.Count >= pixels.Length / length * .9 && points.Count > 50,
            $"Tracked the recorded arrow in {points.Count} of {pixels.Length / length} frames");
        int click = points.FindIndex(p => p.X == 608 && p.Y == 225);
        int end = points.FindLastIndex(p => p.X == 527 && p.Y == 297);
        Assert(click > 0 && end > click, "Decoded click and drag targets in order");
        var approach = points.Take(click).Distinct().ToArray();
        var drag = points.Skip(click).Take(end - click).Distinct().ToArray();
        Assert(approach.Length >= 12 && drag.Length >= 12 && approach.Any(p => p.X is > 510 and < 550 && p.Y < 250) &&
            drag.Any(p => p.X is > 545 and < 577 && p.Y > 285), "Both curves retain intermediate positions away from the straight line");
        var max = points.Zip(points.Skip(1), (a,b) => Math.Sqrt(Math.Pow(a.X-b.X, 2) + Math.Pow(a.Y-b.Y, 2))).Max();
        Assert(max < 40, $"No large recorded jump, largest tracked step {max:F1} px");
    }

    private static async Task DemoChecks()
    {
        var defaults = new Settings();
        Assert(!defaults.DemoBackground && !defaults.SmoothPointer, "Both recording effects are opt-in");
        var filter = new PointerMotion();
        var a = new PointI(0, 30);
        var b = new PointI(100, 30);
        PointI Follow(PointI p, double seconds, int button)
        {
            filter.Sample(p, seconds, button);
            return filter.Render(seconds, out _)!.Value;
        }
        Assert(Follow(a, .1, 0) == a, "No fly-in");
        var glide = Enumerable.Range(1, 14).Select(i => Follow(b, .1 + i * .016, i < 7 ? 1 : 0).X).ToArray();
        Assert(glide[0] < 5 && glide[5] is > 40 and < 65 && glide[^1] == b.X &&
            glide.Zip(glide.Skip(1), (l,r) => r-l).All(d => d is >= 0 and <= 15),
            "A sudden click and release ease through intermediate positions without overshoot");
        var jitter = Enumerable.Range(1, 40).Select(i => Follow(new PointI(100 + (i % 2 == 1 ? 4 : -4), 30),
            .324 + i * .01, 0).X).Skip(20).ToList();
        Assert(jitter.Max() - jitter.Min() <= 1, "Hand tremor reduced to one pixel or less");
        filter.Reset();
        Assert(filter.Render(.99, out var held) == null && held == 0 && Follow(b, 1, 0) == b, "Re-entry starts at the actual pointer");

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
