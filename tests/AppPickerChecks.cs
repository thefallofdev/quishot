using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Media;
using Quishot;
using Forms = System.Windows.Forms;
using PointI = System.Drawing.Point;

internal static partial class Checks
{
    private static async Task AppPickerChecks(Window fixture, nint bar, PointI center)
    {
        var log = Path.Combine(Settings.Root, "session.log");
        var initial = File.ReadAllText(log);
        Assert(initial.Contains($"pid={child.Id} start"), "Primary instance recorded startup");
        fixture.Content = null;
        fixture.Background = Brushes.Coral;
        var front = new Window { Title = "Quishot teal test panel", Background = Brushes.Teal,
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Width = 300, Height = 210, Topmost = true };
        front.Show();
        var handle = new WindowInteropHelper(front).Handle;
        var back = fixtureHandle;
        async Task Focus(bool covered = false)
        {
            // The shell restores the previous foreground window when the quick
            // menu closes. Keep the intended topmost fixture active as well.
            fixtureHandle = covered ? back : handle;
            Native.SetForegroundWindow(fixtureHandle);
            Native.SetWindowPos(fixtureHandle, -1, center.X - (covered ? 400 : 150),
                center.Y - (covered ? 250 : 105), covered ? 800 : 300, covered ? 500 : 210, 0x10);
            Forms.Cursor.Position = center;
            await Task.Delay(200);
            if (WindowFromPoint(center) != fixtureHandle) throw new Exception("Incorrect window order");
        }
        static async Task ClickButton(nint window, string name)
        {
            var button = AutomationElement.FromHandle(window).FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.NameProperty, name));
            if (button == null || button.Current.ProcessId != child.Id || button.Current.IsOffscreen)
                throw new Exception("Button missing: " + name);
            ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            await Task.Delay(150);
        }
        try
        {
            await Focus();
            await Quick(2);
            await WaitFor("Select App");
            var spot = new System.Drawing.Rectangle(center.X - 265, center.Y - 95, 4, 4);
            int dimmed = Pixel(Native.Pixels(spot), 1, 1);
            Forms.Cursor.Position = new PointI(center.X - 240, center.Y);
            await Task.Delay(200);
            int bright = Pixel(Native.Pixels(spot), 1, 1);
            Console.WriteLine($"App hover background #{dimmed:X6} then #{bright:X6}");
            Assert(Contrast.Luminance(bright) > Contrast.Luminance(dimmed) * 2, "App hover moves the highlight across two windows");
            await Drag(center, center);
            await WaitFor("Screenshot copied");
            var shot = Clipboard.GetImage()!;
            Assert(shot.PixelWidth == 300 && shot.PixelHeight == 210 && Pixel(shot, 12, 12) == 0x008080,
                "App click captures the selected window without the overlay");
            await Focus(covered: true);
            KeyPress(0x39);
            await Task.Delay(180);
            Assert(Clipboard.GetText().StartsWith("App screenshot"), "Hover selection preserves App in the agent brief");
            await Quick(0);
            var picker = await WaitFor("Select App");
            KeyPress(9, false);
            var list = await WaitFor("Choose an app");
            Assert(!Native.IsWindowVisible(picker), "Tab replaces hover with the list");
            // Only interact with the known, completely covered test window.
            AutomationElement? row = null;
            for (int i = 0; i < 100 && row == null; i++)
            {
                row = AutomationElement.FromHandle(list).FindFirst(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.NameProperty, front.Title));
                if (row != null) break;
                KeyPress(40, false);
                await Task.Delay(55);
            }
            if (row == null) throw new Exception("Covered test window is missing from the app list");
            var item = row.Current.BoundingRectangle;
            var point = new PointI((int)item.Left + 8, (int)item.Top + 3);
            if (WindowFromPoint(point) != list) throw new Exception("App row obstructed");
            await Drag(point, point);
            await WaitFor("Screenshot copied");
            shot = Clipboard.GetImage()!;
            Assert(shot.PixelWidth == 300 && Pixel(shot, 12, 12) == 0x008080, "Tab can capture an obscured app");

            await Focus();
            await Quick(4);
            await WaitFor("Select App");
            await Drag(center, center);
            await WaitFor("Recording");
            await Focus();
            KeyPress(0x38);
            await Task.Delay(500);
            KeyPress(0x37);
            await WaitFor("Recording copied");
            var movie = Clipboard.GetFileDropList()[0]!;
            Probe(movie, false);
            var mark = Capture.LoadImage(Path.ChangeExtension(movie, null) + " - 01.png");
            Assert(mark.PixelWidth == 300 && mark.PixelHeight == 210 && Pixel(mark, 15, 15) == 0x008080,
                "Record App uses the hovered window");

            await Focus();
            KeyPress(0x35);
            var window = await WaitFor("Select Window");
            KeyPress(9, false);
            await Task.Delay(160);
            Assert(GetForegroundWindow() == window, "Window stays hover-only");
            KeyPress(27, false);
            await Task.Delay(180);
            using var second = Process.Start(new ProcessStartInfo(child.StartInfo.FileName) { UseShellExecute = false })!;
            await WaitFor("Quishot");
            Assert(File.ReadAllText(log) == initial, "Second launch and capture actions leave the session log untouched");
            await ClickButton(bar, "Settings and shortcuts");
            var settings = await WaitFor("Quishot settings");
            await ClickButton(settings, "Capture");
            await ClickButton(settings, "Highlight windows on");
            await ClickButton(settings, "Done");
            await WaitFor("Quishot");
            await ClickButton(bar, "App");
            await ClickButton(bar, "Capture");
            await WaitFor("Choose an app");
            Assert(!Settings.Load().HighlightWindows, "App opens the list directly with highlighting off");
            KeyPress(27, false);
            await Task.Delay(170);
            using var third = Process.Start(new ProcessStartInfo(child.StartInfo.FileName) { UseShellExecute = false })!;
            await WaitFor("Quishot");
            await ClickButton(bar, "Settings and shortcuts");
            await ClickButton(await WaitFor("Quishot settings"), "Quit Quishot");
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            var clean = File.ReadAllText(log);
            Assert(child.ExitCode == 0 && clean.Contains("quit-requested settings") && clean.Contains("exit-complete code=0"),
                "Clean quit recorded without capture data");
        }
        finally { fixtureHandle = back; front.Close(); }
    }
}
