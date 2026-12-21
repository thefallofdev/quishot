using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace Quishot.Desktop;

internal sealed partial class PreferencesWindow : Window
{
    private readonly PreviewPreferences prefs;
    private readonly GlobalKeys keys;
    private readonly Func<bool> save;
    private readonly Action quit;
    private readonly Func<Task<ReleaseResult>> check;
    private ReleaseResult? offered;
    private readonly Dictionary<BarAction, Button> buttons = [];
    private BarAction? editing;
    private bool updating;

    internal PreferencesWindow(PreviewPreferences prefs, GlobalKeys keys, int page, Func<bool> save, Action quit, Func<Task<ReleaseResult>> check)
    {
        InitializeComponent();
        this.prefs = prefs;
        this.keys = keys;
        this.save = save;
        this.quit = quit;
        this.check = check;
        GeneralTab.Click += (_, _) => SelectTab(0);
        CaptureTab.Click += (_, _) => SelectTab(1);
        ShortcutsTab.Click += (_, _) => SelectTab(2);
        if (OperatingSystem.IsMacOS())
        {
            Tabs.ColumnDefinitions = new ColumnDefinitions("*,*,*,*");
            PermissionsTab.IsVisible = true;
            PermissionsTab.Click += (_, _) => SelectTab(3);
            Activated += (_, _) => RefreshAccess();
        }
        UpdateFolder();
        var login = NativeShell.Login();
        Startup.IsChecked = login == 1;
        LoginHint.IsVisible = login == 2;
        LoginHint.Text = login == 2 ? "Allow Quishot in System Settings → Login Items." : "Start Quishot when you sign in.";
        Startup.Click += (_, _) =>
        {
            var state = NativeShell.Login(Startup.IsChecked == true ? 1 : 0);
            Startup.IsChecked = state == 1;
            LoginHint.IsVisible = state is 2 or -1;
            LoginHint.Text = state switch
            {
                2 => "Allow Quishot in System Settings → Login Items.",
                -1 => "Couldn’t update login items. Check your system settings.",
                _ => "Start Quishot when you sign in."
            };
        };
        VersionLabel.Text = "v" + ReleaseCheck.AppVersion(typeof(App).Assembly);
        var background = OperatingSystem.IsMacOS() ? "Closing the capture bar keeps Quishot in the menu bar." :
            "Closing the capture bar keeps Quishot in the system tray.";
        ToolTip.SetTip(UpdateButton, "Check GitHub for a newer version of Quishot");
        ToolTip.SetTip(Startup, background);
        AutomaticUpdates.IsChecked = prefs.AutomaticUpdates;
        AutomaticUpdates.IsCheckedChanged += (_, _) => { prefs.AutomaticUpdates = AutomaticUpdates.IsChecked == true; Save(); };
        void RefreshQuality()
        {
            foreach (var button in Qualities.Children.OfType<Button>())
                button.Classes.Set("selected", button.Tag is RecordingQuality level && level == prefs.Quality);
            QualityHint.Text = prefs.Quality.Hint();
        }
        foreach (var level in Enum.GetValues<RecordingQuality>())
        {
            double width = level switch { RecordingQuality.High => 64, RecordingQuality.Maximum => 78, _ => 74 };
            var button = new Button
            {
                Content = level.ToString(),
                Tag = level,
                Width = width,
                Height = 24,
                MinHeight = 24,
                FontSize = 11.5,
                Padding = new Avalonia.Thickness(4, 0),
                CornerRadius = new Avalonia.CornerRadius(6)
            };
            button.Classes.Add("tab");
            AutomationProperties.SetName(button, $"{level} video quality");
            ToolTip.SetTip(button, level.Hint());
            button.Click += (_, _) => { prefs.Quality = level; RefreshQuality(); Save(); };
            Qualities.Children.Add(button);
        }
        RefreshQuality();
        Demo.IsChecked = prefs.Demo;
        Smooth.IsChecked = prefs.Smooth;
        Demo.IsCheckedChanged += (_, _) => { prefs.Demo = Demo.IsChecked == true; Save(); };
        Smooth.IsCheckedChanged += (_, _) => { prefs.Smooth = Smooth.IsChecked == true; Save(); };
        Target.ItemsSource = new[] { Scope.Region, Scope.Window, Scope.App, Scope.Screen };
        Target.SelectedItem = prefs.RecordScope;
        Target.SelectionChanged += (_, _) =>
        {
            if (Target.SelectedItem is Scope scope) { prefs.RecordScope = scope; Save(); }
        };
        Input.SelectionChanged += (_, _) =>
        {
            if (updating || Input.SelectedItem is not InputDevice item) return;
            prefs.InputId = item.Id == "" ? null : item.Id;
            ToolTip.SetTip(Input, item.Name);
            Save();
        };
        Opened += async (_, _) => await ReadDevices();
        Narrate.IsChecked = prefs.Microphone;
        SaveImages.IsChecked = prefs.SaveImages;
        Remember.IsChecked = prefs.RememberRegion;
        Video.IsChecked = prefs.IncludeVideo;
        EditAfter.IsChecked = prefs.EditAfter;
        Privacy.IsChecked = prefs.Privacy;
        Highlight.IsChecked = prefs.Highlight;
        void ApplyPrivacy(bool enabled)
        {
            EditAfter.IsEnabled = !enabled;
            EditAfterDesc.Text = enabled ? "Privacy mode requires review before copying." : "Copy immediately, then open the editor.";
        }
        ApplyPrivacy(prefs.Privacy);
        EditAfter.IsCheckedChanged += (_, _) => { prefs.EditAfter = EditAfter.IsChecked == true; Save(); };
        Privacy.IsCheckedChanged += (_, _) =>
        {
            prefs.Privacy = Privacy.IsChecked == true;
            ApplyPrivacy(prefs.Privacy);
            Save();
        };
        Highlight.IsCheckedChanged += (_, _) => { prefs.Highlight = Highlight.IsChecked == true; Save(); };
        Narrate.IsCheckedChanged += (_, _) => { prefs.Microphone = Narrate.IsChecked == true; Save(); };
        Video.IsCheckedChanged += (_, _) => { prefs.IncludeVideo = Video.IsChecked == true; Save(); };
        SaveImages.IsCheckedChanged += (_, _) => { prefs.SaveImages = SaveImages.IsChecked == true; Save(); };
        Remember.IsCheckedChanged += (_, _) =>
        {
            prefs.RememberRegion = Remember.IsChecked == true;
            keys.Apply();
            RefreshShortcuts();
            Save();
        };
        var edge = SolidColorBrush.Parse(ThemeTokens.Edge);
        bool firstRow = true;
        foreach (var (action, title) in PreviewPreferences.Labels)
        {
            if (!firstRow) Bindings.Children.Add(new Border { Height = 1, Background = edge });
            firstRow = false;
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Height = 32, Margin = new Avalonia.Thickness(12, 0, 10, 0) };
            var button = new Button();
            button.Classes.Add("binding");
            AutomationProperties.SetName(button, "Change shortcut for " + title);
            button.Click += (_, _) => Listen(action);
            buttons.Add(action, button);
            Grid.SetColumn(button, 1);
            row.Children.Add(new TextBlock { Text = title, FontSize = 12.5 });
            row.Children.Add(button);
            Bindings.Children.Add(row);
        }
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        Deactivated += (_, _) => CancelListen();
        Closing += (_, _) => CancelListen();
        SelectTab(page);
    }

    private async Task ReadDevices()
    {
        updating = true;
        try
        {
            var devices = new List<InputDevice> { new("", "System default") };
            try { devices.AddRange(await NativeShell.Inputs()); }
            catch (Exception) { ShowError("Couldn’t load microphone inputs."); }
            if (prefs.InputId != null && !devices.Any(d => d.Id == prefs.InputId))
                devices.Add(new(prefs.InputId, "Disconnected"));
            Input.ItemsSource = devices;
            Input.SelectedItem = devices.First(d => d.Id == (prefs.InputId ?? ""));
            ToolTip.SetTip(Input, Input.SelectedItem.ToString());
        }
        finally { updating = false; }
    }

    private void UpdateFolder()
    {
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(prefs.Folder));
        FolderName.Text = name.Length > 0 ? name : prefs.Folder;
        ToolTip.SetTip(FolderButton, prefs.Folder);
    }

    private async void ChooseFolder(object? sender, RoutedEventArgs e)
    {
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            { Title = "Save Quishot captures to", AllowMultiple = false });
            if (folders.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
            prefs.Folder = path;
            UpdateFolder();
            Save();
        }
        catch (Exception) { ShowError("Choose an accessible local folder."); }
    }

    private void Save()
    {
        ErrorBox.IsVisible = false;
        if (!save()) ShowError("Couldn’t save preferences. Changes apply until you quit.");
    }

    private void ShowError(string text) { Error.Text = text; ErrorBox.IsVisible = true; }

    internal void SelectTab(int index)
    {
        CancelListen();
        ErrorBox.IsVisible = false;
        PermissionsPage.IsVisible = index == 3;
        PermissionsTab.Classes.Set("selected", PermissionsPage.IsVisible);
        RefreshAccess();
        General.IsVisible = index == 0;
        CapturePage.IsVisible = index == 1;
        ShortcutPage.IsVisible = index == 2;
        GeneralTab.Classes.Set("selected", General.IsVisible);
        CaptureTab.Classes.Set("selected", CapturePage.IsVisible);
        ShortcutsTab.Classes.Set("selected", ShortcutPage.IsVisible);
        RefreshShortcuts();
    }

    private void RefreshAccess()
    {
        if (!OperatingSystem.IsMacOS() || !PermissionsPage.IsVisible) return;
        ScreenStatus.Text = MacAccess.Allowed ? "Allowed" : "Access needed";
        MicStatus.Text = MacAccess.Microphone;
    }
    private void ScreenSettings(object? sender, RoutedEventArgs e)
    {
        if (!MacAccess.Privacy("ScreenCapture")) ShowError("Open Screen Recording in Privacy & Security.");
    }
    private void MicSettings(object? sender, RoutedEventArgs e)
    {
        if (!MacAccess.Privacy("Microphone")) ShowError("Open Microphone in Privacy & Security.");
    }

    internal void RefreshShortcuts()
    {
        var accent = SolidColorBrush.Parse(ThemeTokens.Ice);
        var error = SolidColorBrush.Parse(ThemeTokens.Red);
        var muted = SolidColorBrush.Parse(ThemeTokens.Muted);
        var active = SolidColorBrush.Parse(ThemeTokens.TextStrong);
        var edge = SolidColorBrush.Parse(ThemeTokens.Edge);
        foreach (var (command, button) in buttons)
        {
            button.IsEnabled = command != BarAction.Repeat || prefs.RememberRegion;
            button.Content = !button.IsEnabled ? "Enable in Capture" :
                editing == command ? "Press shortcut…" : prefs.Keys[command].ToString();
            button.Foreground = editing == command ? accent : keys.Conflicts.Contains(command) ? error :
                prefs.Keys[command].IsOff ? muted : active;
            button.BorderBrush = editing == command ? accent : keys.Conflicts.Contains(command) ? error : edge;
        }
        Keyboard.IsVisible = editing == null && prefs.Keys[BarAction.Quick] == KeyBinding.MacQuick && keys.Conflicts.Contains(BarAction.Quick) &&
            NativeShell.SystemOwns(prefs.Keys[BarAction.Quick]);
        KeyHint.Foreground = keys.Conflicts.Count > 0 ? error : muted;
        KeyHint.Text = editing != null ? "Press a shortcut. Backspace turns it off. Esc cancels." :
            Keyboard.IsVisible ? "Free ⇧⌘3 under Keyboard Shortcuts → Screenshots." :
            keys.Conflicts.Count > 0 ? "Shortcuts in red are in use. Choose another combination." :
            "Click a shortcut to change it. Backspace turns it off.";
    }

    internal void Listen(BarAction action)
    {
        keys.Suspend();
        editing = action;
        RefreshShortcuts();
    }

    private void CancelListen()
    {
        if (editing == null) return;
        editing = null;
        keys.Apply();
        RefreshShortcuts();
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (editing == null)
        {
            if (e.Key == Key.Escape) { e.Handled = true; Close(); }
            return;
        }
        e.Handled = true;
        if (e.Key == Key.Escape) { CancelListen(); return; }
        if (e.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
        Assign(e.Key is Key.Back or Key.Delete ? default : new KeyBinding(e.KeyModifiers, e.Key));
    }

    internal void Assign(KeyBinding binding)
    {
        if (editing == null) return;
        var problem = keys.Assign(editing.Value, binding);
        if (problem != null) { KeyHint.Text = problem; return; }
        editing = null;
        RefreshShortcuts();
        Save();
    }

    private void KeyboardSettings(object? sender, RoutedEventArgs e)
    {
        if (!MainWindow.OpenSystemKeyboard()) KeyHint.Text = "Open System Settings → Keyboard → Keyboard Shortcuts.";
    }
    private void MoveDialog(object? sender, PointerPressedEventArgs e)
    {
        if (!e.Handled && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e);
    }
    private void QuitApp(object? sender, RoutedEventArgs e) => quit();
    private async void CheckNow(object? sender, RoutedEventArgs e)
    {
        if (offered != null)
        {
            if (!offered.OpenPage()) ShowError("Could not open GitHub. Check your default browser.");
            return;
        }
        UpdateButton.IsEnabled = false;
        UpdateButton.Content = "Checking GitHub\u2026";
        var result = await check();
        if (!result.Failed && result.Tag != null)
        {
            offered = result;
            UpdateButton.Content = "View update \u2197";
            ToolTip.SetTip(UpdateButton, result.Message);
        }
        else
        {
            UpdateButton.Content = result.Failed ? "Check failed" : result.Message;
            await Task.Delay(4000);
            UpdateButton.Content = "Check for updates";
        }
        UpdateButton.IsEnabled = true;
    }
    private void Done(object? sender, RoutedEventArgs e) => Close();
}
