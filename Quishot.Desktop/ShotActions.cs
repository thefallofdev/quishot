using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;

namespace Quishot.Desktop;

internal sealed partial class MainWindow
{
    private void RememberColor(string? color)
    {
        if (prefs.AnnotationColor == color) return;
        prefs.AnnotationColor = color;
        Persist();
    }

    private Capture? lastFile;
    private Bitmap? recordThumbnail;
    private readonly List<ShotPin> pins = [];
    private Confirmation? toast;

    // The original never enters the recent item, pasteboard or storage before
    // privacy approval. OCR only receives the final opaque, flattened pixels.
    private async Task<bool> ReviewNew(Bitmap original, Scope scope, bool textOnly)
    {
        Bitmap? owned = original;
        try
        {
            if (prefs.Privacy)
            {
                var review = new ReviewWindow(original, true, textOnly, prefs.SaveImages, prefs.AnnotationColor, RememberColor);
                var approved = await review.Review();
                if (approved == null) return false;
                original.Dispose();
                owned = approved;
                textOnly = review.AsText;
            }
            if (textOnly) { await ReadText(owned); return false; }
            var image = owned;
            owned = null;
            bool edit = prefs.EditAfter && !prefs.Privacy;
            await Accept(image, scope, edit || checkingPattern ? null : ConfirmShot);
            if (edit) await EditLast();
            return true;
        }
        finally { owned?.Dispose(); }
    }

    private async Task EditLast()
    {
        if (last == null) return;
        toast?.Close();
        var file = prefs.SaveImages && lastFile?.Current == true ? lastFile : null;
        var dialog = new ReviewWindow(last, false, false, file != null, prefs.AnnotationColor, RememberColor);
        var next = await dialog.Review();
        if (next == null) return;
        if (dialog.AsText) { using (next) await ReadText(next); return; }
        try
        {
            if (file != null)
            {
                using var bytes = new MemoryStream();
                next.Save(bytes, PngBitmapEncoderOptions.Default);
                var tmp = file.Path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                CaptureFile.WriteNew(tmp, bytes.ToArray());
                try
                {
                    if (!file.Current) throw new IOException("Screenshot changed. The existing file was left alone.");
                    File.Replace(tmp, file.Path, null);
                    file = new Capture(file.Path, file.Scope, file.Width, file.Height);
                }
                finally { File.Delete(tmp); }
            }
        }
        catch { next.Dispose(); throw; }
        var old = last;
        last = next;
        Thumbnail.Source = next;
        old.Dispose();
        recordThumbnail?.Dispose();
        recordThumbnail = null;
        lastFile = saved = file;
        CopyLast.IsVisible = Recent.IsVisible = true;
        IncludeVideo.IsVisible = MovieIcon.IsVisible = false;
        Export.Content = saved == null ? "Save PNG" : "Export for agent";
        Brief.IsEnabled = saved != null;
        Dimensions.Text = $"{next.PixelSize.Width} × {next.PixelSize.Height} px";
        await Copy();
        Notify("Edits copied", true);
    }

    private async Task ReadText(Bitmap image)
    {
        var before = LocalText.Version();
        var text = await LocalText.Read(image);
        if (text.Length == 0) { Notify("No text found. Try a tighter selection."); return; }
        if (LocalText.Version() != before) { Notify("Kept your newer clipboard item."); return; }
        await SystemClipboard.SetTextAsync(text);
        Notify("Text copied");
    }

    private async Task CopyMovie(Capture file)
    {
        var storage = await StorageProvider.TryGetFileFromPathAsync(file.Path);
        if (storage == null || !file.Current) throw new IOException("Video saved. Open captures to find it.");
        using (storage) await SystemClipboard.SetFileAsync(storage);
        Result.Text = "Video copied";
        Notify("Recording copied", fileActions: true, playback: () => { if (!file.OpenVideo()) Notify("Could not open this recording. Check the saved file."); });
    }

    private void PinLast()
    {
        if (last == null) { Notify("Take a screenshot first."); return; }
        toast?.Close();
        using var pixels = Raster.Read(last);
        var pin = new ShotPin(Raster.Copy(pixels));
        pin.Closed += (_, _) => pins.Remove(pin);
        pins.Add(pin);
        pin.Place(pins.Count - 1);
    }

    private Action? afterCapture;
    private void ConfirmShot() =>
        Notify("Screenshot copied", true, prefs.SaveImages, deferUntilSaved: true);

    private void Notify(string message, bool shot = false, bool fileActions = false, Action? playback = null,
        bool deferUntilSaved = false)
    {
        toast?.Close();
        var popup = new Confirmation(message, shot, fileActions || (shot && lastFile != null), action =>
        {
            void Execute()
            {
                if (quitting || movie != null) return;
                if (action == BarAction.Text && last != null) _ = Run(() => ReadText(last));
                else Dispatch(action);
            }
            // A click closes the confirmation. Honor it once the file is ready
            // instead of dropping the click or exporting a partial screenshot.
            if (!busy) Execute();
            else if (deferUntilSaved && lastFile == null && prefs.SaveImages)
                afterCapture = Execute;
        }, playback);
        toast = popup;
        popup.Closed += (_, _) => { if (toast == popup) toast = null; };
        popup.Present();
    }
}

internal sealed class ShotPin : Window
{
    private readonly Bitmap image;
    private readonly Button close;
    private double originalWidth, zoom = 1;
    private double ratio => (double)image.PixelSize.Height / image.PixelSize.Width;
    internal ShotPin(Bitmap source)
    {
        image = source;
        Title = "Pinned screenshot";
        Background = Avalonia.Media.Brushes.Transparent;
        TransparencyLevelHint = [Avalonia.Controls.WindowTransparencyLevel.Transparent];
        WindowDecorations = WindowDecorations.None;
        WindowStartupLocation = WindowStartupLocation.Manual;
        CanResize = false;
        ShowInTaskbar = false;
        Topmost = true;
        close = new Button
        {
            Content = "×",
            FontSize = 16,
            IsVisible = false,
            Width = 28,
            Height = 28,
            MinHeight = 28,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(ThemeTokens.RadiusRow),
            Background = Avalonia.Media.SolidColorBrush.Parse(ThemeTokens.PinCloseBg),
            BorderBrush = Avalonia.Media.SolidColorBrush.Parse(ThemeTokens.GhostBorder),
            BorderThickness = new Thickness(1),
            Foreground = Avalonia.Media.SolidColorBrush.Parse(ThemeTokens.TextStrong),
            Margin = new Thickness(7),
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top
        };
        Avalonia.Automation.AutomationProperties.SetName(close, "Close pinned screenshot");
        close.Click += (_, _) => Close();
        var picture = new Image { Source = image, Stretch = Avalonia.Media.Stretch.Uniform };
        Content = new Border
        {
            CornerRadius = new CornerRadius(ThemeTokens.RadiusCompact), ClipToBounds = true,
            BorderThickness = new Thickness(1), BorderBrush = Avalonia.Media.SolidColorBrush.Parse(ThemeTokens.FloatLine),
            Child = new Grid { Children = { picture, close } }
        };
        picture.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            if (e.ClickCount == 2) ScaleTo(1);
            else BeginMoveDrag(e);
        };
        PointerWheelChanged += (_, e) => { ScaleTo(zoom * Math.Pow(1.12, e.Delta.Y)); e.Handled = true; };
        PointerEntered += (_, _) => close.IsVisible = true;
        PointerExited += (_, _) => close.IsVisible = false;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Closed += (_, _) => image.Dispose();
    }
    internal void ScaleTo(double scale)
    {
        zoom = Math.Clamp(scale, .25, 4);
        var screen = Screens.ScreenFromPoint(Position) ?? Screens.Primary;
        double max = screen == null ? 1200 : Math.Min(screen.WorkingArea.Width, screen.WorkingArea.Height / ratio) /
            (OperatingSystem.IsMacOS() ? 1 : screen.Scaling);
        Width = Math.Min(max, Math.Max(48, originalWidth * zoom));
        Height = (Width - 2) * ratio + 2;
    }
    internal void Place(int index)
    {
        var screen = Screens.ScreenFromPoint(NativeShell.CursorPosition()) ?? Screens.Primary!;
        var area = screen.WorkingArea;
        double unit = OperatingSystem.IsMacOS() ? 1 : screen.Scaling;
        originalWidth = Math.Round(Math.Min(image.PixelSize.Width / screen.Scaling,
            Math.Min(area.Width * .48, area.Height * .55 / ratio) / unit));
        var offset = (int)((20 + 22 * (index % 8)) * unit);
        Position = new PixelPoint(area.X + offset, area.Y + offset);
        ScaleTo(1);
        Show();
    }
}
