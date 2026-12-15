using ScreenRecorderLib;

namespace Quishot;

internal static class WindowsRecording
{
    // ScreenRecorderLib 7.0.1 flushes the video writer every 100th frame if
    // no source changed. Moving overlays don't count, so a static desktop can
    // lose a reference frame and leave old cursor pixels until the next keyframe.
    // A two-frame tile supplies updates faster than the 30 fps capture clock.
    // Hide it under the demo matte or crop it out of the unpadded recording.
    internal static ImageRecordingSource TimingTile(int x)
    {
        // WPF omits GIF frame delays. Write the two identical 2x2 frames
        // directly so the reader uses 20 ms instead of its 90 ms default.
        var stream = new MemoryStream();
        stream.Write("GIF89a"u8);
        stream.Write([2, 0, 2, 0, 0x80, 0, 0, 0, 0, 0, 255, 255, 255]);
        for (int i = 0; i < 2; i++)
        {
            stream.Write([0x21, 0xf9, 4, 0, 2, 0, 0, 0]);
            stream.Write([0x2c, 0, 0, 0, 0, 2, 0, 2, 0, 0, 2, 2, 0x84, 0x51, 0]);
        }
        stream.WriteByte(0x3b);
        stream.Position = 0;
        return new ImageRecordingSource(stream) { Position = new ScreenPoint(x, 0) };
    }
}
