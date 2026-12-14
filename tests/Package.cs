using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Quishot;
using Forms = System.Windows.Forms;
using PointI = System.Drawing.Point;

internal static partial class Checks
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindow(string? cls, string title);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out int id);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, int flags, nint info);
    [DllImport("user32.dll")] private static extern void mouse_event(int flags, int x, int y, int data, nint info);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(PointI point);

    private static Process child = null!;
    private static nint fixtureHandle;
    private static bool Ours(nint hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        return hwnd != 0 && (pid == child.Id || hwnd == fixtureHandle);
    }

    private static async Task<nint> WaitFor(string title)
    {
        for (int i = 0; i < 100; i++)
        {
            if (child.HasExited) throw new Exception($"Packaged app exited {child.ExitCode} while waiting for {title}");
            var hwnd = FindWindow(null, title);
            if (Ours(hwnd) && Native.IsWindowVisible(hwnd))
            {
                await Task.Delay(190);
                Console.WriteLine($"Opened {title} {Native.Frame(hwnd)}");
                return hwnd;
            }
            await Task.Delay(65);
        }
        throw new TimeoutException("Missing " + title);
    }

    private static void KeyPress(byte key, bool shortcut = true)
    {
        if (!Ours(GetForegroundWindow())) throw new Exception("Focus moved outside the test");
        if (shortcut) { keybd_event(17, 0, 0, 0); keybd_event(16, 0, 0, 0); }
        keybd_event(key, 0, 0, 0); keybd_event(key, 0, 2, 0);
        if (shortcut) { keybd_event(16, 0, 2, 0); keybd_event(17, 0, 2, 0); }
    }

    private static async Task Drag(PointI start, PointI end, bool right = false)
    {
        Forms.Cursor.Position = start;
        await Task.Delay(65);
        if (!Ours(WindowFromPoint(start)) || Forms.Cursor.Position != start) throw new Exception("Pointer moved outside the test");
        mouse_event(right ? 8 : 2, 0, 0, 0, 0);
        try
        {
            await Task.Delay(65);
            if (start != end) Forms.Cursor.Position = end;
            await Task.Delay(90);
        }
        finally { mouse_event(right ? 16 : 4, 0, 0, 0, 0); }
        await Task.Delay(110);
    }

    private static async Task Quick(int down)
    {
        KeyPress(0x33);
        var menu = await WaitFor("Quick capture");
        if (down != 0) mouse_event(0x800, 0, 0, -120 * down, 0);
        await Task.Delay(100);
        Assert(GetForegroundWindow() == menu, "Ctrl + Shift + 3 activated the menu");
        await Drag(Forms.Cursor.Position, Forms.Cursor.Position);
    }

    private static async Task Package()
    {
        if (Process.GetProcessesByName("Quishot").Length > 0) throw new Exception("Exit any running Quishot before the interactive test.");
        var prefs = new Settings { Edit = true, Folder = Path.Combine(Settings.Root, "shots") };
        prefs.Save();
        var original = Forms.Cursor.Position;
        var clipboard = Clipboard.GetDataObject();
        var saved = new DataObject();
        if (clipboard != null)
            foreach (var format in new[] { DataFormats.UnicodeText, DataFormats.Bitmap, DataFormats.FileDrop, DataFormats.Html, DataFormats.Rtf })
                if (clipboard.GetDataPresent(format, false) && clipboard.GetData(format, false) is { } value) saved.SetData(format, value);

        var fixture = Fixture();
        fixtureHandle = new WindowInteropHelper(fixture).Handle;
        var area = Forms.Screen.FromPoint(original).WorkingArea;
        Native.Place(fixture, area);
        fixture.Activate();
        await Task.Delay(300);
        var canvas = Native.Frame(fixtureHandle);
        var center = new PointI(canvas.X + 400, canvas.Y + 250);
        Forms.Cursor.Position = center;
        child = Process.Start(new ProcessStartInfo(Path.GetFullPath("artifacts/Quishot/Quishot.exe")) { UseShellExecute = false })!;
        Console.WriteLine($"Started {child.StartInfo.FileName}, PID {child.Id}");
        try
        {
            var bar = await WaitFor("Quishot");
            var rect = Native.Frame(bar);
            File.WriteAllBytes(Path.Combine(Dir, "live.png"), Capture.Png(Native.Pixels(rect)));
            await Drag(new PointI(canvas.X + 100, canvas.Y + 100), new PointI(canvas.X + 100, canvas.Y + 100)); Forms.Cursor.Position = center;
            await Quick(1);
            await WaitFor("Select Window");
            await Drag(center, center);
            var editor = await WaitFor("Edit screenshot");
            var bounds = Native.Frame(editor);
            var initial = Clipboard.GetImage();
            Assert(initial?.PixelWidth == canvas.Width && initial.PixelHeight == canvas.Height, "Clipboard already has the original screenshot");
            PointI At(int x, int y) => new(bounds.X + bounds.Width / 2 + x, bounds.Y + bounds.Height / 2 + y);
            await Drag(At(-190, 0), At(-55, -72));
            await Drag(At(43, -115), At(195, 76), true);
            KeyPress(13, false);
            await Task.Delay(480);
            var latest = Directory.GetFiles(prefs.Folder, "*.png").MaxBy(File.GetLastWriteTimeUtc)!;
            var edited = Capture.LoadImage(latest);
            var pasted = Clipboard.GetImage()!;
            Assert(CountRed(edited, 0, 400) > 100 && CountRed(edited, 400, 800) > 300, "Left arrow and right box saved on opposite halves");
            Assert(CountRed(pasted, 400, 800) > 300 && CountRed(pasted, 0, 400) > 100, "Edited pixels on clipboard");
            File.Copy(latest, Path.Combine(Dir, "mouse-gestures.png"), true);
            Native.SetForegroundWindow(fixtureHandle);
            Forms.Cursor.Position = center;
            await Quick(3);
            await WaitFor("Select Region");
            await Drag(new PointI(center.X - 320, center.Y - 180), new PointI(center.X + 320, center.Y + 180));
            var controls = await WaitFor("Recording");
            // Use the module's real mouse tracking, including a click on our
            // own inert test window, so a saved movie shows a moving pointer.
            PointI OnPath(int i) => new(center.X - 170 + i * 8, center.Y - (int)(Math.Sin(i * Math.PI / 42) * 92));
            for (int i = 0; i <= 42; i++)
            {
                Forms.Cursor.Position = OnPath(i);
                await Task.Delay(26);
            }
            if (WindowFromPoint(OnPath(42)) == fixtureHandle) await Drag(OnPath(42), OnPath(42));
            await Task.Delay(120);
            Native.SetForegroundWindow(fixtureHandle);
            KeyPress(0x38);
            await Task.Delay(420);
            for (int i = 42; i >= 21; i--)
            {
                Forms.Cursor.Position = OnPath(i);
                await Task.Delay(23);
            }
            Forms.Cursor.Position = center;
            await Quick(1);
            for (int i = 0; i < 50 && !Clipboard.ContainsFileDropList(); i++) await Task.Delay(100);
            Assert(Clipboard.ContainsFileDropList(), "MP4 on clipboard");
            var video = Clipboard.GetFileDropList()[0]!;
            Probe(video, false);
            var summary = File.ReadAllText(Path.ChangeExtension(video, ".txt"));
            Assert(summary.Contains("640 × 360") && summary.Contains(" - 01.png"), "Region dimensions and marked frame");
            var mark = Path.ChangeExtension(video, null) + " - 01.png";
            File.Copy(mark, Path.Combine(Dir, "live-mark.png"), true);
            Native.SetForegroundWindow(fixtureHandle);
            KeyPress(0x39);
            await Task.Delay(200);
            Assert(Clipboard.GetText() == summary, "Agent shortcut copies the saved timeline");
            File.Copy(video, Path.Combine(Dir, "live.mp4"), true);
        }
        finally
        {
            if (!child.HasExited) { child.Kill(); child.WaitForExit(); }
            fixture.Close();
            Forms.Cursor.Position = original;
            if (saved.GetFormats().Length > 0) Clipboard.SetDataObject(saved, true);
            else Clipboard.Clear();
        }
    }

    private static int CountRed(BitmapSource image, int first, int last)
    {
        var bgra = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var data = new byte[bgra.PixelWidth * bgra.PixelHeight * 4];
        bgra.CopyPixels(data, bgra.PixelWidth * 4, 0);
        int total = 0;
        for (int i = 0; i < data.Length; i += 4)
        {
            int x = i / 4 % bgra.PixelWidth;
            if (x >= first && x < last && data[i + 2] > 247 && data[i + 1] < 96 && data[i] < 100) total++;
        }
        return total;
    }
}
