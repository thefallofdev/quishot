using Avalonia.Input;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Quishot.Desktop;

internal enum BarAction
{
    Quick, Region, Window, Screen, Record, Mark, Brief, Repeat, Export, Panel, Preferences,
    RecordRegion, RecordWindow, RecordScreen, Files, Quit, Stop, App, RecordApp, Text, Edit, Pin
}

internal readonly record struct KeyBinding(KeyModifiers Mods, Key Key)
{
    internal static readonly KeyBinding MacQuick = new(KeyModifiers.Meta | KeyModifiers.Shift, Key.D3);
    public bool IsOff => Key == Key.None;

    // Only global chords with a command modifier are eligible. Never intercept
    // plain typing, Shift+letter, or the app's quit and window commands.
    public bool Valid
    {
        get
        {
            if (IsOff) return Mods == KeyModifiers.None;
            const KeyModifiers allowed = KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Shift;
            var mask = OperatingSystem.IsMacOS() ? allowed | KeyModifiers.Meta : allowed;
            if ((Mods & ~mask) != 0 || (Mods & ~KeyModifiers.Shift) == 0) return false;
            if (OperatingSystem.IsMacOS() && Mods.HasFlag(KeyModifiers.Meta))
            {
                if (Mods == KeyModifiers.Meta && Key is Key.Q or Key.W or Key.H or Key.M) return false;
            }
            if (OperatingSystem.IsWindows() && Key == Key.F12) return false;
            return Key is >= Key.D0 and <= Key.D9 or >= Key.A and <= Key.Z or >= Key.F1 and <= Key.F12;
        }
    }

    public override string ToString()
    {
        if (IsOff) return "Off";
        var mac = OperatingSystem.IsMacOS();
        var keys = new List<string>();
        if (Mods.HasFlag(KeyModifiers.Control)) keys.Add(mac ? "⌃" : "Ctrl");
        if (Mods.HasFlag(KeyModifiers.Alt)) keys.Add(mac ? "⌥" : "Alt");
        if (Mods.HasFlag(KeyModifiers.Shift)) keys.Add(mac ? "⇧" : "Shift");
        if (Mods.HasFlag(KeyModifiers.Meta)) keys.Add("⌘");
        keys.Add(Key is >= Key.D0 and <= Key.D9 ? (Key - Key.D0).ToString() : Key.ToString());
        return string.Join(mac ? " " : " + ", keys);
    }
}

internal sealed class PreviewPreferences
{
    public static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QuishotPreview");
    internal static readonly string DefaultFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Quishot");

    public static readonly Dictionary<BarAction, string> Labels = new()
    {
        [BarAction.Quick] = "Quick menu", [BarAction.Text] = "Copy text from region", [BarAction.Region] = "Capture region",
        [BarAction.Window] = "Capture window", [BarAction.Screen] = "Capture screen",
        [BarAction.Record] = "Start / stop recording", [BarAction.Mark] = "Mark a moment",
        [BarAction.Brief] = "Copy details for agent", [BarAction.Repeat] = "Repeat last region",
        [BarAction.Export] = "Export for agent",
        [BarAction.Edit] = "Edit last screenshot",
        [BarAction.Pin] = "Pin last screenshot", [BarAction.Panel] = "Capture bar", [BarAction.Preferences] = "Preferences"
    };

    [JsonRequired] public string Folder { get; set; } = DefaultFolder;
    [JsonRequired] public bool SaveImages { get; set; } = true;
    [JsonRequired] public bool Microphone { get; set; }
    public string? InputId { get; set; }
    public bool SetupComplete { get; set; }
    public string? AnnotationColor { get; set; }
    public bool AutomaticUpdates { get; set; } = true;
    public bool Privacy { get; set; }
    public bool EditAfter { get; set; }
    public bool Highlight { get; set; } = true;
    public bool Demo { get; set; }
    public bool Smooth { get; set; }
    public RecordingQuality Quality { get; set; }
    public bool IncludeVideo { get; set; } = true;
    public bool RememberRegion { get; set; } = true;
    public Scope RecordScope { get; set; } = Scope.Region;
    [JsonRequired] public Dictionary<BarAction, KeyBinding> Keys { get; set; } = Defaults();

    internal static Dictionary<BarAction, KeyBinding> Defaults()
    {
        var keys = Labels.Keys.ToDictionary(action => action, _ => default(KeyBinding));
        if (OperatingSystem.IsMacOS())
            keys[BarAction.Quick] = KeyBinding.MacQuick;
        return keys;
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter() }, WriteIndented = true
    };

    internal static PreviewPreferences Load(string root, out bool damaged)
    {
        damaged = false;
        try
        {
            using var stream = File.OpenRead(Path.Combine(root, "preferences.json"));
            if (stream.Length > 65536) throw new InvalidDataException();
            var prefs = JsonSerializer.Deserialize<PreviewPreferences>(stream, Json);
            if (prefs?.Keys != null && !string.IsNullOrWhiteSpace(prefs.Folder) &&
                Path.IsPathFullyQualified(prefs.Folder) && !prefs.Folder.Contains('\0') &&
                prefs.RecordScope is Scope.Region or Scope.Window or Scope.App or Scope.Screen && Enum.IsDefined(prefs.Quality) &&
                prefs.Keys.All(pair => Labels.ContainsKey(pair.Key) && pair.Value.Valid) &&
                prefs.Keys.Values.Where(k => !k.IsOff).GroupBy(k => k).All(group => group.Count() == 1))
            {
                foreach (var action in Labels.Keys) prefs.Keys.TryAdd(action, default);
                return prefs;
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return new(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException) { }
        damaged = true;
        return new() { AutomaticUpdates = false, Privacy = true, SaveImages = false, IncludeVideo = false, Keys = Labels.Keys.ToDictionary(a => a, _ => default(KeyBinding)) };
    }

    internal bool Save(string root)
    {
        try
        {
            Directory.CreateDirectory(root);
            CaptureFile.WriteAtomic(Path.Combine(root, "preferences.json"), stream => JsonSerializer.Serialize(stream, this, Json));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}

internal sealed record InputDevice(string Id, string Name)
{
    public override string ToString() => Name;
}
