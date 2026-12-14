using System.Runtime.InteropServices;
using Avalonia.Media.Imaging;
#if WINDOWS
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using SkiaSharp;
#endif

namespace Quishot.Desktop;

internal static class LocalText
{
#if WINDOWS
    [DllImport("user32.dll", EntryPoint = "GetClipboardSequenceNumber")]
    internal static extern uint Version();
    internal static Task<string> Read(Bitmap image)
    {
        var pixels = Raster.Read(image);
        return Task.Run(async () =>
        {
            using var original = pixels;
            var engine = OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine == null && OcrEngine.AvailableRecognizerLanguages.FirstOrDefault() is { } lang)
                engine = OcrEngine.TryCreateFromLanguage(lang);
            if (engine == null) throw new IOException("Install an OCR language in Windows Settings.");
            double scale = Math.Min(2, Math.Min((double)OcrEngine.MaxImageDimension / Math.Max(original.Width, original.Height),
                Math.Sqrt(12_000_000d / ((double)original.Width * original.Height))));
            using var scaled = original.Resize(new SKImageInfo(Math.Max(1, (int)(original.Width * scale)),
                Math.Max(1, (int)(original.Height * scale)), SKColorType.Bgra8888), new SKSamplingOptions(SKFilterMode.Linear));
            using var input = SoftwareBitmap.CreateCopyFromBuffer(scaled.Bytes.AsBuffer(), BitmapPixelFormat.Bgra8,
                scaled.Width, scaled.Height, BitmapAlphaMode.Premultiplied);
            return string.Join(Environment.NewLine, (await engine.RecognizeAsync(input)).Lines.Select(l => l.Text)).Trim();
        });
    }
#else
    [DllImport(PlatformCapture.Library, EntryPoint="quishot_clip_version")]
    internal static extern uint Version();
    [DllImport(PlatformCapture.Library, EntryPoint="quishot_read_text")]
    private static extern void Recognize(byte[] pixels, int length, nint context, PlatformCapture.Receive receive);
    internal static async Task<string> Read(Bitmap image)
    {
        using var buffer = new MemoryStream();
        image.Save(buffer,PngBitmapEncoderOptions.Default);
        var bytes = await PlatformCapture.Invoke(ctx => Recognize(buffer.GetBuffer(), checked((int)buffer.Length), ctx, PlatformCapture.Callback));
        return System.Text.Encoding.UTF8.GetString(bytes).Trim();
    }
#endif
}
