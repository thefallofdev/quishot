using static Quishot.UI;

namespace Quishot;

internal sealed class Hotkeys : IDisposable
{
    private readonly nint handle;
    private readonly HwndSource source;
    private readonly Settings prefs;
    public readonly HashSet<Command> Failed = [];
    public event Action<Command>? Invoked;

    public Hotkeys(Window host, Settings prefs)
    {
        this.prefs = prefs;
        handle = new WindowInteropHelper(host).EnsureHandle();
        source = HwndSource.FromHwnd(handle);
        source.AddHook(Hook);
        Register();
    }

    private nint Hook(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == Native.HotKeyMessage && Enum.IsDefined((Command)((int)wParam - 100)))
        {
            handled = true;
            var command = (Command)((int)wParam - 100);
            source.Dispatcher.InvokeAsync(() => Invoked?.Invoke(command));
        }
        return 0;
    }

    public void Release()
    {
        foreach (var command in Enum.GetValues<Command>()) Native.UnregisterHotKey(handle, 100 + (int)command);
    }

    public void Register()
    {
        Release();
        Failed.Clear();
        foreach (var (command, key) in prefs.Keys)
        {
            if (key.Key == Key.None) continue;
            if (!Native.RegisterHotKey(handle, 100 + (int)command, 0x4000 | (uint)key.Mods, (uint)KeyInterop.VirtualKeyFromKey(key.Key)))
                Failed.Add(command);
        }
    }

    public void Dispose() { Release(); source.RemoveHook(Hook); }
}

internal sealed class Preferences : PanelWindow
{
    private readonly Dictionary<Command, Button> buttons = [];
    private readonly Settings prefs;
    private readonly Hotkeys hotkeys;
    private readonly TextBlock message = Label("", 12, Muted);
    private Command? listening;
    private static readonly string[] titles = ["Quick menu", "Capture region", "Capture window", "Capture screen", "Start / stop recording", "Mark moment", "Copy details for agent", "Copy text from region"];

    public Preferences(Settings prefs, Hotkeys hotkeys, Action quit) : base("Quishot settings", 412, 564, taskbar: true)
    {
        this.prefs = prefs;
        this.hotkeys = hotkeys;
        var content = new StackPanel { Margin = new Thickness(19, 13, 19, 15) };
        Body.Child = content;
        var logo = new Image { Source = Branding.Wordmark, Width = 95, Stretch = Stretch.Uniform };
        System.Windows.Automation.AutomationProperties.SetName(logo, "Quishot");
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        var title = Opposite(Row(logo, Gap(13), new Border { Background = Hairline, Width = 1, Height = 16 },
            Gap(13), Label("Settings", 14, Muted, true)), IconButton("close", "Close settings", Close));
        content.Children.Add(title);
        content.Children.Add(Section("Shortcuts"));
        foreach (var key in Enum.GetValues<Command>().OrderBy(k => k == Command.Text ? 0 : (int)k))
        {
            var button = Button("", "Change shortcut", () => Listen(key), 151);
            button.FontSize = 12;
            button.Background = Ink;
            buttons.Add(key, button);
            var row = Opposite(Label(titles[(int)key]), button);
            row.Height = 33;
            content.Children.Add(row);
        }
        message.Height = 28;
        content.Children.Add(message);
        content.Children.Add(Rule());
        var mics = Recording.Mics();
        var ids = new List<string?> { null };
        ids.AddRange(mics.Select(m => m.DeviceName));
        var input = Label("", 12, White);
        input.MaxWidth = 215;
        void RefreshMic()
        {
            input.Text = prefs.Mic == null ? "System default" : mics.FirstOrDefault(m => m.DeviceName == prefs.Mic)?.FriendlyName ?? "Disconnected";
            input.ToolTip = input.Text;
        }
        RefreshMic();
        var mic = Button(Row(input, Gap(8), Icon("expand", 14)), "Change microphone", () =>
        {
            var options = new List<Choice> { new("System default", "mic") };
            options.AddRange(mics.Select(m => new Choice(m.FriendlyName, "mic")));
            var menu = new QuickMenu(options, Math.Max(0, ids.IndexOf(prefs.Mic)), true, "Microphone");
            if (menu.Pick() != null) { prefs.Mic = ids[menu.Index]; prefs.Save(); RefreshMic(); }
        });
        var micRow = Opposite(Label("Microphone"), mic);
        micRow.Height = 46;
        content.Children.Add(micRow);
        var folder = Label(System.IO.Path.GetFileName(prefs.Folder), 12);
        folder.MaxWidth = 205;
        var folderBtn = Button(Row(folder, Gap(8), Icon("folder")), "Change capture folder", () =>
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Choose capture folder", InitialDirectory = prefs.Folder };
            if (dialog.ShowDialog(this) == true)
            {
                prefs.Folder = dialog.FolderName;
                folder.Text = System.IO.Path.GetFileName(prefs.Folder);
                folder.ToolTip = prefs.Folder;
                prefs.Save();
            }
        });
        folder.ToolTip = prefs.Folder;
        var files = Opposite(Label("Save to"), folderBtn);
        files.Height = 39;
        content.Children.Add(files);
        var startup = new StartupRegistration();
        var automatic = new Switch("Start with Windows", startup.Enabled, enabled =>
        {
            try { startup.Enabled = enabled; }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
                MessageBox.Show(this, "Windows could not change the startup setting.", "Quishot");
                return false;
            }
            return true;
        });
        automatic.ToolTip = "Start quietly in the tray when you sign in";
        automatic.HorizontalAlignment = HorizontalAlignment.Left;
        automatic.Margin = new Thickness(-5, 4, 0, 7);
        content.Children.Add(automatic);
        content.Children.Add(Rule());
        var bottom = Opposite(Button("Quit Quishot", "Quit Quishot", () => { Close(); quit(); }),
            Button("Done", "Done", Close, 80, true));
        bottom.Height = 61;
        content.Children.Add(bottom);
        PreviewKeyDown += OnKey;
        Deactivated += (_, _) => { if (listening != null) Finish(); };
        Closed += (_, _) => { if (listening != null) Finish(); };
        Refresh();
    }

    private static TextBlock Section(string text)
    {
        var label = Label(text, 12, Muted, true);
        label.Height = 35;
        label.Padding = new Thickness(0, 10, 0, 0);
        return label;
    }

    private void Listen(Command action)
    {
        hotkeys.Release();
        listening = action;
        Refresh();
    }

    private void Refresh()
    {
        foreach (var (key, button) in buttons)
        {
            button.Content = listening == key ? "Press shortcut…" : prefs.Keys[key].Key == Key.None ? "Off" : prefs.Keys[key].ToString();
            button.Foreground = listening == key ? Accent : hotkeys.Failed.Contains(key) ? Coral : White;
        }
        message.Foreground = hotkeys.Failed.Count > 0 && listening == null ? Coral : Muted;
        message.Text = listening != null ? "Use Ctrl, Alt or Shift. Backspace disables. Esc cancels." :
            hotkeys.Failed.Count > 0 ? "A shortcut in red is already in use. Choose another." : "Click a shortcut to change it or turn it off.";
    }

    private void Finish()
    {
        listening = null;
        hotkeys.Register();
        Refresh();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (listening is not Command action) { if (key == Key.Escape) Close(); return; }
        e.Handled = true;
        if (key == Key.Escape) { Finish(); return; }
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
        if (key != Key.Back && Keyboard.Modifiers == ModifierKeys.None) return;
        var shortcut = key == Key.Back ? new Shortcut(ModifierKeys.None, Key.None) : new Shortcut(Keyboard.Modifiers, key);
        if (key != Key.Back && prefs.Keys.Any(p => p.Key != action && p.Value == shortcut))
        { message.Text = "Quishot already uses that shortcut. Choose another."; return; }
        prefs.Keys[action] = shortcut;
        Finish();
        prefs.Save();
    }
}
