using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform;
using SkiaSharp;

namespace Quishot.Desktop;

internal sealed partial class MainWindow
{
    // Exercise the normal crop, clipboard, save and confirmation with synthetic pixels only.
    private async Task CheckFinish(Screen screen, nint display, Action<string> log, Action<bool, string> check)
    {
        Hide();
        using var pattern = new SKBitmap(2880, 1800, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(pattern);
        canvas.Clear(SKColors.White);
        using var paint = new SKPaint { IsAntialias = true };
        using var font = new SKFont(SKTypeface.Default, 26);
        for (int y = 0; y < 1800; y += 45)
        {
            paint.Color = y % 2 == 0 ? SKColors.Lavender : SKColors.White;
            canvas.DrawRect(0, y, 2880, 45, paint);
            paint.Color = SKColors.DarkSlateBlue;
            for (int x = 0; x < 2800; x += 480)
                canvas.DrawText($"Quishot  {x} / {y}  Region test", x + 20, y + 35, SKTextAlign.Left, font, paint);
        }
        using var source = Raster.Copy(pattern);
        var clock = new System.Diagnostics.Stopwatch();
        long savedAt = 0, copied = 0;
        Result.PropertyChanged += (_, e) =>
        {
            if (e.Property.Name != "Text") return;
            if (Result.Text == "Saved") savedAt = clock.ElapsedMilliseconds;
            if (Result.Text is "Copied" or "Saved and copied" && copied == 0) copied = clock.ElapsedMilliseconds;
        };
        for (int i = 0; i < 7; i++)
        {
            prefs.SaveImages = i < 6;
            var overlay = new Selection(screen, display, source, null);
            var picked = overlay.Pick();
            await Task.Delay(180);
            overlay.Press(new Point(0, 0));
            savedAt = copied = 0;
            clock.Restart();
            overlay.Release(new Point(overlay.Bounds.Width * 2 / 3, overlay.Bounds.Height * .6));
            var area = await picked ?? throw new IOException("No selection");
            var closed = clock.ElapsedMilliseconds;
            var image = Selection.Crop(source, area.Bounds);
            var cropped = clock.ElapsedMilliseconds;
            long shown = 0;
            await Run(() => Accept(image, Scope.Region, () =>
            {
                ConfirmShot();
                shown = clock.ElapsedMilliseconds;
                if (i == 5) toast!.Pin.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            }));
            if (shown == 0 || copied == 0 || shown < copied) throw new IOException("Missing copy confirmation");
            log($"{i + 1} {image.PixelSize}: close {closed}, crop {cropped}, saved {savedAt}, copied {copied}, toast {shown} ms");
            using var pasted = await SystemClipboard.TryGetBitmapAsync();
            if (pasted == null || pasted.PixelSize != image.PixelSize || SampleColors(pasted) != SampleColors(image))
                throw new IOException("Clipboard pixels differ");
            if (prefs.SaveImages != (saved?.Current == true)) throw new IOException("Unexpected file state");
            if (prefs.SaveImages)
            {
                using var png = new Avalonia.Media.Imaging.Bitmap(saved!.Path);
                using var actual = Raster.Read(png);
                using var expected = Raster.Read(image);
                if (!actual.GetPixelSpan().SequenceEqual(expected.GetPixelSpan())) throw new IOException("Saved pixels differ");
            }
            if (i == 5)
            {
                check(pins.Count == 1, "Immediate Pin click retained during save");
                pins.Single().Close();
            }
            toast?.Close();
        }
        check(true, "Clipboard round trips and save modes");
    }
}
