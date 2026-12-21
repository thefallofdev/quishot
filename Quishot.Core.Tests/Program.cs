using System.IO.Compression;
using Quishot;

static void Check(bool passed, string description)
{
    if (!passed) throw new InvalidOperationException(description);
    Console.WriteLine("PASS " + description);
}

static void Reject(Action action, string description)
{
    try { action(); }
    catch (IOException) { Check(true, description); return; }
    throw new InvalidOperationException(description);
}

var temp = Directory.CreateTempSubdirectory("quishot-check-");
try
{
    var folder = temp.FullName;
    Check(ThemeTokens.Bg == "#000000" && ThemeTokens.FloatLine == "#40FFFFFF" && ThemeTokens.Ice == "#DEDEE4" &&
        ThemeTokens.Green == "#41B692" && ThemeTokens.Amber == "#EFBE79" && ThemeTokens.Red == "#FF777A" &&
        ThemeTokens.PressMs < ThemeTokens.ReleaseMs && ThemeTokens.PanelMs <= 300,
        "Shared Black theme tokens and Glide motion timings stay aligned");
    Check(AnnotationColors.Swatches.Count == 4 && AnnotationColors.Restore("#6AA6FF") == "#6AA6FF" &&
        AnnotationColors.Restore("#9270FF") == null,
        "Annotation swatches include xenap blue and drop legacy purple");
    Check(default(RecordingQuality) == RecordingQuality.Standard &&
        RecordingQuality.Standard.Bitrate(1294, 974) == 5_041_424 &&
        RecordingQuality.High.Bitrate(1294, 974) == 10_082_848 &&
        RecordingQuality.Maximum.Bitrate(1294, 974) == 20_165_696,
        "Video quality preserves the default and doubles or quadruples the target");
    Check(RecordingQuality.Standard.Bitrate(320, 180) == 2_000_000 &&
        RecordingQuality.High.Bitrate(320, 180) == 4_000_000 &&
        RecordingQuality.Maximum.Bitrate(4096, 2304) == 128_000_000,
        "Quality choices still differ for small and 4K recordings");
    await UpdateChecks.Run(folder, Check);
    if (args.Contains("--github"))
    {
        var live = new ReleaseCheck(Path.Combine(folder, "live"), "QuishotSetup.exe", "0.0.0");
        var response = await live.Check(true);
        Check(response.Tag != null && !response.Failed, "GitHub release feed returned " + response.Tag);
    }
    var png = Capture.NewPath(folder, "png");
    var image = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
    CaptureFile.WriteNew(png, image);
    var capture = new Capture(png, Scope.Window, 1, 1);
    Check(capture.Current && capture.Identity?.Size == image.Length, "Native identity and file length");
    Reject(() => CaptureFile.WriteNew(png, [0]), "Refuse overwrite");
    using (var zip = ZipFile.OpenRead(AgentExport.Create(capture, folder, true)))
    {
        using var timeline = new StreamReader(zip.GetEntry("timeline.txt")!.Open());
        using var stream = zip.GetEntry("screenshot.png")!.Open();
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        Check(zip.Entries.Count == 2 && bytes.ToArray().SequenceEqual(image) &&
            timeline.ReadToEnd().ReplaceLineEndings("\n") == "Window screenshot · 1 × 1 px\nscreenshot.png\n",
            "ZIP has the exact original image and a portable timeline");
    }
    var clip = Capture.NewPath(folder, "mp4");
    CaptureFile.WriteNew(clip, [1, 2, 3]);
    var movie = new Capture(clip, Scope.Window, 1, 1, [new Moment(TimeSpan.FromMilliseconds(1250), png)]);
    using (var zip = ZipFile.OpenRead(AgentExport.Create(movie, folder, false)))
    {
        using var timeline = new StreamReader(zip.GetEntry("timeline.txt")!.Open());
        Check(zip.Entries.Count == 2 && zip.GetEntry("moments/001.png") != null &&
            timeline.ReadToEnd().Contains("00:00:01.250  moments/001.png"), "Frames-only ZIP and timestamp");
    }
    var timestamp = File.GetLastWriteTimeUtc(png);
    File.SetLastWriteTimeUtc(png, timestamp.AddSeconds(10));
    Check(!capture.Current, "In-place timestamp change");
    File.SetLastWriteTimeUtc(png, timestamp);
    capture = new Capture(png, Scope.Region, 1, 1);
    movie = new Capture(clip, Scope.Window, 1, 1, [new Moment(TimeSpan.Zero, png)]);
    CaptureFile.WriteNew(png + ".new", image);
    File.SetLastWriteTimeUtc(png + ".new", timestamp);
    File.Move(png + ".new", png, true);
    Check(!capture.Current && !movie.Current, "Replacement with matching size and timestamp");
    Reject(() => AgentExport.Create(capture, folder, true), "Reject replaced screenshot");
    Reject(() => AgentExport.Create(movie, folder, false), "Reject replaced frame");
    if (OperatingSystem.IsMacOS())
    {
        var link = File.CreateSymbolicLink(png + ".link", png);
        Check(CaptureFile.Read(link.FullName) == null, "Refuse symlinks");
    }
    Check(temp.GetFiles("*.zip").Length == 2 && temp.GetFiles("*.tmp").Length == 0, "No partial exports");
}
finally { temp.Delete(true); }
