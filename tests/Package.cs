using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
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
    [DllImport("user32.dll")] private static extern nint GetWindowLongPtrW(nint hwnd, int index);
    [DllImport("user32.dll")] private static extern nint SendMessageW(nint hwnd, int message, nint wparam, nint lparam);

    private static Process child = null!;
    private static nint fixtureHandle;
    private static void VerifyTaskbarIcon(nint window)
    {
        Assert((GetWindowLongPtrW(window, -20) & 0x40000) != 0, "Windows taskbar entry is enabled");
        foreach (var size in new[] { 0, 1 })
        {
            var handle = SendMessageW(window, 0x7f, size, 0);
            Assert(handle != 0, "Windows returned a taskbar icon");
            using var actual = System.Drawing.Icon.FromHandle(handle).ToBitmap();
            using var icon = new System.Drawing.Icon("Quishot/Quishot.ico", actual.Size);
            using var original = icon.ToBitmap();
            long error = 0;
            for (int y = 0; y < actual.Height; ++y)
                for (int x = 0; x < actual.Width; ++x)
                {
                    var a = actual.GetPixel(x, y);
                    var b = original.GetPixel(x, y);
                    error += Math.Abs(a.A - b.A) + Math.Abs(a.R * a.A - b.R * b.A) / 255;
                }
            Assert(error / (actual.Width * actual.Height) < 10, $"Taskbar artwork matches the Q at {actual.Width}px");
        }
    }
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

    private static async Task Package(bool demoOnly = false, bool workflows = false, bool regionLifetime = false, bool appPicker = false, bool popup = false, bool pins = false)
    {
        if (Process.GetProcessesByName("Quishot").Length > 0) throw new Exception("Exit any running Quishot before the interactive test.");
        var prefs = new Settings { Edit = true, Folder = Path.Combine(Settings.Root, "shots") };
        if (workflows)
        {
            prefs.Edit = false;
            prefs.Privacy = true;
            prefs.Keys[Command.Repeat] = new Shortcut(System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift, System.Windows.Input.Key.F8);
            prefs.Keys[Command.Export] = new Shortcut(System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift, System.Windows.Input.Key.F9);
            prefs.Folder = Path.Combine(Settings.Root, "workflow-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(prefs.Folder);
        }
        if (pins)
        {
            prefs.Keys[Command.EditLast] = new Shortcut(System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift, System.Windows.Input.Key.F8);
            prefs.Keys[Command.PinLast] = new Shortcut(System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift, System.Windows.Input.Key.F9);
        }
        if (regionLifetime || appPicker || popup || pins)
        {
            prefs.Edit = false;
            prefs.Folder = Path.Combine(Settings.Root, (appPicker ? "apps-" : popup ? "popup-" : "regions-") + Guid.NewGuid().ToString("N"));
        }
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
        if (regionLifetime)
        {
            area = Forms.Screen.PrimaryScreen!.WorkingArea;
            fixture.Width = 1320;
            fixture.Height = 780;
        }
        Native.Place(fixture, area);
        fixture.Activate();
        await Task.Delay(300);
        var canvas = Native.Frame(fixtureHandle);
        var center = new PointI(canvas.X + 400, canvas.Y + 250);
        Forms.Cursor.Position = center;
        var launch = new ProcessStartInfo(Path.GetFullPath("artifacts/Quishot/Quishot.exe")) { UseShellExecute = false };
        if (regionLifetime) launch.ArgumentList.Add("--tray");
        child = Process.Start(launch)!;
        Console.WriteLine($"Started {child.StartInfo.FileName}, PID {child.Id}");
        try
        {
            if (regionLifetime) { await RegionLifetime(canvas, prefs.Folder); return; }
            var bar = await WaitFor("Quishot");
            VerifyTaskbarIcon(bar);
            if (demoOnly) { await PackagedDemo(bar, center); return; }
            var rect = Native.Frame(bar);
            File.WriteAllBytes(Path.Combine(Dir, "live.png"), Capture.Png(Native.Pixels(rect)));
            await Drag(new PointI(canvas.X + 100, canvas.Y + 100), new PointI(canvas.X + 100, canvas.Y + 100)); Forms.Cursor.Position = center;
            if (workflows) { await ReviewChecks(fixture, center, prefs.Folder); return; }
            if (appPicker) { await AppPickerChecks(fixture, bar, center); return; }
            if (popup) { await PopupChecks(fixture, bar, center, prefs.Folder); return; }
            if (pins) { await PinChecks(fixture, center, prefs.Folder); return; }
            await CheckDismissal(center);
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
            Assert(CountChanges(initial!, edited, 0, 400) > 100 && CountChanges(initial!, edited, 400, 800) > 300, "Left arrow and right box saved on opposite halves");
            Assert(CountChanges(edited, pasted, 0, 800) == 0, "Edited pixels on clipboard");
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
            await RecordingExport(video, mark);
            await PackagedText(fixture, center, prefs.Folder);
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

    private static async Task CheckDismissal(PointI center)
    {
        foreach (var method in new[] { "Escape", "right-click", "hotkey" })
        {
            Native.SetForegroundWindow(fixtureHandle);
            KeyPress(0x33);
            var menu = await WaitFor("Quick capture");
            if (method == "Escape") KeyPress(27, false);
            else if (method == "right-click") await Drag(center, center, true);
            else KeyPress(0x33);
            await Task.Delay(160);
            Assert(!child.HasExited && !Native.IsWindowVisible(menu), $"Quick menu dismisses with {method}");
        }
        Native.SetForegroundWindow(fixtureHandle);
        KeyPress(0x34);
        var picker = await WaitFor("Select Region");
        KeyPress(27, false);
        await Task.Delay(150);
        Assert(!child.HasExited && !Native.IsWindowVisible(picker), "Region picker dismisses with Escape");
        Native.SetForegroundWindow(fixtureHandle);
    }

    private static async Task PackagedText(Window fixture, PointI center, string folder)
    {
        async Task Verify(string scenario)
        {
            for (int i = 0; i < 60 && (!Clipboard.ContainsText() || Clipboard.GetText() != Sample); i++)
                await Task.Delay(80);
            Assert(!child.HasExited && Clipboard.GetText() == Sample, scenario);
        }

        fixture.Content = OcrContent(true);
        var start = new PointI(center.X - 205, center.Y - 70);
        var end = new PointI(center.X + 205, center.Y + 70);
        await Task.Delay(180);
        Native.SetForegroundWindow(fixtureHandle);
        var count = Directory.GetFiles(folder).Length;
        // The last selected action was Export for agent.
        await Quick(1);
        await WaitFor("Select Region");
        await Drag(start, end);
        await Verify("Quick menu copies two lines from real pixels");

        Native.SetForegroundWindow(fixtureHandle);
        Clipboard.SetText("Leave this intact");
        var reading = ScreenText.CopyAsync(Raster(OcrContent(true)));
        Clipboard.SetText("Newer copy");
        await reading;
        Assert(Clipboard.GetText() == "Newer copy", "A new clipboard item takes priority over pending OCR");
        Clipboard.SetText("Leave this intact");
        KeyPress(0x32);
        await WaitFor("Select Region");
        await Drag(start, new PointI(end.X, start.Y + 23));
        await WaitFor(ScreenText.Empty);
        Assert(Clipboard.GetText() == "Leave this intact", "Blank selection keeps clipboard intact");
        Assert(Directory.GetFiles(folder).Length == count, "Text-only regions leave no file");

        Native.SetForegroundWindow(fixtureHandle);
        KeyPress(0x32);
        await WaitFor("Select Region");
        await Drag(start, end);
        await Verify("Ctrl + Shift + 2 copies text");

        Native.SetForegroundWindow(fixtureHandle);
        KeyPress(0x34);
        await WaitFor("Select Region");
        await Drag(start, end);
        var editor = await WaitFor("Edit screenshot");
        var box = Native.Frame(editor);
        Assert(Clipboard.ContainsImage(), "Ordinary capture still copies an image");
        var editorButton = new PointI(box.Right - 75, box.Bottom - 46);
        await Drag(editorButton, editorButton);
        await Verify("Editor Copy text button");
        KeyPress(13, false);
        var confirmation = await WaitFor("Screenshot copied");
        Assert(Clipboard.ContainsImage(), "Saving the editor restores image copy");
        // The confirmation shares the notification corner with other apps.
        // Invoke the visible Copy text control directly so we never click through it.
        var toast = AutomationElement.FromHandle(confirmation);
        var copy = toast.FindFirst(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.NameProperty, "Copy text from this screenshot"));
        if (copy == null || copy.Current.IsOffscreen || !copy.Current.IsEnabled || copy.Current.ProcessId != child.Id)
            throw new Exception("Screenshot confirmation action missing");
        ((InvokePattern)copy.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        await Verify("Screenshot confirmation copies text from saved result");
    }

    private static int CountChanges(BitmapSource before, BitmapSource after, int first, int last)
    {
        byte[] Read(BitmapSource image)
        {
            var bgra = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            var data = new byte[bgra.PixelWidth * bgra.PixelHeight * 4];
            bgra.CopyPixels(data, bgra.PixelWidth * 4, 0);
            return data;
        }
        var a = Read(before);
        var b = Read(after);
        int total = 0;
        for (int i = 0; i < a.Length; i += 4)
        {
            int x = i / 4 % before.PixelWidth;
            if (x >= first && x < last && (a[i] != b[i] || a[i + 1] != b[i + 1] || a[i + 2] != b[i + 2])) total++;
        }
        return total;
    }
}
