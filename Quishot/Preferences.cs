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
    private readonly TextBlock message = Label("", 11.5, Muted);
    private Command? listening;
    private static readonly string[] titles = ["Quick menu", "Capture region", "Capture window", "Capture screen", "Start / stop recording", "Mark moment", "Copy details for agent", "Copy text from region", "Repeat last region", "Export for agent", "Edit last screenshot", "Pin last screenshot"];
    private readonly Button[] tabs = new Button[3];
    private readonly StackPanel[] pages = [new(), new(), new()];

    public Preferences(Settings prefs, Hotkeys hotkeys, Action quit, Action? forgetRegion = null,
        Func<Task<ReleaseResult>>? checkUpdates = null) : base("Quishot settings", 428, 668, ThemeTokens.RadiusPanel, taskbar: true)
    {
        this.prefs = prefs;
        this.hotkeys = hotkeys;
        var shell = new DockPanel { Margin = new Thickness(18, 14, 18, 0) };
        Body.Child = shell;
        var logo = new Image { Source = Branding.Wordmark, Width = 92, Stretch = Stretch.Uniform };
        System.Windows.Automation.AutomationProperties.SetName(logo, "Quishot");
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        var title = Opposite(Row(logo, Gap(8), Label("v" + ReleaseCheck.AppVersion(typeof(App).Assembly), 11.5, SectionColor, tabular: true),
            Gap(11), new Border { Background = Hairline, Width = 1, Height = 15 },
            Gap(11), Label("Settings", 13.5, Muted, true)), IconButton("close", "Close settings", Close));
        DockPanel.SetDock(title, Dock.Top);
        shell.Children.Add(title);

        var segments = new Grid();
        for (int i = 0; i < 3; i++) segments.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        foreach (var (name, i) in new[] { "General", "Capture", "Shortcuts" }.Select((name, i) => (name, i)))
        {
            var button = Button(name, name, () => SelectTab(i));
            button.ToolTip = null;
            button.MinHeight = 28;
            button.Height = 28;
            button.Resources["ButtonRadius"] = new CornerRadius(ThemeTokens.RadiusRow);
            Grid.SetColumn(button, i);
            tabs[i] = button;
            segments.Children.Add(button);
        }
        var tabsBar = Surface(segments, ThemeTokens.RadiusSegment);
        tabsBar.Margin = new Thickness(0, 12, 0, 8);
        DockPanel.SetDock(tabsBar, Dock.Top);
        shell.Children.Add(tabsBar);

        // Shortcuts tab — grouped list with compact keycap buttons
        var shortcutRows = new List<UIElement>();
        foreach (var key in Enum.GetValues<Command>().OrderBy(k => k == Command.Text ? 0 : (int)k))
        {
            var button = Button("", "Change shortcut for " + titles[(int)key], () => Listen(key), 146);
            button.FontSize = 11.5;
            button.MinHeight = 24;
            button.Height = 24;
            button.Padding = new Thickness(8, 0, 8, 0);
            button.Background = Field;
            button.BorderBrush = Hairline;
            button.Resources["ButtonRadius"] = new CornerRadius(6);
            System.Windows.Documents.Typography.SetNumeralAlignment(button, FontNumeralAlignment.Tabular);
            buttons.Add(key, button);
            var rowLabel = Label(titles[(int)key], 12.5, Text);
            var row = new Border { Height = 32, Padding = new Thickness(12, 0, 10, 0), Child = Opposite(rowLabel, button) };
            shortcutRows.Add(row);
        }
        pages[2].Children.Add(Group([.. shortcutRows]));
        message.Margin = new Thickness(4, 9, 4, 0);
        message.TextWrapping = TextWrapping.Wrap;
        pages[2].Children.Add(message);

        // General tab — xenap grouped sections (App + Recording)
        var content = pages[0];
        var folder = Label(System.IO.Path.GetFileName(prefs.Folder), 12, Text);
        folder.MaxWidth = 195;
        var folderBtn = PillButton(Row(folder, Gap(7), Icon("folder", 14, IconColor)), "Change capture folder", () =>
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

        var startup = new StartupRegistration();
        var automatic = new Switch("Start with Windows", "Start quietly in the tray when you sign in.", startup.Enabled, enabled =>
        {
            try { startup.Enabled = enabled; }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
                MessageBox.Show(this, "Windows could not change the startup setting.", "Quishot");
                return false;
            }
            return true;
        }, row: true);
        var autoUpdates = new Switch("Check for updates automatically", "Check GitHub daily. Nothing installs automatically.", prefs.AutomaticUpdates, enabled =>
        {
            prefs.AutomaticUpdates = enabled;
            prefs.Save();
        }, row: true);
        var edit = new Switch("Edit after capture", "", prefs.Edit, value => { prefs.Edit = value; prefs.Save(); }, row: true);
        void ApplyPrivacy(bool enabled)
        {
            edit.IsEnabled = !enabled;
            if (edit.Description != null)
                edit.Description.Text = enabled ? "Privacy mode requires review before copying." : "Copy immediately, then open the editor.";
        }
        ApplyPrivacy(prefs.Privacy);

        content.Children.Add(Section("App", first: true));
        content.Children.Add(Group(
            SettingRow("Save to", null, folderBtn),
            automatic,
            autoUpdates,
            edit));

        var mics = Recording.Mics();
        var ids = new List<string?> { null };
        ids.AddRange(mics.Select(m => m.DeviceName));
        var input = Label("", 12, Text);
        input.MaxWidth = 195;
        void RefreshMic()
        {
            input.Text = prefs.Mic == null ? "System default" : mics.FirstOrDefault(m => m.DeviceName == prefs.Mic)?.FriendlyName ?? "Disconnected";
            input.ToolTip = input.Text;
        }
        RefreshMic();
        var mic = PillButton(Row(input, Gap(7), Icon("expand", 13, Muted)), "Change microphone", () =>
        {
            var options = new List<Choice> { new("System default", "mic") };
            options.AddRange(mics.Select(m => new Choice(m.FriendlyName, "mic")));
            var menu = new QuickMenu(options, Math.Max(0, ids.IndexOf(prefs.Mic)), true, "Microphone");
            if (menu.Pick() != null) { prefs.Mic = ids[menu.Index]; prefs.Save(); RefreshMic(); }
        });

        var qualities = Row();
        var hint = Label("", 11.5, Muted);
        hint.Margin = new Thickness(0, 5, 0, 0);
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
            double width = quality switch { RecordingQuality.High => 64, RecordingQuality.Maximum => 78, _ => 74 };
            var button = Button(quality.ToString(), $"{quality} video quality", () =>
            {
                prefs.Quality = quality;
                RefreshQuality();
                prefs.Save();
            }, width);
            button.Tag = quality;
            button.FontSize = 11.5;
            button.MinHeight = 24;
            button.Height = 24;
            button.Padding = new Thickness(4, 0, 4, 0);
            button.Resources["ButtonRadius"] = new CornerRadius(6);
            button.ToolTip = quality.Hint();
            qualities.Children.Add(button);
        }
        RefreshQuality();
        var qualityControl = Surface(qualities, ThemeTokens.RadiusControl, 2);
        var qualityTitle = Label("Video quality", 13, White);
        qualityTitle.FontWeight = FontWeights.Medium;
        var qualityRow = new Border
        {
            Padding = new Thickness(13, 8, 12, 8),
            Child = new StackPanel { Children = { Opposite(qualityTitle, qualityControl), hint } }
        };

        var demoToggle = new Switch("Demo background", "Frame Window and App recordings on a soft backdrop.",
            prefs.DemoBackground, value => { prefs.DemoBackground = value; prefs.Save(); }, row: true);
        var smoothToggle = new Switch("Smooth pointer", "Ease movement in the video, including clicks and drags.",
            prefs.SmoothPointer, value => { prefs.SmoothPointer = value; prefs.Save(); }, row: true);

        content.Children.Add(Section("Recording"));
        content.Children.Add(Group(
            SettingRow("Microphone", null, mic),
            qualityRow,
            demoToggle,
            smoothToggle));

        // Capture tab — xenap grouped sections (Screenshots, Window & App, Agent export)
        var capture = pages[1];
        capture.Children.Add(Section("Screenshots", first: true));
        capture.Children.Add(Group(
            new Switch("Save screenshots", "Turn off to copy only. Recordings still save to disk.",
                prefs.SaveScreenshots, value => { prefs.SaveScreenshots = value; prefs.Save(); }, row: true),
            new Switch("Remember last region", "Repeat a region screenshot until you quit Quishot.",
                prefs.RememberRegion, value =>
                {
                    prefs.RememberRegion = value;
                    if (!value) forgetRegion?.Invoke();
                    hotkeys.Register();
                    Refresh();
                    prefs.Save();
                }, row: true),
            new Switch("Privacy mode", "Review screenshots and text before saving or copying.",
                prefs.Privacy, value => { prefs.Privacy = value; ApplyPrivacy(value); prefs.Save(); }, row: true)));

        capture.Children.Add(Section("Window and App"));
        capture.Children.Add(Group(
            new Switch("Highlight windows", "Hover to select. In App, press Tab for the list. Turn off to open the list directly in App.",
                prefs.HighlightWindows, value => { prefs.HighlightWindows = value; prefs.Save(); }, row: true)));

        capture.Children.Add(Section("Agent export"));
        capture.Children.Add(Group(
            new Switch("Include video in ZIP", "Turn off to share only marked frames and timestamps.",
                prefs.IncludeVideo, value => { prefs.IncludeVideo = value; prefs.Save(); }, row: true)));

        var bottom = Opposite(Button("Quit Quishot", "Quit Quishot", quit),
            Button("Done", "Done", Close, 78, true));
        var check = Button("Check for updates", "Check for updates", null);
        check.Foreground = Accent;
        check.FontSize = 12;
        check.HorizontalAlignment = HorizontalAlignment.Center;
        check.Margin = new Thickness(16, 0, 0, 0);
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
        bottom.Height = 56;
        var footer = new StackPanel { Children = { Rule(), bottom } };
        DockPanel.SetDock(footer, Dock.Bottom);
        shell.Children.Add(footer);

        var body = new Grid();
        foreach (var page in pages) body.Children.Add(page);
        shell.Children.Add(new ScrollViewer
        {
            Content = body,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 0, 0, 8)
        });
        PreviewKeyDown += OnKey;
        Deactivated += (_, _) => { if (listening != null) Finish(); };
        Closed += (_, _) => { if (listening != null) Finish(); };
        Refresh();
        SelectTab(hotkeys.Failed.Count > 0 ? 2 : 0);
    }

    private static Button PillButton(object content, string title, Action click)
    {
        var button = Button(content, title, click);
        button.Background = Field;
        button.BorderBrush = Hairline;
        button.MinHeight = 28;
        button.Height = 28;
        button.Padding = new Thickness(9, 0, 9, 0);
        button.Resources["ButtonRadius"] = new CornerRadius(ThemeTokens.RadiusRow);
        return button;
    }

    private static Border SettingRow(string title, TextBlock? hint, UIElement control)
    {
        var label = Label(title, 13, White);
        label.FontWeight = FontWeights.Medium;
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { label } };
        if (hint != null) left.Children.Add(hint);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(left, 0);
        Grid.SetColumn(control, 1);
        if (control is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(left);
        grid.Children.Add(control);
        return new Border { Padding = new Thickness(13, 7, 12, 7), MinHeight = 40, Child = grid };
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

    private static TextBlock Section(string text, bool first = false)
    {
        var label = Label(text, 11.5, SectionColor);
        label.FontWeight = FontWeights.Medium;
        label.Margin = new Thickness(4, first ? 2 : 12, 0, 6);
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
            button.Foreground = listening == key ? Accent : hotkeys.Failed.Contains(key) ? Coral :
                prefs.Keys[key].Key == Key.None ? Muted : White;
            button.BorderBrush = listening == key ? Accent : hotkeys.Failed.Contains(key) ? Coral : Hairline;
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
