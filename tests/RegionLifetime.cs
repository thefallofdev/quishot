using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using Quishot;
using Forms = System.Windows.Forms;
using PointI = System.Drawing.Point;
using RectI = System.Drawing.Rectangle;

internal static partial class Checks
{
    [StructLayout(LayoutKind.Sequential)]
    private struct NotifyIconIdentifier
    {
        public int Size;
        public nint Window;
        public uint Id;
        public Guid Guid;
    }

    [DllImport("shell32.dll")]
    private static extern int Shell_NotifyIconGetRect(ref NotifyIconIdentifier icon, out RectI rect);

    private static bool TrayIconPresent()
    {
        // The tray icon is registered against a separate, hidden WinForms
        // window. Checking the capture bar alone misses a disappeared icon.
        var icon = new NotifyIconIdentifier { Size = Marshal.SizeOf<NotifyIconIdentifier>(), Id = 1 };
        foreach (var hwnd in Native.WindowOrder().Keys)
        {
            GetWindowThreadProcessId(hwnd, out int owner);
            if (owner != child.Id) continue;
            icon.Window = hwnd;
            if (Shell_NotifyIconGetRect(ref icon, out _) >= 0) return true;
        }
        return false;
    }

    private static async Task RegionLifetime(RectI canvas, string folder)
    {
        var start = new PointI(canvas.X + 40, canvas.Y + 40);
        var end = new PointI(start.X + 1216, start.Y + 687);
        if (!canvas.Contains(end)) throw new Exception("Fixture must fit the region");
        await Task.Delay(1300);
        async Task Focus()
        {
            Native.SetForegroundWindow(fixtureHandle);
            await Task.Delay(100);
            if (GetForegroundWindow() != fixtureHandle)
                await Drag(start, start);
            if (new[] {start, end}.Any(point => WindowFromPoint(point) != fixtureHandle))
                throw new Exception("Test window is obscured");
        }
        async Task<nint> Reopen()
        {
            using var reopen = Process.Start(new ProcessStartInfo(child.StartInfo.FileName) { UseShellExecute = false })!;
            var bar = await WaitFor("Quishot");
            Assert(TrayIconPresent(), "Windows reports the Q in the notification area while the bar is open");
            return bar;
        }
        int count = 0;
        await Focus();
        Assert(TrayIconPresent(), "Tray startup registered the Q with Windows");
        var host = await Reopen();
        foreach (var action in new[] { "quick from bar", "quick from tray", "bar", "hotkey" })
        {
            if (count > 0) await Focus();
            if (action.StartsWith("quick")) await Quick(0);
            else if (action == "bar")
            {
                var bar = Native.Frame(await Reopen());
                var button = new PointI(bar.Right - 96, bar.Bottom - 59);
                await Drag(button, button);
            }
            else KeyPress(0x34);
            await WaitFor("Select Region");
            Assert(!Native.IsWindowVisible(host) && TrayIconPresent(), "Only the capture bar hides when the picker opens");
            await Drag(start, end);
            var toast = await WaitFor("Screenshot copied");
            var image = Clipboard.GetImage()!;
            var files = Directory.GetFiles(folder, "*.png");
            Assert(files.Length == ++count && image.PixelWidth == 1216 && image.PixelHeight == 687 &&
                CountChanges(Capture.LoadImage(files.MaxBy(File.GetLastWriteTimeUtc)!), image, 0, 1216) == 0,
                $"{action} copied and saved the same 1216 × 687 region");
            if (count is 1 or 2)
            {
                await Task.Delay(4650);
                if (child.HasExited) throw new Exception($"Exit after {action}: {child.ExitCode:X8}");
                Assert(!Native.IsWindowVisible(toast), "Confirmation dismissed automatically");
            }
            child.Refresh();
            Assert(!child.HasExited && child.Responding && TrayIconPresent(), $"PID {child.Id} and tray Q still available after {action}");
        }
        await Focus();
        KeyPress(0x33);
        await WaitFor("Quick capture");
        KeyPress(27, false);
        await Task.Delay(250);
        Assert(!child.HasExited, "Quick menu still works after repeated screenshots");
        Assert(await Reopen() == host, "The shortcut restores the original taskbar window");
    }
}
