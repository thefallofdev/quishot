namespace Quishot;

internal static class OverlayImage
{
    // The GIF reader emits a single frame and waits. The still-image reader
    // repeatedly allocates and copies textures even when no pixels change.
    internal static void Save(BitmapSource source, string path, PointI clearPixel)
    {
        var indexed = new FormatConvertedBitmap(source, PixelFormats.Indexed8, new BitmapPalette(source, 255), 50);
        var encoder = new GifBitmapEncoder();
        // The arrow fills the middle of its layer, but the backdrop clears
        // its middle. Each caller supplies a known transparent pixel.
        byte[] transparent = new byte[1];
        indexed.CopyPixels(new Int32Rect(clearPixel.X, clearPixel.Y, 1, 1), transparent, 1, 0);
        encoder.Frames.Add(BitmapFrame.Create(indexed));
        using var gif = new MemoryStream();
        encoder.Save(gif);
        // WPF emits a local palette but omits the GIF89a transparency flag.
        // Insert the graphic control extension before the image descriptor.
        var bytes = gif.GetBuffer().AsSpan(0, (int)gif.Length);
        int frame = 13 + ((bytes[10] & 128) != 0 ? 6 << (bytes[10] & 7) : 0);
        if (bytes[frame] != 0x2C) throw new InvalidDataException("Unexpected GIF image descriptor.");
        CaptureFile.WriteAtomic(path, output =>
        {
            output.Write(gif.GetBuffer(), 0, frame);
            output.Write([0x21, 0xF9, 4, 1, 0, 0, transparent[0], 0]);
            output.Write(gif.GetBuffer(), frame, (int)gif.Length - frame);
        });
    }
}
