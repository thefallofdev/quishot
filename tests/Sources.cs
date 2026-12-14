using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Quishot;
using Forms = System.Windows.Forms;
using RectI = System.Drawing.Rectangle;

internal static partial class Checks
{
    private static bool IsSun(BitmapSource image, int x, int y)
    {
        var pixels = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        byte[] pixel = new byte[4];
        pixels.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return pixel[2] > 245 && pixel[1] > 220 && pixel[0] is > 180 and < 205;
    }

    private static async Task Sources()
    {
        var monitor = Forms.Screen.AllScreens.FirstOrDefault(s => !s.Bounds.Contains(Forms.Cursor.Position)) ?? Forms.Screen.PrimaryScreen!;
        var window = Fixture();
        var hwnd = new WindowInteropHelper(window).Handle;
        var bounds = monitor.Bounds;
        Native.SetWindowPos(hwnd, -1, bounds.Left, bounds.Top, bounds.Width, bounds.Height, 0x10);
        await Task.Delay(450);
        var target = Target.Monitor(bounds.Location);
        Assert(Native.Frame(hwnd) == bounds, "Test pattern covers one complete display");
        var image = Native.Pixels(target.Bounds);
        Assert(image.PixelWidth == bounds.Width && image.PixelHeight == bounds.Height && IsSun(image, bounds.Width - 230, 150), "Full-screen screenshot content and size");
        var temp = Path.Combine(Settings.Root, Guid.NewGuid() + ".mp4");
        Directory.CreateDirectory(Settings.Root);
        try
        {
            using var recording = new Recording(target, temp, false, null);
            await recording.Start();
            await Task.Delay(360);
            await recording.MarkAsync();
            await Task.Delay(390);
            recording.Stop();
            await recording.Finished.WaitAsync(TimeSpan.FromSeconds(8));
            Probe(temp, false);
            var frame = Capture.LoadImage(recording.Output.Marks!.Single().Path);
            Assert(frame.PixelWidth == bounds.Width && frame.PixelHeight == bounds.Height && IsSun(frame, bounds.Width - 230, 150), "Full-screen video size and marked frame");
        }
        finally
        {
            File.Delete(temp);
            File.Delete(Path.ChangeExtension(temp, null) + " - 01.png");
        }
        window.Width = 800;
        window.Height = 500;
        Native.Place(window, monitor.WorkingArea);
        await Task.Delay(200);
        var rect = Native.Frame(hwnd);
        Assert(rect.Width == 800 && IsSun(Native.Pixels(rect), 570, 150), "Reference pixel visible before occlusion");
        var overlay = new Window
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
        Native.Place(overlay, rect, 0, 1);
        overlay.Show();
        await Task.Delay(300);
        var hidden = new Target(Scope.App, rect, hwnd);
        var layered = Native.Pixels(rect);
        Assert(!IsSun(layered, 570, 150), "Second window obscures test pattern");
        var isolated = await WindowShot.Take(hidden);
        Assert(IsSun(isolated, 570, 150), "App screenshot excludes the covering window");
        var appPath = Path.Combine(Dir, "app.mp4");
        File.Delete(appPath);
        using (var video = new Recording(hidden, appPath, false, null))
        {
            await video.Start();
            await Task.Delay(500);
            for (int i = 0; i < 8; i++)
                await video.MarkAsync();
            var lastMark = video.MarkAsync();
            video.Stop();
            await lastMark;
            await video.Finished.WaitAsync(TimeSpan.FromSeconds(8));
            Probe(appPath, false);
            var moments = video.Output.Marks!;
            Assert(moments.Count == 9, "Stopping immediately after a mark preserves the final frame");
            Assert(moments.All(m => IsSun(Capture.LoadImage(m.Path), 570, 150)),
                "App marks exclude both the covering window and off-screen pointer");
        }
        overlay.Close();
        window.Close();
    }
}
