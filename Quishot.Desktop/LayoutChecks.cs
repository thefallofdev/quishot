using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.VisualTree;

namespace Quishot.Desktop;

internal sealed partial class MainWindow
{
    // Exercise the real controls without reading the desktop, using the clipboard or starting a microphone.
    private async Task CheckLayout(Action<string, double, bool> render, Action<bool, string> check, string? nativeFolder)
    {
        async Task Sample(string name, bool measure = false)
        {
            await Task.Delay(240);
            if (measure && Bounds.Size != new Size(414, video && OperatingSystem.IsMacOS() ? 258 : 220))
                throw new InvalidOperationException($"Unexpected panel size {Bounds.Size}");
            foreach (var label in this.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible))
            {
                var pos = label.TranslatePoint(default, this)!.Value;
                if (pos.X < 0 || pos.Y < 0 || pos.X + label.Bounds.Width > Bounds.Width ||
                    pos.Y + label.Bounds.Height > Bounds.Height || label.TextLayout.Width > label.Bounds.Width + 1 ||
                    label.TextLayout.TextLines.Any(l => l.HasCollapsed))
                    throw new InvalidOperationException($"Clipped label in {name}: {label.Text}");
            }
            foreach (var scale in new[] { 1.0, 1.25, 1.5, 2.0 }) render($"{name}-{scale * 100:0}", scale, measure);
            check(true, $"{name} layout at {Bounds.Size}");
            if (nativeFolder == null || !measure) return;

            // The native check requests only this process's panel from the compositor.
            var display = PlatformCapture.Display(this);
            var screen = Screens.ScreenFromWindow(this)!;
            var windows = await PlatformCapture.Windows(display, screen, screen.Bounds.Size);
            var owner = windows.FirstOrDefault(w => w.Pid == Environment.ProcessId && w.Width >= 400 &&
                Math.Abs(w.Height - w.Width * Bounds.Height / Bounds.Width) < 2)
                ?? throw new InvalidOperationException("Could not identify the preview panel.");
            using var native = await PlatformCapture.Take(display, owner);
            native.Save(Path.Combine(nativeFolder, name + "-native.png"), PngBitmapEncoderOptions.Default);
            CheckButtonPixels(native, native.PixelSize.Width / Bounds.Width, _ => { });
            check(true, $"Native panel {native.PixelSize}");
        }

        await Sample("photo", true);
        MovieTab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Select(Scope.Window);
        check(video && !Mic.IsChecked.GetValueOrDefault() && !EditAfter.IsVisible && Mic.IsVisible, "Record tab starts with mic off");
        await Sample("record", true);
        Mic.IsChecked = true;
        Select(Scope.Screen);
        await Sample("screen", true);

        RecordingLayout(true);
        Elapsed.Text = "00:01";
        MarkLabel.Text = "#1";
        await Sample("controls");
        check(Bounds.Size == new Size(237, 54), "Compact recording bar");
        RecordingLayout(true, true);
        MarkCount.Text = "No mic signal";
        Elapsed.Text = "83:45";
        await Sample("narration");
        check(Bounds.Size == new Size(350, 54), "Narration recording bar");
        RecordingLayout(false);
        Result.Text = "Video saved";
        Dimensions.Text = "2880 × 1800  ·  2 marks";
        Recent.IsVisible = Brief.IsEnabled = MovieIcon.IsVisible = IncludeVideo.IsVisible = true;
        CopyLast.IsVisible = false;
        await Sample("finished");
        PhotoTab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check(!video && !Mic.IsVisible && EditAfter.IsVisible, "Screenshot tab restores edit switch");
        prefs.SaveImages = false;
        Select(Scope.Region);
        Result.Text = "Saved and copied";
        Dimensions.Text = "2880 × 1800 px";
        CopyLast.IsVisible = true;
        MovieIcon.IsVisible = IncludeVideo.IsVisible = false;
        ShowUpdate("Update available · v0.7.0-preview.2", new ReleaseResult("v0.7.0-preview.2"));
        await Sample("recent");
    }

    // Layout boxes can be centered even when the font's visible pixels sit high.
    // Use the initial capital for vertical alignment so the p in Capture does not bias the result.
    private void CheckButtonPixels(Bitmap image, double scale, Action<string> log)
    {
        if (Math.Abs(image.PixelSize.Height - Bounds.Height * scale) > 1)
            throw new InvalidOperationException("Panel and capture aspect ratios differ.");
        using var pixels = new WriteableBitmap(image.PixelSize, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using var data = pixels.Lock();
        image.CopyPixels(data);
        foreach (var button in new[] { PhotoTab, MovieTab, Shoot })
        {
            var label = button.GetVisualDescendants().OfType<TextBlock>().Single();
            var icon = button.GetVisualDescendants().OfType<Viewbox>().Single();
            var center = button.TranslatePoint(new Rect(button.Bounds.Size).Center, this)!.Value;
            var textX = label.TranslatePoint(default, this)!.Value.X;
            var iconX = icon.TranslatePoint(default, this)!.Value.X;
            int Px(double value) => (int)Math.Round(value * scale);
            Rect Ink(double start, double width)
            {
                if (Px(start) < 0 || Px(start + width) > image.PixelSize.Width || Px(center.Y - 11) < 0 ||
                    Px(center.Y + 11) > image.PixelSize.Height)
                    throw new InvalidOperationException($"Clipped control {button.Name}");
                int left = image.PixelSize.Width, right = -1, top = image.PixelSize.Height, bottom = -1;
                for (int y = Px(center.Y - 11); y < Px(center.Y + 11); y++)
                for (int x = Px(start); x < Px(start + width); x++)
                {
                    var green = Marshal.ReadByte(data.Address, y * data.RowBytes + x * 4 + 1);
                    // At 1x the gray Return stem covers half of two adjacent pixels.
                    if (button == Shoot ? green > 190 : green < 135) continue;
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                    top = Math.Min(top, y);
                    bottom = Math.Max(bottom, y);
                }
                if (right < left) throw new InvalidOperationException($"Missing content in {button.Name}");
                return new Rect(left / scale, top / scale, (right + 1 - left) / scale, (bottom + 1 - top) / scale);
            }
            var glyph = Ink(iconX, icon.Bounds.Width);
            var text = Ink(textX, label.Bounds.Width);
            var cap = Ink(textX, 10);
            var dx = (Math.Min(text.Left, glyph.Left) + Math.Max(text.Right, glyph.Right)) / 2 - center.X;
            var dy = cap.Center.Y - center.Y;
            var iconDy = glyph.Center.Y - center.Y;
            if (Math.Abs(dx) > 1.5 || Math.Abs(dy) > 1.25 || Math.Abs(iconDy) > 1.25 || Math.Abs(dy - iconDy) > 1.5)
                throw new InvalidOperationException($"Off-center {button.Name} at {scale}x. Group X {dx}, text Y {dy}, icon Y {iconDy}");
            if (scale == 2) log($"{button.Name} offset in points — group X {dx:0.##}, text Y {dy:0.##}, icon Y {iconDy:0.##}");
        }
    }
}
