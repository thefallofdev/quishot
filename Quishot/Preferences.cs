using static Quishot.UI;

namespace Quishot;

internal sealed class Hotkeys : IDisposable
{
    private readonly nint handle;
    private readonly HwndSource source;
    private readonly Settings prefs;
    private readonly Dictionary<Command, int> registered = [];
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
        if (message == Native.HotKeyMessage && wParam >= 100 && wParam <= int.MaxValue)
        {
            var command = (Command)((int)wParam - 100);
            if (!registered.TryGetValue(command, out var key) || key != (lParam & ~0x4000)) return 0;
            handled = true;
            source.Dispatcher.InvokeAsync(() =>
            {
                // A queued message can outlive its registration during remapping.
                if (registered.TryGetValue(command, out var current) && current == key) Invoked?.Invoke(command);
            });
        }
        return 0;
    }

    public void Release()
    {
        foreach (var command in registered.Keys) Native.UnregisterHotKey(handle, 100 + (int)command);
        registered.Clear();
    }

    public void Register()
    {
        Release();
        Failed.Clear();
        foreach (var (command, key) in prefs.Keys)
        {
            if (key.Key == Key.None || (command == Command.Repeat && !prefs.RememberRegion)) continue;
            int vk = KeyInterop.VirtualKeyFromKey(key.Key);
            if (vk == 0 || !Native.RegisterHotKey(handle, 100 + (int)command, 0x4000 | (uint)key.Mods, (uint)vk))
                Failed.Add(command);
            else registered.Add(command, (vk << 16) | (int)key.Mods);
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
    private static readonly string[] titles = ["Quick menu", "Capture region", "Capture window", "Capture screen", "Start / stop recording", "Mark moment", "Copy details for agent", "Copy text from region", "Repeat last region", "Export for agent", "Edit last screenshot", "Pin last screenshot"];
    private readonly Button[] tabs = new Button[3];
    private readonly StackPanel[] pages = [new(), new(), new()];

    public Preferences(Settings prefs, Hotkeys hotkeys, Action quit, Action? forgetRegion = null,
        Func<Task<ReleaseResult>>? checkUpdates = null) : base("Quishot settings", 412, 600, taskbar: true)
    {
        this.prefs = prefs;
        this.hotkeys = hotkeys;
        var shell = new DockPanel { Margin = new Thickness(19, 13, 19, 0) };
        Body.Child = shell;
        var logo = new Image { Source = Branding.Wordmark, Width = 95, Stretch = Stretch.Uniform };
        System.Windows.Automation.AutomationProperties.SetName(logo, "Quishot");
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        var title = Opposite(Row(logo, Gap(8), Label("v" + ReleaseCheck.AppVersion(typeof(App).Assembly), 12, Muted),
            Gap(13), new Border { Background = Hairline, Width = 1, Height = 16 },
            Gap(13), Label("Settings", 14, Muted, true)), IconButton("close", "Close settings", Close));
        DockPanel.SetDock(title, Dock.Top);
        shell.Children.Add(title);
        var segments = Row();
        foreach (var (name, i) in new[] { "General", "Capture", "Shortcuts" }.Select((name, i) => (name, i)))
        {
            var button = Button(name, name, () => SelectTab(i), 121);
            button.ToolTip = null;
            tabs[i] = button;
            segments.Children.Add(button);
        }
        var tabsBar = Surface(segments, 12);
        tabsBar.Margin = new Thickness(0, 13, 0, 12);
        DockPanel.SetDock(tabsBar, Dock.Top);
        shell.Children.Add(tabsBar);
        var shortcuts = pages[2];
        foreach (var key in Enum.GetValues<Command>().OrderBy(k => k == Command.Text ? 0 : (int)k))
        {
            var button = Button("", "Change shortcut for " + titles[(int)key], () => Listen(key), 151);
            button.FontSize = 12;
            button.MinHeight = 26;
            button.Background = Ink;
            buttons.Add(key, button);
            var row = Opposite(Label(titles[(int)key]), button);
            row.Height = 29;
            shortcuts.Children.Add(row);
        }
        message.Height = 25;
        shortcuts.Children.Add(message);
        var content = pages[0];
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
        automatic.Margin = new Thickness(-5, 1, 0, 0);
        content.Children.Add(automatic);
        content.Children.Add(new Switch("Check for updates automatically", prefs.AutomaticUpdates, enabled =>
        {
            prefs.AutomaticUpdates = enabled;
            prefs.Save();
        })
        {
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-5, 0, 0, 4),
            ToolTip = "Check GitHub daily. Nothing installs automatically."
        });
        content.Children.Add(Rule());
        var (edit, editHint) = AddToggle(content, "Edit after capture", "",
            prefs.Edit, value => prefs.Edit = value);
        edit.Margin = new Thickness(-5, 8, 0, 0);
        void ApplyPrivacy(bool enabled)
        {
            edit.IsEnabled = !enabled;
            editHint.Text = enabled ? "Privacy mode requires review before copying." : "Copy immediately, then open the editor.";
        }
        ApplyPrivacy(prefs.Privacy);
        content.Children.Add(Rule());
        content.Children.Add(Section("Recording"));
        content.Children.Add(micRow);
        var qualities = Row();
        var hint = Label("", 12, Muted);
        hint.Margin = new Thickness(0, 3, 0, 6);
        void RefreshQuality()
        {
            foreach (Button button in qualities.Children)
            {
                bool selected = (RecordingQuality)button.Tag == prefs.Quality;
                button.Background = selected ? Active : Brushes.Transparent;
                button.Foreground = selected ? White : Muted;
            }
            hint.Text = prefs.Quality.Hint();
        }
        foreach (var quality in Enum.GetValues<RecordingQuality>())
        {
            var button = Button(quality.ToString(), $"{quality} video quality", () =>
            {
                prefs.Quality = quality;
                RefreshQuality();
                prefs.Save();
            }, 82);
            button.Tag = quality;
            button.FontSize = 12;
            button.ToolTip = quality.Hint();
            qualities.Children.Add(button);
        }
        RefreshQuality();
        content.Children.Add(Opposite(Label("Video quality"), Surface(qualities)));
        content.Children.Add(hint);
        AddToggle(content, "Demo background", "Frame Window and App recordings on a soft gradient.",
            prefs.DemoBackground, value => prefs.DemoBackground = value);
        AddToggle(content, "Smooth pointer", "Ease movement in the video, including clicks and drags.",
            prefs.SmoothPointer, value => prefs.SmoothPointer = value);
        var capture = pages[1];
        capture.Children.Add(Section("Screenshots"));
        AddToggle(capture, "Save screenshots", "Turn off to copy only. Recordings still save to disk.",
            prefs.SaveScreenshots, value => prefs.SaveScreenshots = value);
        AddToggle(capture, "Remember last region", "Repeat a region screenshot until you quit Quishot.",
            prefs.RememberRegion, value =>
            {
                prefs.RememberRegion = value;
                if (!value) forgetRegion?.Invoke();
                hotkeys.Register();
                Refresh();
            });
        AddToggle(capture, "Privacy mode", "Review screenshots and text before saving or copying.",
            prefs.Privacy, value => { prefs.Privacy = value; ApplyPrivacy(value); });
        capture.Children.Add(Rule());
        capture.Children.Add(Section("Window and App"));
        AddToggle(capture, "Highlight windows", "Hover to select. In App, press Tab for the list. Turn off to open the list directly in App.",
            prefs.HighlightWindows, value => prefs.HighlightWindows = value);
        capture.Children.Add(Rule());
        capture.Children.Add(Section("Agent export"));
        AddToggle(capture, "Include video in ZIP", "Turn off to share only marked frames and timestamps.",
            prefs.IncludeVideo, value => prefs.IncludeVideo = value);

        var bottom = Opposite(Button("Quit Quishot", "Quit Quishot", quit),
            Button("Done", "Done", Close, 80, true));
        var check = Button("Check for updates", "Check for updates", null);
        check.Foreground = Accent;
        check.FontSize = 12;
        check.HorizontalAlignment = HorizontalAlignment.Center;
        check.Margin = new Thickness(20, 0, 0, 0);
        ReleaseResult? available = null;
        check.Click += async (_, _) =>
        {
            if (available != null)
            {
                if (!available.OpenPage()) check.Content = "Couldn’t open GitHub";
                return;
            }
            if (checkUpdates == null) return;
            check.IsEnabled = false;
            check.Content = "Checking GitHub…";
            var result = await checkUpdates();
            if (!result.Failed && result.Tag != null)
            {
                available = result;
                check.Content = "View update ↗";
                check.ToolTip = result.Message;
                System.Windows.Automation.AutomationProperties.SetName(check, "View release on GitHub");
            }
            else
            {
                check.Content = result.Failed ? "Check failed" : result.Message;
                await Task.Delay(4000);
                check.Content = "Check for updates";
            }
            check.IsEnabled = true;
        };
        bottom.Children.Add(check);
        bottom.Height = 61;
        var footer = new StackPanel { Children = { Rule(), bottom } };
        DockPanel.SetDock(footer, Dock.Bottom);
        shell.Children.Add(footer);
        var body = new Grid();
        foreach (var page in pages) body.Children.Add(page);
        shell.Children.Add(body);
        PreviewKeyDown += OnKey;
        Deactivated += (_, _) => { if (listening != null) Finish(); };
        Closed += (_, _) => { if (listening != null) Finish(); };
        Refresh();
        SelectTab(hotkeys.Failed.Count > 0 ? 2 : 0);
    }

    internal void SelectTab(int index)
    {
        if (listening != null) Finish();
        for (var i = 0; i < tabs.Length; ++i)
        {
            bool selected = i == index;
            tabs[i].Background = selected ? Active : Brushes.Transparent;
            tabs[i].Foreground = selected ? White : Muted;
            pages[i].Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private (Switch Toggle, TextBlock Hint) AddToggle(StackPanel panel, string label, string detail, bool value, Action<bool> change)
    {
        var toggle = new Switch(label, value, next => { change(next); prefs.Save(); })
        {
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-5, 0, 0, 0)
        };
        var note = Label(detail, 12, Muted);
        note.Margin = new Thickness(41, 0, 0, panel == pages[1] ? 7 : 13);
        note.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(toggle);
        panel.Children.Add(note);
        return (toggle, note);
    }

    private static TextBlock Section(string text)
    {
        var label = Label(text, 12, Muted, true);
        label.Height = 28;
        label.Padding = new Thickness(0, 7, 0, 0);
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
            button.IsEnabled = key != Command.Repeat || prefs.RememberRegion;
            button.Content = !button.IsEnabled ? "Enable in Capture" :
                listening == key ? "Press shortcut…" : prefs.Keys[key].Key == Key.None ? "Off" : prefs.Keys[key].ToString();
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
