namespace Quishot;

internal static class AnnotationColors
{
    // Null always represents automatic contrast. Cover never uses the palette.
    internal static readonly IReadOnlyList<string> Swatches = ["#FF534B", "#FFCD45", "#56E3BF", "#9270FF"];
    internal static string? Restore(string? color) => color != null && Swatches.Contains(color) ? color : null;
}
