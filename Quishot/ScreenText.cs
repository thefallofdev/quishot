using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace Quishot;

internal static class ScreenText
{
    internal const string Copied = "Text copied";
    internal const string Empty = "No text found. Try a tighter selection.";

    [DllImport("user32.dll")]
    internal static extern uint GetClipboardSequenceNumber();

    // Keep all pixel conversion and recognition off the UI thread. A frozen
    // snapshot also ensures the engine sees exactly the version the user chose.
    internal static Task<string> ReadAsync(BitmapSource source) => Task.Run(async () =>
    {
        var engine = OcrEngine.TryCreateFromUserProfileLanguages();
        if (engine == null && OcrEngine.AvailableRecognizerLanguages.FirstOrDefault() is { } installed)
            engine = OcrEngine.TryCreateFromLanguage(installed);
        if (engine == null)
            throw new NotSupportedException("Install a Windows OCR language in Language & region.");

        // Small UI text benefits from magnification. Bound the size of the
        // temporary image on very large or multi-display captures.
        var width = source.PixelWidth;
        var height = source.PixelHeight;
        double scale = Math.Min(2, Math.Min((double)OcrEngine.MaxImageDimension / Math.Max(width, height),
            Math.Sqrt(12_000_000d / ((double)width * height))));
        BitmapSource pixels = scale is >= 1 and < 1.25 ? source :
            new TransformedBitmap(source, new ScaleTransform(scale, scale));
        var gray = new FormatConvertedBitmap(pixels, PixelFormats.Gray8, null, 0);
        var data = new byte[checked(gray.PixelWidth * gray.PixelHeight)];
        gray.CopyPixels(data, gray.PixelWidth, 0);
        using var input = SoftwareBitmap.CreateCopyFromBuffer(data.AsBuffer(),
            BitmapPixelFormat.Gray8, gray.PixelWidth, gray.PixelHeight);
        var result = await engine.RecognizeAsync(input);
        return string.Join(Environment.NewLine, result.Lines.Select(l => l.Text)).Trim();
    });

    public static async Task<string> CopyAsync(BitmapSource source, CancellationToken token = default)
    {
        uint before = GetClipboardSequenceNumber();
        string text;
        try
        {
            text = await ReadAsync(source);
        }
        catch (NotSupportedException e) { return e.Message; }
        catch (Exception) { return "Windows couldn’t read this image. Try a smaller area."; }
        if (string.IsNullOrWhiteSpace(text)) return Empty;
        try
        {
            bool copied = await Clip.IfCurrent(() => Clipboard.SetText(text),
                () => !token.IsCancellationRequested && before == GetClipboardSequenceNumber());
            return copied ? Copied : "A newer copy was kept.";
        }
        catch (ExternalException) { return "Clipboard busy. Try Copy text again."; }
    }
}
