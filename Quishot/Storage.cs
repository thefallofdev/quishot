using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Runtime.InteropServices;

namespace Quishot;

internal enum Command { Quick, Region, Window, Screen, Record, Mark, Brief, Text, Repeat, Export, EditLast, PinLast }

internal record Shortcut(ModifierKeys Mods, Key Key)
{
    public override string ToString() => Key == Key.None ? "Off" : string.Join(" + ", new[] {
        Mods.HasFlag(ModifierKeys.Control) ? "Ctrl" : null,
        Mods.HasFlag(ModifierKeys.Alt) ? "Alt" : null,
        Mods.HasFlag(ModifierKeys.Shift) ? "Shift" : null,
        Mods.HasFlag(ModifierKeys.Windows) ? "Win" : null,
        Key is >= Key.D0 and <= Key.D9 ? (Key - Key.D0).ToString() : Key.ToString()
    }.Where(x => x != null));
}

internal sealed class Settings
{
    public static readonly string Root = Environment.GetEnvironmentVariable("QUISHOT_HOME") ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Quishot");
    private static string Config => Path.Combine(Root, "settings.json");
    public bool Edit { get; set; }
    public bool Voice { get; set; }
    public bool DemoBackground { get; set; }
    public bool SmoothPointer { get; set; }
    public bool RememberRegion { get; set; } = true;
    public bool SaveScreenshots { get; set; } = true;
    public bool Privacy { get; set; }
    public bool HighlightWindows { get; set; } = true;
    public bool IncludeVideo { get; set; } = true;
    public string? Mic { get; set; }
    public Scope RecordScope { get; set; }
    [JsonRequired]
    public string Folder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Quishot");
    [JsonRequired]
    public Dictionary<Command, Shortcut> Keys { get; set; } = Enum.GetValues<Command>()
        .Zip(new[] { Key.D3, Key.D4, Key.D5, Key.D6, Key.D7, Key.D8, Key.D9, Key.D2, Key.None, Key.None, Key.None, Key.None })
        .ToDictionary(pair => pair.First, pair => new Shortcut(
            pair.Second == Key.None ? ModifierKeys.None : ModifierKeys.Control | ModifierKeys.Shift, pair.Second));

    public static Settings Load()
    {
        const ModifierKeys allowed = ModifierKeys.Alt | ModifierKeys.Control | ModifierKeys.Shift | ModifierKeys.Windows;
        try
        {
            using var input = File.OpenRead(Config);
            if (input.Length > 65536) throw new InvalidDataException("Settings file too large.");
            var settings = JsonSerializer.Deserialize<Settings>(input);
            // New actions must never overwrite an existing remap or claim its shortcut.
            if (settings?.Keys is { } keys)
            {
                foreach (var (command, shortcut) in new Settings().Keys)
                    keys.TryAdd(command, keys.ContainsValue(shortcut) ? new Shortcut(ModifierKeys.None, Key.None) : shortcut);
            }
            if (settings != null && !string.IsNullOrWhiteSpace(settings.Folder) && Path.IsPathFullyQualified(settings.Folder)
                && Enum.IsDefined(settings.RecordScope) && settings.Keys != null
                && settings.Keys.Count == Enum.GetValues<Command>().Length
                && Enum.GetValues<Command>().All(k => settings.Keys.GetValueOrDefault(k) is { } key &&
                    Enum.IsDefined(key.Key) && (key.Mods & ~allowed) == 0 &&
                    (key.Mods != ModifierKeys.None || key.Key == Key.None)))
                return settings;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return new(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException) { }
        // A damaged existing profile must not silently bypass review or
        // resume saving screenshots. A fresh install still uses normal defaults.
        return new() { Privacy = true, SaveScreenshots = false };
    }

    public event Action? SaveFailed;

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Root);
            CaptureFile.WriteAtomic(Config, stream => JsonSerializer.Serialize(stream, this));
        }
        catch (Exception e) when (SaveFailed != null && e is IOException or UnauthorizedAccessException)
        {
            SaveFailed();
        }
    }
}

internal sealed record Moment(TimeSpan Time, string Path)
{
    public CaptureFile? Identity { get; } = CaptureFile.Read(Path);
}
internal sealed record Capture(string Path, Scope Scope, int Width, int Height, List<Moment>? Marks = null)
{
    public CaptureFile? Identity { get; init; } = CaptureFile.Read(Path);
    public bool Current => CaptureFile.Current(Path, Identity) &&
        (Marks == null || Marks.All(m => CaptureFile.Current(m.Path, m.Identity)));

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

    public static byte[] Png(BitmapSource source)
    {
        using var stream = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        encoder.Save(stream);
        return stream.ToArray();
    }

    public static BitmapSource LoadImage(string path)
    {
        using var stream = File.OpenRead(path);
        var frame = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        frame.Freeze();
        return frame;
    }
}

internal static class Clip
{
    private static async Task Retry(Action copy)
    {
        for (int i = 0; ; i++)
        {
            try { copy(); return; }
            catch (ExternalException) when (i < 4) { await Task.Delay(45); }
        }
    }

    public static Task Image(BitmapSource bitmap) => Retry(() => Clipboard.SetImage(bitmap));
    public static Task File(string path) => Retry(() => Clipboard.SetFileDropList(new() { path }));
    public static Task Text(string text) => Retry(() => Clipboard.SetText(text));

    public static async Task<bool> IfCurrent(Action copy, Func<bool> isCurrent)
    {
        bool copied = false;
        await Retry(() =>
        {
            // A busy clipboard can delay the write beyond the original request.
            if (!isCurrent()) return;
            copy();
            copied = true;
        });
        return copied;
    }
}
