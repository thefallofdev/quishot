using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Quishot;
using Forms = System.Windows.Forms;
using PointI = System.Drawing.Point;
using RectI = System.Drawing.Rectangle;

internal static partial class Checks
{
    private static async Task PointerChecks()
    {
        var motion = new PointerMotion();
        var viewport = new RectI(78, 78, 1116, 628);
        var origin = new PointI(400, 300);
        foreach (var (outside, edge) in new (PointI, PointI)[]
        {
            (new(1200, 300), new(1193, 300)), (new(0, 300), new(78, 300)),
            (new(400, 10), new(400, 78)), (new(400, 900), new(400, 705)),
            (new(1400, -200), new(844, 78))
        })
        {
            motion.Sample(origin, 0, 0);
            motion.Leave(outside, viewport, .01);
            motion.Leave(PointI.Empty, viewport, .06);
            var midway = motion.Render(.09, out _);
            Assert(midway.HasValue && viewport.Contains(midway.Value) && midway != origin && midway != edge &&
                motion.Render(.2, out _) == edge && motion.Render(.24, out _) == edge && motion.Render(.28, out _) == null,
                $"Exit through {edge} finishes at the first crossed edge, then hides");
        }
        motion.Sample(origin, 1, 1);
        motion.Leave(PointI.Empty, viewport, 1.01);
        motion.Sample(new PointI(900, 500), 1.04, 0);
        Assert(motion.Render(1.1, out int click) == new PointI(900, 500) && click == 0,
            "Fast re-entry clears the old exit and pending click");

        // Keep the captured window still for more than two 100-frame intervals.
        // Move only the overlay so a stale-source flush can be seen in the MP4.
        var fixture = new Window
        {
            Title = "Quishot pointer test",
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            Width = 1116, Height = 628, Background = Brushes.Black,
            ShowActivated = false, ShowInTaskbar = false, IsHitTestVisible = false
        };
        var screen = Forms.Screen.AllScreens.FirstOrDefault(s => !s.Bounds.Contains(Forms.Cursor.Position)) ?? Forms.Screen.PrimaryScreen!;
        Native.Place(fixture, screen.WorkingArea);
        fixture.Show();
        try
        {
            await Task.Delay(250);
            var hwnd = new WindowInteropHelper(fixture).Handle;
            var bounds = Native.Frame(hwnd);
            Assert(bounds.Size == new System.Drawing.Size(1116, 628), "Pointer fixture uses the original window dimensions");
            foreach (bool demo in new[] { true, false })
            {
                string file = Path.Combine(Dir, demo ? "pointer-demo.mp4" : "pointer-window.mp4");
                File.Delete(file);
                var clock = new Stopwatch();
                PointI Locate()
                {
                    var t = clock.Elapsed.TotalSeconds;
                    var x = t < 7.1 ? 550 + (int)(420 * Math.Sin(t * 8)) : t < 7.6 ? 330 :
                        t < 8.1 ? (demo ? 1300 : -150) : 600;
                    return new PointI(bounds.Left + x, bounds.Top + 300);
                }
                using var video = new Recording(new Target(Scope.Window, bounds, hwnd), file, false, null,
                    Locate, demoBackground: demo, smoothPointer: true);
                await video.Start();
                clock.Start();
                await Task.Delay(8600);
                video.Stop();
                await video.Finished.WaitAsync(TimeSpan.FromSeconds(10));
                Probe(file, false);
                CheckPointerFrames(file, demo);
            }
        }
        finally { fixture.Close(); }
    }

    private static void CheckPointerFrames(string file, bool demo)
    {
        var probe = new ProcessStartInfo("ffprobe") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
        foreach (var arg in new[] { "-v", "error", "-select_streams", "v:0", "-show_entries", "frame=best_effort_timestamp_time", "-of", "csv=p=0", file })
            probe.ArgumentList.Add(arg);
        using var reader = Process.Start(probe)!;
        var times = reader.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => double.Parse(s.Split(',')[0], CultureInfo.InvariantCulture)).ToArray();
        reader.WaitForExit();
        Assert(reader.ExitCode == 0 && times.Length > 245, "Decoded more than two full 100-frame intervals");
        var gap = times.Zip(times.Skip(1), (a, b) => b - a).Max();
        Assert(gap < .08, $"Largest frame interval {gap * 1000:F1} ms");

        // Decode the pointer's entire path without duplicating skipped frames.
        // The white cursor and its ring are the only bright pixels in this band.
        int pad = demo ? 78 : 0;
        var start = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
        foreach (var arg in new[] { "-v", "error", "-i", file, "-vf", $"crop=1116:80:{pad}:{pad + 272}",
            "-fps_mode", "passthrough", "-pix_fmt", "gray", "-f", "rawvideo", "-" })
            start.ArgumentList.Add(arg);
        using var decoder = Process.Start(start)!;
        var pixels = new byte[1116 * 80];
        var frames = new List<(int Left, int Right, bool Arrow)>();
        while (decoder.StandardOutput.BaseStream.ReadAtLeast(pixels, pixels.Length, false) == pixels.Length)
        {
            int left = 1116, right = -1;
            for (int i = 0; i < pixels.Length; i++)
            {
                if (pixels[i] < 120) continue;
                left = Math.Min(left, i % 1116);
                right = Math.Max(right, i % 1116);
            }
            int center = (left + right) / 2;
            // The tip is 8 px left of center at row 28. Sample inside the arrow.
            frames.Add((left, right, right >= 0 && pixels[36 * 1116 + center - 4] > 200));
        }
        decoder.WaitForExit();
        Assert(decoder.ExitCode == 0 && frames.Count == times.Length, $"Checked {frames.Count} saved frames");
        var hidden = frames.FindIndex(4, f => f.Right < 0);
        var sweep = frames.Skip(4).Take(200).ToArray();
        Assert(sweep.Min(f => f.Left) < 180 && sweep.Max(f => f.Right) > 940 &&
            sweep.Select(f => f.Left).Distinct().Count() > 80, "Recorded the repeated sweep across the static window");
        Assert(hidden > 215 && frames.Skip(4).Take(hidden - 4).All(f => f.Right - f.Left <= 60 &&
            (f.Left == 0 || f.Right == 1115 || (f.Arrow && f.Right - f.Left >= 53))),
            "One moving arrow and ring with no ghost or early disappearance");
        var exit = frames[hidden - 1];
        Assert(demo ? exit.Left >= 1090 && exit.Right == 1115 : exit.Left == 0 && exit.Right <= 40,
            $"Last visible ring reaches the window edge at {times[hidden - 1]:F2} s");
        var back = frames.FindIndex(hidden, f => f.Right >= 0);
        Assert(back >= hidden + 4 && frames.Skip(back).All(f => f.Arrow && Math.Abs(f.Left - 580) <= 2),
            "The cursor stays hidden outside and returns at the actual entry point");
    }
}
