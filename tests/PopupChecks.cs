using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using Quishot;
using Forms = System.Windows.Forms;
using PointI = System.Drawing.Point;
using RectI = System.Drawing.Rectangle;

internal static partial class Checks
{
    private static AutomationElement? FindButton(nint window, string name) =>
        AutomationElement.FromHandle(window).FindFirst(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.NameProperty, name));

    private static async Task ClickButton(nint window, string name)
    {
        var button = FindButton(window, name);
        if (button == null || button.Current.ProcessId != child.Id || button.Current.IsOffscreen || !button.Current.IsEnabled)
            throw new Exception("Button missing: " + name);
        ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        await Task.Delay(160);
    }

    private static async Task PopupChecks(Window fixture, nint bar, PointI center, string folder)
    {
        async Task Focus()
        {
            Native.SetForegroundWindow(fixtureHandle);
            Forms.Cursor.Position = center;
            await Task.Delay(150);
        }
        async Task<nint> SettingsFromMenu()
        {
            await Focus();
            await Quick(-1);
            return await WaitFor("Quishot settings");
        }
        async Task Region()
        {
            await Focus();
            KeyPress(0x34);
            await WaitFor("Select Region");
            await Drag(new PointI(center.X - 220, center.Y - 130), new PointI(center.X + 220, center.Y + 130));
        }
        async Task<nint> TransientRegion(bool quick)
        {
            await Focus();
            var grid = (System.Windows.Controls.Grid)fixture.Content;
            var bubble = new System.Windows.Controls.Border
            {
                Width = 320, Height = 136, Background = System.Windows.Media.Brushes.MidnightBlue,
                CornerRadius = new CornerRadius(12),
                Child = new System.Windows.Controls.TextBlock
                {
                    Text = "Closes on focus loss", FontSize = 20, Foreground = System.Windows.Media.Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                }
            };
            grid.Children.Add(bubble);
            void Dismiss(object? sender, EventArgs e) => grid.Children.Remove(bubble);
            fixture.Deactivated += Dismiss;
            try
            {
                await Task.Delay(180);
                var area = new RectI(center.X - 220, center.Y - 130, 440, 260);
                var before = Native.Pixels(area);
                if (quick)
                {
                    // Leave the popup clear of the menu and sample the displayed backdrop too.
                    Forms.Cursor.Position = new PointI(center.X - 360, center.Y);
                    KeyPress(0x33);
                    await WaitFor("Quick capture");
                    var visible = Native.Pixels(new RectI(center.X - 120, center.Y - 40, 240, 80));
                    var expected = new System.Windows.Media.Imaging.CroppedBitmap(before, new Int32Rect(100, 90, 240, 80));
                    Assert(!grid.Children.Contains(bubble) && CountChanges(expected, visible, 0, 240) == 0,
                        "Quick menu keeps the popup visible behind it after deactivation");
                    KeyPress(13, false);
                }
                else KeyPress(0x34);
                await WaitFor("Select Region");
                Assert(!grid.Children.Contains(bubble), "The real focus change dismissed the source popup");
                await Drag(area.Location, new PointI(area.Right, area.Bottom));
                var toast = await WaitFor("Screenshot copied");
                var captured = Clipboard.GetImage()!;
                Assert(captured.PixelWidth == 440 && captured.PixelHeight == 260 &&
                    CountChanges(before, captured, 0, 440) == 0,
                    (quick ? "Quick menu" : "Direct region") + " preserves every pixel of the dismissed popup");
                File.WriteAllBytes(Path.Combine(Dir, quick ? "quick-popup.png" : "direct-popup.png"), Capture.Png(captured));
                return toast;
            }
            finally
            {
                fixture.Deactivated -= Dismiss;
                grid.Children.Remove(bubble);
            }
        }
        async Task Annotate(nint editor, bool right = false)
        {
            var rect = Native.Frame(editor);
            int x = rect.Left + rect.Width / 2, y = rect.Top + rect.Height / 2;
            await Drag(new PointI(x - 103, y - 47), new PointI(x + 103, y + 60), right);
            KeyPress(13, false);
        }
        Assert(Native.IsWindowVisible(bar), "Capture bar starts open");
        var settings = await SettingsFromMenu();
        Assert(!Native.IsWindowVisible(bar), "Settings temporarily hides the capture bar");
        await ClickButton(settings, "Close settings");
        Assert(!Native.IsWindowVisible(settings) && Native.IsWindowVisible(bar),
            "Closing quick menu Settings restores a previously open capture bar");
        await ClickButton(bar, "Hide to tray   Esc");
        Assert(!Native.IsWindowVisible(bar), "Capture bar starts hidden for the second check");
        settings = await SettingsFromMenu();
        var mic = FindButton(settings, "Change microphone")!.Current.BoundingRectangle;
        var centerMic = new PointI((int)(mic.Left + mic.Width / 2), (int)(mic.Top + mic.Height / 2));
        var micArea = new RectI((int)mic.Left, (int)mic.Top, (int)mic.Width, (int)mic.Height);
        var before = Native.Pixels(micArea);
        await Drag(centerMic, centerMic);
        await WaitFor("Choose an app");
        await Drag(centerMic, centerMic);
        await Task.Delay(200);
        var outside = new PointI(centerMic.X - 180, centerMic.Y);
        await Drag(outside, outside);
        var after = Native.Pixels(micArea);
        Assert(!Settings.Load().Voice && Settings.Load().Mic == null && CountChanges(before, after, 0, before.PixelWidth) == 0,
            "Selecting the default mic and clicking away leaves no outline or audio activation");
        KeyPress(9, false);
        await Task.Delay(160);
        Assert(AutomationElement.FocusedElement.Current.ProcessId == child.Id, "Tab still navigates Settings");
        await ClickButton(settings, "Done");
        Assert(!child.HasExited && !Native.IsWindowVisible(settings) && !Native.IsWindowVisible(bar),
            "Closing Settings from the quick menu leaves the capture bar hidden");
        var popup = await TransientRegion(true);
        var original = Clipboard.GetImage()!;
        var file = Directory.GetFiles(folder).Single();
        Assert(original.PixelWidth == 440 && CountChanges(original, Capture.LoadImage(file), 0, 440) == 0,
            "Edit off copies and saves the original immediately");
        Clipboard.SetText("A newer clipboard item");
        await ClickButton(popup, "Edit screenshot");
        var editor = await WaitFor("Edit screenshot");
        Assert(FindButton(editor, "Copy and save changes   Enter") != null, "Saved screenshot uses Copy & save");
        await Annotate(editor);
        popup = await WaitFor("Screenshot copied");
        var edited = Clipboard.GetImage()!;
        Assert(Directory.GetFiles(folder).Single() == file && CountChanges(original, edited, 0, 440) > 100 &&
            CountChanges(edited, Capture.LoadImage(file), 0, 440) == 0, "Pencil updates the same PNG and clipboard from the popup image");
        var saved = File.ReadAllBytes(file);
        await ClickButton(popup, "Edit screenshot");
        await WaitFor("Edit screenshot");
        Clipboard.SetText("Keep this");
        KeyPress(27, false);
        await Task.Delay(200);
        Assert(saved.SequenceEqual(File.ReadAllBytes(file)) && Clipboard.GetText() == "Keep this", "Escape leaves file and clipboard unchanged");

        settings = await SettingsFromMenu();
        await ClickButton(settings, "Capture");
        await ClickButton(settings, "Save screenshots on");
        await ClickButton(settings, "Done");
        Assert(!Settings.Load().SaveScreenshots, "Clipboard-only setting persisted");
        popup = await TransientRegion(false);
        Assert(FindButton(popup, "Open captures") == null && FindButton(popup, "Copy the path and any marked moments") == null &&
            FindButton(popup, "Copy text from this screenshot") != null, "Clipboard-only confirmation keeps OCR and omits file actions");
        await ClickButton(popup, "Edit screenshot");
        editor = await WaitFor("Edit screenshot");
        Assert(FindButton(editor, "Copy changes   Enter") != null, "Clipboard-only editor offers Copy");
        var plain = Clipboard.GetImage()!;
        await Annotate(editor, true);
        await WaitFor("Screenshot copied");
        Assert(CountChanges(plain, Clipboard.GetImage()!, 0, 440) > 100, "Pencil edits clipboard-only screenshots");
        var sequence = ScreenText.GetClipboardSequenceNumber();
        await Focus();
        KeyPress(0x39);
        await WaitFor("Clipboard only. Paste the screenshot directly.");
        Assert(ScreenText.GetClipboardSequenceNumber() == sequence, "Previous file is never handed off");

        settings = await SettingsFromMenu();
        await ClickButton(settings, "Edit after capture off");
        await ClickButton(settings, "Done");
        await Region();
        await Annotate(await WaitFor("Edit screenshot"));
        await WaitFor("Screenshot copied");
        Assert(CountChanges(plain, Clipboard.GetImage()!, 0, 440) > 100, "Automatic editing still works in clipboard-only mode");
        settings = await SettingsFromMenu();
        await ClickButton(settings, "Capture");
        await ClickButton(settings, "Privacy mode off");
        await ClickButton(settings, "Done");
        Clipboard.SetText("Pending review");
        await Region();
        editor = await WaitFor("Edit screenshot");
        Assert(Clipboard.GetText() == "Pending review", "Privacy review still precedes clipboard-only copying");
        await Annotate(editor);
        popup = await WaitFor("Screenshot copied");
        var reviewed = Clipboard.GetImage()!;
        Assert(Pixel(reviewed, 220, 130) == 0, "Only the redacted image is copied");
        Assert(Directory.GetFiles(folder).Single() == file && saved.SequenceEqual(File.ReadAllBytes(file)),
            "Clipboard-only captures and edits left the folder unchanged");
        await ClickButton(popup, "Pin screenshot");
        var pin = await WaitFor("Pinned screenshot");
        var pinMiddle = Native.Frame(pin);
        var from = new PointI(pinMiddle.X + pinMiddle.Width / 2, pinMiddle.Y + pinMiddle.Height / 2);
        await Drag(from, center);
        await Focus();
        KeyPress(0x37);
        await WaitFor("Select Region");
        await Drag(new PointI(center.X - 220, center.Y - 130), new PointI(center.X + 220, center.Y + 130));
        await WaitFor("Recording");
        Assert(!Native.IsWindowVisible(pin), "Pin is hidden while recording");
        await Focus();
        await Task.Delay(480);
        KeyPress(0x38);
        await Task.Delay(420);
        KeyPress(0x37);
        var finished = await WaitFor("Recording copied");
        Assert(Native.IsWindowVisible(pin), "Pin is restored after recording");
        var movie = Clipboard.GetFileDropList()[0]!;
        Probe(movie, false);
        Assert(Path.GetDirectoryName(movie) == folder && File.Exists(Path.ChangeExtension(movie, null) + " - 01.png") &&
            FindButton(finished, "Edit screenshot") == null && FindButton(finished, "Pin screenshot") == null,
            "Save screenshots off still saves video and marks without screenshot actions");
        var still = Capture.LoadImage(Path.ChangeExtension(movie, null) + " - 01.png");
        Assert(Pixel(still, 220, 130) != 0, "A marked video frame shows the scene beneath the redaction on the pin");
        Native.SetForegroundWindow(pin);
        await Task.Delay(150);
        KeyPress(27, false);
        await Task.Delay(150);
        await Focus();
        Clipboard.SetText("Unrelated text");
        await Region();
        await WaitFor("Edit screenshot");
        KeyPress(27, false);
        await Task.Delay(160);
        await Focus();
        await Quick(-3);
        editor = await WaitFor("Edit screenshot");
        Assert(FindButton(editor, "Copy changes   Enter") != null, "Last screenshot retains clipboard-only behavior");
        KeyPress(13, false);
        await WaitFor("Screenshot copied");
        Assert(CountChanges(reviewed, Clipboard.GetImage()!, 0, 440) == 0 && Directory.GetFiles(folder, "*.png").Length == 2,
            "Recording, unrelated text and canceled review preserve only the confirmed redacted screenshot");
    }
}
