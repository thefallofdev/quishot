using System.IO.Compression;
using System.Text;

namespace Quishot;

internal static class AgentExport
{
    // Use portable names and a fresh timeline. The local brief contains absolute
    // paths, and the capture folder may contain unrelated, private files.
    public static string Create(Capture capture, string folder, bool includeVideo)
    {
        bool recording = capture.Marks != null;
        if (recording && !includeVideo && capture.Marks!.Count == 0)
            throw new InvalidOperationException("No marked moments. Enable video in Capture settings.");

        var path = Capture.NewPath(folder, "zip");
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var archive = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                var lines = new StringBuilder();
                lines.AppendLine($"{capture.Scope} {(recording ? "recording" : "screenshot")} · {capture.Width} × {capture.Height} px");
                void Add(string source, string name, CaptureFile? identity)
                {
                    using var input = File.OpenRead(source);
                    CaptureFile.Verify(input, identity);
                    using var output = archive.CreateEntry(name, CompressionLevel.NoCompression).Open();
                    input.CopyTo(output);
                }
                if (!recording || includeVideo)
                {
                    var main = recording ? "recording.mp4" : "screenshot.png";
                    Add(capture.Path, main, capture.Identity);
                    lines.AppendLine(main);
                }
                else lines.AppendLine("Video omitted");
                if (capture.Marks is { Count: > 0 } marks)
                {
                    lines.AppendLine().AppendLine("Marked moments");
                    for (int i = 0; i < marks.Count; ++i)
                    {
                        var mark = marks[i];
                        string name = $"moments/{i + 1:000}.png";
                        Add(mark.Path, name, mark.Identity);
                        lines.AppendLine($"{mark.Time:hh\\:mm\\:ss\\.fff}  {name}");
                    }
                }
                using var writer = new StreamWriter(archive.CreateEntry("timeline.txt").Open(), new UTF8Encoding(false));
                writer.Write(lines);
            }
            File.Move(temp, path);
            return path;
        }
        finally { File.Delete(temp); }
    }
}
