using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using Quishot;
using Forms = System.Windows.Forms;
using PointI = System.Drawing.Point;
using RectI = System.Drawing.Rectangle;

internal static partial class Checks
{
    private static async Task PinChecks(Window fixture, PointI center, string folder)
    {
        async Task Focus()
        {
            Native.SetForegroundWindow(fixtureHandle);
            Forms.Cursor.Position = center;
            await Task.Delay(180);
        }
        async Task Select()
        {
            KeyPress(0x34);
            await WaitFor("Select Region");
            await Drag(new PointI(center.X - 210, center.Y - 120), new PointI(center.X + 210, center.Y + 120));
        }
        static PointI Mid(RectI rect) => new(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
        static async Task Annotate(nint window)
        {
            var p = Mid(Native.Frame(window));
            await Drag(new PointI(p.X - 120, p.Y - 50), new PointI(p.X + 75, p.Y + 50));
            KeyPress(13, false);
        }
        fixture.Content = null;
        fixture.Background = Brushes.Teal;
        await Focus();
        KeyPress(0x77);
        await WaitFor("Take a screenshot first.");
        await Focus();
        await Select();
        var popup = await WaitFor("Screenshot copied");
        var png = Directory.GetFiles(folder).Single();
        var before = Capture.LoadImage(png);
        await Task.Delay(4300);
        Assert(!Native.IsWindowVisible(popup), "Screenshot confirmation has timed out");
        await Focus();
        await Quick(-3);
        var editor = await WaitFor("Edit screenshot");
        await Annotate(editor);
        await WaitFor("Screenshot copied");
        var result = Clipboard.GetImage()!;
        Assert(Directory.GetFiles(folder).Single() == png && CountChanges(before, result, 0, 420) > 100 &&
            CountChanges(result, Capture.LoadImage(png), 0, 420) == 0, "Edit last updates the same PNG and clipboard after timeout");

        Clipboard.SetText("Text copied after the screenshot");
        var sequence = ScreenText.GetClipboardSequenceNumber();
        await Focus();
        await Quick(-2);
        var pin = await WaitFor("Pinned screenshot");
        var frame = Native.Frame(pin);
        Assert((GetWindowLongPtrW(pin, -20) & 8) != 0 && ScreenText.GetClipboardSequenceNumber() == sequence,
            "Pin is topmost without modifying the clipboard");
        var mid = Mid(frame);
        Forms.Cursor.Position = mid;
        await Task.Delay(160);
        Assert(WindowFromPoint(mid) == pin, "Pin receives its own pointer input");
        mouse_event(0x800, 0, 0, 120, 0);
        await Task.Delay(220);
        var zoom = Native.Frame(pin);
        Assert(zoom.Width > frame.Width && zoom.Height > frame.Height && Math.Abs(Mid(zoom).X - mid.X) <= 2,
            "Wheel resizes around the pointer");
        await Drag(mid, mid);
        await Drag(mid, mid);
        var reset = Native.Frame(pin);
        Assert(reset.Size == frame.Size, "Double-click restores the original size");
        await Task.Delay(520);
        mid = Mid(reset);
        await Drag(mid, new PointI(mid.X + 90, mid.Y + 50));
        var moved = Native.Frame(pin);
        Assert(Math.Abs(moved.X - reset.X - 90) < 4 && Math.Abs(moved.Y - reset.Y - 50) < 4,
            "Dragging moves the floating screenshot");
        fixture.Background = Brushes.Coral;
        await Task.Delay(200);
        await Select();
        popup = await WaitFor("Screenshot copied");
        var clean = Clipboard.GetImage()!;
        Assert(Pixel(clean, 210, 120) == 0xff7f50 && Native.IsWindowVisible(pin), "Pins stay out of screenshots and return after capture");
        await ClickButton(popup, "Pin screenshot");
        var second = GetForegroundWindow();
        Assert(second != pin && Ours(second) && Native.IsWindowVisible(pin) &&
            FindButton(second, "Close pin   Esc") != null, "Popup pin and quick-menu pin coexist");
        KeyPress(27, false);
        await Task.Delay(180);
        Assert(!Native.IsWindowVisible(second) && Native.IsWindowVisible(pin), "Closing one pin leaves the other open");
        Native.SetForegroundWindow(pin);
        await Task.Delay(170);
        KeyPress(27, false);
        await Task.Delay(180);
        Assert(!Native.IsWindowVisible(pin), "Escape closes the active pin");

        await Focus();
        KeyPress(0x78);
        pin = await WaitFor("Pinned screenshot");
        Forms.Cursor.Position = Mid(Native.Frame(pin));
        await Task.Delay(160);
        await ClickButton(pin, "Close pin   Esc");
        Assert(!Native.IsWindowVisible(pin), "Pin shortcut and close button work");

        var latest = Directory.GetFiles(folder).Single(f => f != png);
        File.SetLastWriteTimeUtc(latest, DateTime.UtcNow.AddMinutes(-5));
        var external = File.ReadAllBytes(latest);
        await Focus();
        KeyPress(0x77);
        editor = await WaitFor("Edit screenshot");
        Assert(FindButton(editor, "Copy changes   Enter") != null, "Changed file reopens as a clipboard-only edit");
        await Annotate(editor);
        await WaitFor("Screenshot copied");
        Assert(File.ReadAllBytes(latest).SequenceEqual(external) && CountChanges(clean, Clipboard.GetImage()!, 0, 420) > 100,
            "Reopening never overwrites an externally changed PNG");
    }
}
