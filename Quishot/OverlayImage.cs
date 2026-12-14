namespace Quishot;

internal static class OverlayImage
{
    // The GIF reader emits a single frame and waits. The still-image reader
    // repeatedly allocates and copies textures even when no pixels change.
    internal static void Save(BitmapSource source, string path)
    {
        var indexed = new FormatConvertedBitmap(source, PixelFormats.Indexed8, new BitmapPalette(source, 255), 50);
        var encoder = new GifBitmapEncoder();
        // Both designs leave a clear area just above the center.
        byte[] transparent = new byte[1];
        indexed.CopyPixels(new Int32Rect(source.PixelWidth / 2, source.PixelHeight / 2 - 4, 1, 1), transparent, 1, 0);
        encoder.Frames.Add(BitmapFrame.Create(indexed));
        using var gif = new MemoryStream();
        encoder.Save(gif);
        // WPF emits a local palette but omits the GIF89a transparency flag.
        // Insert the graphic control extension before the image descriptor.
        var bytes = gif.GetBuffer().AsSpan(0, (int)gif.Length);
        int frame = 13 + ((bytes[10] & 128) != 0 ? 6 << (bytes[10] & 7) : 0);
        if (bytes[frame] != 0x2C) throw new InvalidDataException("Unexpected GIF image descriptor.");
        using var output = File.Create(path);
        output.Write(bytes[..frame]);
        output.Write([0x21, 0xF9, 4, 1, 0, 0, transparent[0], 0]);
        output.Write(bytes[frame..]);
    }
}
