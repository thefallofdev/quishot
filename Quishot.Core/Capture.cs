using System.Text;

namespace Quishot;

internal enum Scope { Region, Window, App, Screen }

internal sealed record Moment(TimeSpan Time, string Path)
{
    public CaptureFile? Identity { get; } = CaptureFile.Read(Path);
}
internal sealed record Capture(string Path, Scope Scope, int Width, int Height, List<Moment>? Marks = null)
{
    public CaptureFile? Identity { get; init; } = CaptureFile.Read(Path);
    public bool Current => CaptureFile.Current(Path, Identity) &&
        (Marks == null || Marks.All(m => CaptureFile.Current(m.Path, m.Identity)));

    public bool OpenVideo()
    {
        // A toast can outlive the file or the current capture.
        if (!System.IO.Path.GetExtension(Path).Equals(".mp4", StringComparison.OrdinalIgnoreCase) ||
            !CaptureFile.Current(Path, Identity)) return false;
        try
        {
            var start = OperatingSystem.IsMacOS()
                ? new System.Diagnostics.ProcessStartInfo("/usr/bin/open") { ArgumentList = { Path } }
                : new System.Diagnostics.ProcessStartInfo(Path) { UseShellExecute = true };
            using var player = System.Diagnostics.Process.Start(start);
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        { return false; }
    }

    public static string NewPath(string folder, string extension)
    {
        Directory.CreateDirectory(folder);
        return System.IO.Path.Combine(folder, $"Quishot {DateTime.Now:yyyy-MM-dd HH-mm-ss-fff}-{Guid.NewGuid().ToString("N")[..12]}.{extension}");
    }

    public string Brief()
    {
        var lines = new StringBuilder();
        lines.AppendLine($"{Scope} {(Marks == null ? "screenshot" : "recording")} · {Width} × {Height} px");
        lines.Append(Path);
        if (Marks is { Count: > 0 })
        {
            lines.AppendLine().Append("Review these moments first");
            foreach (var mark in Marks)
                lines.AppendLine().Append($"{mark.Time:hh\\:mm\\:ss\\.fff}  {mark.Path}");
        }
        return lines.ToString();
    }

    public void SaveBrief()
    {
        if (Marks is { Count: > 0 })
            CaptureFile.WriteNew(System.IO.Path.ChangeExtension(Path, ".txt"), Encoding.UTF8.GetBytes(Brief()));
    }
}
