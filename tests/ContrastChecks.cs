using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Quishot;
using Forms = System.Windows.Forms;
using PointI = System.Drawing.Point;

internal static partial class Checks
{
    private static int Pixel(BitmapSource image, int x, int y)
    {
        int[] data = new int[1];
        image.CopyPixels(new Int32Rect(x, y, 1, 1), data, 4, 0);
        return data[0] & 0xffffff;
    }

    private static async Task ContrastChecks()
    {
        // Test the saved pixels, including the original red-on-red problem.
        var scene = new StackPanel { Orientation = Orientation.Horizontal };
        int[] backgrounds = [0xff534b, 0x15151a, 0xffffff];
        foreach (int bg in backgrounds)
            scene.Children.Add(new Border { Background = UI.Color($"#{bg:X6}"), Width = 280 });
        var image = Raster(new Grid { Children = { scene } }, 840, 366);
        var canvas = new Markup(image);
        void Draw(int x, int y, int right, int bottom, bool box = false)
        {
            canvas.Begin(new Point(x, y), box ? MouseButton.Right : MouseButton.Left);
            canvas.Move(new Point(right, bottom));
            canvas.End();
        }
        foreach (int x in new[] { 0, 280, 560 })
        {
            Draw(x + 63, 103, x + 217, 54);
            Draw(x + 60, 152, x + 220, 238, true);
        }
        Draw(120, 300, 720, 300);
        var saved = canvas.Flatten();
        File.WriteAllBytes(Path.Combine(Dir, "contrast.png"), Capture.Png(saved));
        for (int i = 0; i < backgrounds.Length; i++)
        {
            int x = i * 280;
            foreach (var (px, py) in new[] { (217, 54), (140, 78), (60, 190), (150, 237) })
            {
                int ink = Pixel(saved, x + px, py);
                double ratio = Contrast.Ratio(Contrast.Luminance(ink), Contrast.Luminance(backgrounds[i]));
                Assert(ratio > 4.5, $"#{ink:X6} on #{backgrounds[i]:X6} at {px},{py} gives {ratio:F1} to 1 contrast");
            }
            int stroke = Pixel(saved, x + 141, 300);
            int edge = Pixel(saved, x + 141, 302);
            Assert(new[] { stroke, edge }.Any(rgb => Contrast.Ratio(Contrast.Luminance(rgb), Contrast.Luminance(backgrounds[i])) > 3),
                "Mixed-background arrow has a visible stroke or edge");
        }
        canvas.Undo();
        canvas.Redo();
        Assert(Capture.Png(canvas.Flatten()).SequenceEqual(Capture.Png(saved)), "Undo and redo preserve automatic colors");
        canvas.Paint = UI.Color("#FF534B");
        Draw(331, 186, 490, 186);
        Assert(Pixel(canvas.Flatten(), 400, 186) == 0xff534b, "Manual swatch overrides Auto");
        canvas.Tool = Tool.Cover;
        canvas.Paint = null;
        Draw(311, 159, 503, 221);
        Assert(Pixel(canvas.Flatten(), 400, 186) == 0, "Cover stays opaque black");

        var fixture = Fixture();
        var hwnd = new WindowInteropHelper(fixture).Handle;
        var screen = Forms.Screen.AllScreens.FirstOrDefault(s => !s.Bounds.Contains(Forms.Cursor.Position)) ?? Forms.Screen.PrimaryScreen!;
        Native.Place(fixture, screen.WorkingArea);
        fixture.Content = null;
        fixture.Background = Brushes.Black;
        await Task.Delay(250);
        var bounds = Native.Frame(hwnd);
        var point = new PointI(bounds.Left + 400, bounds.Top + 250);
        var file = Path.Combine(Dir, "contrast.mp4");
        File.Delete(file);
        try
        {
            using var video = new Recording(new Target(Scope.Window, bounds, hwnd), file, false, null, () => point);
            await video.Start();
            foreach (var background in new[] { Brushes.Black, Brushes.White, Brushes.Black })
            {
                fixture.Background = background;
                await Task.Delay(720);
                await video.MarkAsync();
            }
            video.Stop();
            await video.Finished.WaitAsync(TimeSpan.FromSeconds(10));
            Probe(file, false);
            var values = video.Output.Marks!.Select(m => Pixel(Capture.LoadImage(m.Path), 426, 250)).ToArray();
            Console.WriteLine("Ring pixels " + string.Join(" ", values.Select(v => $"#{v:X6}")));
            Assert(values.Length == 3 && Contrast.Luminance(values[0]) > .55 && Contrast.Luminance(values[1]) < .08 &&
                Contrast.Luminance(values[2]) > .55, "Marked stills adapt to dark, light and dark again");
            CheckEncodedRing(file);
        }
        finally
        {
            fixture.Close();
        }
    }

    private static void CheckEncodedRing(string file)
    {
        var start = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
        foreach (string arg in new[] { "-v", "error", "-i", file, "-vf", "crop=2:2:426:250,scale=1:1", "-pix_fmt", "gray", "-f", "rawvideo", "-" })
            start.ArgumentList.Add(arg);
        using var decoder = Process.Start(start)!;
        using var output = new MemoryStream();
        decoder.StandardOutput.BaseStream.CopyTo(output);
        decoder.WaitForExit();
        var frames = output.ToArray();
        Console.WriteLine($"Encoded rim brightness ({frames.Length} frames) " + string.Join(" ", frames));
        Assert(decoder.ExitCode == 0 && frames.Length > 45, "Actual MP4 decoded");
        foreach (var (fraction, bright) in new[] { (.24, true), (.57, false), (.9, true) })
        {
            int index = (int)(fraction * frames.Length);
            Assert(frames.Skip(index - 3).Take(6).All(v => bright ? v > 180 : v < 100), "Stable contrast in encoded frames");
        }
        if (SystemParameters.ClientAreaAnimation)
            foreach (var transition in new[] { frames.Take(frames.Length / 2), frames.Skip(frames.Length / 2) })
                Assert(transition.Any(v => v is > 55 and < 155) && transition.Any(v => v is > 155 and < 215),
                    "Video includes intermediate ring shades");
    }
}
