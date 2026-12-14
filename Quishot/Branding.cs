namespace Quishot;

internal static class Branding
{
    private static Stream Resource(string name) => typeof(Branding).Assembly.GetManifestResourceStream(name)
        ?? throw new FileNotFoundException($"Missing embedded artwork {name}.");

    private static BitmapFrame Frame(string name)
    {
        using var stream = Resource(name);
        var frame = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        frame.Freeze();
        return frame;
    }

    public static readonly BitmapFrame WindowIcon = Frame("Quishot.ico");
    public static readonly BitmapFrame Wordmark = Frame("Wordmark.png");

    public static Drawing.Icon TrayIcon()
    {
        // Use the original small artwork at the taskbar DPI, without shell icon caching.
        using var stream = Resource("Quishot.ico");
        return new Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize);
    }
}
