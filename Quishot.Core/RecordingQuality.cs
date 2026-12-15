namespace Quishot;

internal enum RecordingQuality { Standard, High, Maximum }

internal static class RecordingQualityOptions
{
    public static int Multiplier(this RecordingQuality quality) => quality switch
    {
        RecordingQuality.High => 2,
        RecordingQuality.Maximum => 4,
        _ => 1
    };

    // Scale the existing floor and ceiling too, so even a small window or
    // a 4K display gets a different target at each level.
    public static int Bitrate(this RecordingQuality quality, int width, int height) =>
        (int)Math.Clamp((long)width * height * 4, 2_000_000, 32_000_000) * quality.Multiplier();

    public static string Hint(this RecordingQuality quality) => quality switch
    {
        RecordingQuality.High => "More detail in motion. Targets 2× the standard bitrate.",
        RecordingQuality.Maximum => "Most detail and largest files. Targets 4× the standard bitrate.",
        _ => "Balanced detail and file size."
    };
}
