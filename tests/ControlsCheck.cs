using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Quishot;

internal static partial class Checks
{
    private static async Task ControlsCheck()
    {
        var pattern = new Window { Width = 640, Height = 400, Background = Brushes.Lime,
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Topmost = true,
            WindowStartupLocation = WindowStartupLocation.CenterScreen };
        pattern.Show();
        await Task.Delay(500);
        var rect = System.Drawing.Rectangle.Inflate(Native.Frame(new WindowInteropHelper(pattern).Handle), -64, -64);
        var path = Capture.NewPath(Dir, "mp4");
        using var clip = new Recording(new Target(Scope.Region, rect), path, false, null);
        await clip.Start();
        var bar = new RecordingBar(clip, new Settings(), () => {}, clip.Stop)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = pattern.Left + 200, Top = pattern.Top + 170, Topmost = true
        };
        bar.Show();
        await Task.Delay(850);
        Assert(rect.Contains(Native.Frame(new WindowInteropHelper(bar).Handle)), "Recording bar is inside the test pattern");
        await clip.MarkAsync();
        await Task.Delay(500);
        clip.Stop();
        await clip.Finished.WaitAsync(TimeSpan.FromSeconds(10));
        bar.Close();
        pattern.Close();
        var frame = new BitmapImage(new Uri(clip.Output.Marks!.Single().Path));
        int dark = 0;
        for (int y = 0; y < frame.PixelHeight; y += 5)
            for (int x = 0; x < frame.PixelWidth; x += 5)
                if ((Pixel(frame, x, y) & 0xff00) < 0xb000) dark++;
        Assert(dark < 100, "Recording bar excluded from marked frame");
        Console.WriteLine(path);
        Probe(path, false);
    }
}
