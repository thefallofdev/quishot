using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Quishot;
using Forms = System.Windows.Forms;
using PointI = System.Drawing.Point;

internal static partial class Checks
{
    private static void ValidateZip(string path, string? source, string? mark = null)
    {
        using var zip = ZipFile.OpenRead(path);
        using var reader = new StreamReader(zip.GetEntry("timeline.txt")!.Open());
        var timeline = reader.ReadToEnd();
        Assert(!timeline.Contains(Settings.Root) && !timeline.Contains(":\\") &&
            zip.Entries.Count == 1 + (mark != null ? 1 : 0) + (source != null ? 1 : 0), "ZIP has only intended entries and portable paths");
        void Match(string name, string local)
        {
            using var stream = zip.GetEntry(name)!.Open();
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            Assert(timeline.Contains(name) && buffer.ToArray().SequenceEqual(File.ReadAllBytes(local)), $"ZIP contains exact {name}");
        }
        if (source != null) Match(mark == null ? "screenshot.png" : "recording.mp4", source);
        if (mark != null)
        {
            Match("moments/001.png", mark);
            Assert(timeline.Contains("00:00:"), "Portable timeline contains the recording offset");
        }
    }

    private static async Task RecordingExport(string video, string mark)
    {
        Native.SetForegroundWindow(fixtureHandle);
        await Quick(6);
        await WaitFor("Agent ZIP copied");
        var path = Clipboard.GetFileDropList()[0]!;
        ValidateZip(path, video, mark);
        File.Copy(path, Path.Combine(Dir, "agent-example.zip"), true);
        var output = new Capture(video, Scope.Region, 640, 360, [new Moment(TimeSpan.FromSeconds(.6), mark)]);
        var small = AgentExport.Create(output, Settings.Root, false);
        ValidateZip(small, null, mark);
        Assert(new FileInfo(small).Length < new FileInfo(path).Length, "Omitting the video produces a smaller archive");
        var before = Directory.GetFiles(Settings.Root).Order().ToList();
        try
        {
            AgentExport.Create(output with { Marks = [new Moment(TimeSpan.Zero, video + ".missing")] }, Settings.Root, true);
            throw new Exception("Missing mark accepted");
        }
        catch (FileNotFoundException) { }
        Assert(before.SequenceEqual(Directory.GetFiles(Settings.Root).Order()), "A failed export leaves no partial file");
    }

    private static async Task ReviewChecks(Window fixture, PointI center, string folder)
    {
        void Focus()
        {
            Forms.Cursor.Position = center;
            Native.SetForegroundWindow(fixtureHandle);
        }
        var start = new PointI(center.X - 205, center.Y - 70);
        var end = new PointI(center.X + 205, center.Y + 70);
        async Task<System.Drawing.Rectangle> Select(byte key)
        {
            Focus();
            KeyPress(key);
            await WaitFor("Select Region");
            await Drag(start, end);
            return Native.Frame(await WaitFor("Edit screenshot"));
        }
        void Untouched(int count, uint sequence)
        {
            Assert(Directory.GetFiles(folder).Length == count && ScreenText.GetClipboardSequenceNumber() == sequence,
                "Review has made no disk or clipboard writes");
        }
        Clipboard.SetText("Existing clipboard");
        var initial = ScreenText.GetClipboardSequenceNumber();
        await Select(0x34);
        KeyPress(0x32);
        await Task.Delay(350);
        Untouched(0, initial);
        KeyPress(27, false);
        await Task.Delay(160);
        Untouched(0, initial);
        Focus();
        KeyPress(0x77);
        await WaitFor("Take a region screenshot first.");
        Untouched(0, initial);
        var edit = await Select(0x34);
        var mid = new PointI(edit.Left + edit.Width / 2, edit.Top + edit.Height / 2);
        await Drag(new PointI(mid.X - 74, mid.Y - 48), new PointI(mid.X + 74, mid.Y + 70));
        Untouched(0, initial);
        KeyPress(13, false);
        await WaitFor("Screenshot copied");
        var png = Directory.GetFiles(folder).Single();
        var bitmap = Capture.LoadImage(png);
        Assert(bitmap.PixelWidth == 410 && bitmap.PixelHeight == 140 && Pixel(bitmap,205,70) == 0 &&
            CountChanges(bitmap, Clipboard.GetImage()!,0,410) == 0, "First left drag redacts the file and clipboard even with Edit off");
        Focus();
        await Quick(-5);
        await WaitFor("Agent ZIP copied");
        ValidateZip(Clipboard.GetFileDropList()[0]!, png);
        fixture.Content = null;
        fixture.Background = Brushes.Teal;
        await Task.Delay(180);
        var sequence = ScreenText.GetClipboardSequenceNumber();
        Focus();
        await Quick(-1);
        await WaitFor("Edit screenshot");
        Untouched(2, sequence);
        KeyPress(13,false);
        await WaitFor("Screenshot copied");
        var repeated = Capture.LoadImage(Directory.GetFiles(folder, "*.png").Single(f => f != png));
        Assert(repeated.PixelWidth == 410 && repeated.PixelHeight == 140 && Pixel(repeated,205,70) == 0x008080,
            "Repeat captures fresh pixels at identical bounds and still requires review");
        Focus();
        KeyPress(0x77);
        await WaitFor("Edit screenshot");
        KeyPress(27,false);
        await Task.Delay(170);
        Focus();
        KeyPress(0x78);
        await WaitFor("Agent ZIP copied");
        Assert(Directory.GetFiles(folder,"*.zip").Length == 2, "Both optional global shortcuts work");
        fixture.Content = OcrContent(true);
        await Task.Delay(180);
        var backup = ScreenText.GetClipboardSequenceNumber();
        await Select(0x32);
        Untouched(4, backup);
        KeyPress(27,false);
        await Task.Delay(150);
        Untouched(4, backup);
        var ocr = await Select(0x32);
        var x = ocr.Left + ocr.Width / 2;
        var y = ocr.Top + ocr.Height / 2;
        await Drag(new PointI(x - 230, y - 66), new PointI(x + 230, y + 10));
        Untouched(4, backup);
        KeyPress(13,false);
        await WaitFor(ScreenText.Copied);
        Assert(Clipboard.GetText() == "Cannot find module" && Directory.GetFiles(folder).Length == 4,
            "Private OCR copies only uncovered text and never saves a file");
        await HoverChecks(fixture, center);
    }

    private static async Task HoverChecks(Window fixture, PointI center)
    {
        fixture.Content = null;
        fixture.Background = Brushes.Coral;
        var front = new Window { Title = "Quishot window selection test", Background = Brushes.Teal,
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Width = 300, Height = 210, Topmost = true };
        front.Show();
        try
        {
            var handle = new WindowInteropHelper(front).Handle;
            Native.SetForegroundWindow(fixtureHandle);
            Native.SetWindowPos(handle, -1, center.X - 150, center.Y - 105, 300, 210, 0x10);
            Forms.Cursor.Position = center;
            await Task.Delay(240);
            KeyPress(0x35);
            await WaitFor("Select Window");
            var spot = new System.Drawing.Rectangle(center.X - 265, center.Y - 95, 4, 4);
            int dimmed = Pixel(Native.Pixels(spot), 1, 1);
            Forms.Cursor.Position = new PointI(center.X - 240, center.Y);
            await Task.Delay(240);
            int bright = Pixel(Native.Pixels(spot), 1, 1);
            Assert(Contrast.Luminance(bright) > 2 * Contrast.Luminance(dimmed), "Hover moves dimming between overlapping windows");
            await Drag(center, center);
            await WaitFor("Edit screenshot");
            KeyPress(13, false);
            await WaitFor("Screenshot copied");
            var image = Clipboard.GetImage()!;
            Assert(image.PixelWidth == 300 && image.PixelHeight == 210 && Pixel(image, 20, 20) == 0x008080,
                "Frontmost window is captured cleanly without the picker highlight");
        }
        finally { front.Close(); }
    }
}
