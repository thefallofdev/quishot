namespace Quishot;

internal static class WindowShot
{
    public static async Task<BitmapSource> Take(Target target)
    {
        target.Check();
        var (pixels, width, height) = await WindowsFrame.Take(target.Handle);
        var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, width * 4);
        source.Freeze();
        return source;
    }
}
