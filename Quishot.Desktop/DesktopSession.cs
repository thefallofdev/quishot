using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Threading;
using static Quishot.Desktop.KeyBinding;

namespace Quishot.Desktop;

internal sealed partial class MainWindow
{
    private PreviewPreferences prefs = new();
    private string settingsRoot = PreviewPreferences.Root;
    private NativeShell? shell;
    private GlobalKeys? keys;
    private PreferencesWindow? preferences;
    private QuickPalette? palette;
    private bool preparingQuick;
    private BarAction quickSelection = BarAction.Region;
    private (FramePlan Plan, DisplayMap[] Screens)? region;
    private bool hasMenu, quitting, syncing, systemConflict;
    private readonly DispatcherTimer conflictTimer = new() { Interval = TimeSpan.FromSeconds(2) };

    internal void ConnectDesktop(IClassicDesktopStyleApplicationLifetime lifetime, bool tray)
    {
        Opened += Start;
        void Start(object? sender, EventArgs e)
        {
            Opened -= Start;
            StartSession();
            InitializeOnboarding();
            if (tray && hasMenu) Dispatcher.UIThread.Post(HidePanel);
        }
        lifetime.ShutdownRequested += (_, e) =>
        {
            if (movie != null || busy)
            {
                e.Cancel = true;
                if (!busy) RequestQuit();
            }
        };
        if (Application.Current?.TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime activation)
            activation.Activated += (_, e) => { if (e.Kind == ActivationKind.Reopen) ShowPanel(); };
    }

    private void StartSession()
    {
        prefs = PreviewPreferences.Load(settingsRoot, out var damaged);
        SyncPanel();
        shell = new NativeShell(this, id => keys?.Receive(id),
            action => Dispatcher.UIThread.Post(() => Dispatch(action)));
        keys = new GlobalKeys(shell, prefs, Dispatch);
        keys.Apply();
        EditAfter.IsCheckedChanged += PanelChanged;
        Demo.IsCheckedChanged += PanelChanged;
        Smooth.IsCheckedChanged += PanelChanged;
        Mic.IsCheckedChanged += PanelChanged;
        IncludeVideo.IsCheckedChanged += PanelChanged;
        conflictTimer.Tick += (_, _) => RecheckSystemKey();
        Activated += (_, _) => RecheckSystemKey();
        Closed += (_, _) =>
        {
            quitting = true;
            conflictTimer.Stop();
            keys.Suspend();
            shell.Dispose();
            toast?.Close();
            foreach (var pin in pins.ToArray()) pin.Close();
        };
        RefreshBindings();
        if (damaged) Warn("Couldn’t load preferences. Privacy review is on. Saving, narration and shortcuts are off.");
    }

    private void PanelChanged(object? sender, RoutedEventArgs args)
    {
        if (syncing) return;
        prefs.EditAfter = EditAfter.IsChecked == true;
        prefs.Demo = Demo.IsChecked == true;
        prefs.Smooth = Smooth.IsChecked == true;
        prefs.Microphone = Mic.IsChecked == true;
        prefs.IncludeVideo = IncludeVideo.IsChecked == true;
        Persist();
    }

    private void SyncTools()
    {
        PrivateLabel.IsVisible = !video && prefs.Privacy;
        EditAfter.IsVisible = !video && !prefs.Privacy;
        Effects.IsVisible = video && OperatingSystem.IsMacOS();
        Demo.IsEnabled = mode is Scope.Window or Scope.App;
        Demo.Opacity = Demo.IsEnabled ? 1 : .46;
    }

    private void SyncPanel()
    {
        syncing = true;
        folder = prefs.Folder;
        EditAfter.IsChecked = prefs.EditAfter;
        Demo.IsChecked = prefs.Demo;
        Smooth.IsChecked = prefs.Smooth;
        Mic.IsChecked = prefs.Microphone;
        IncludeVideo.IsChecked = prefs.IncludeVideo;
        if (!prefs.RememberRegion) region = null;
        Select(video ? prefs.RecordScope : photoScope);
        syncing = false;
    }

    private bool Persist()
    {
        if (prefs.Save(settingsRoot)) return true;
        Warn("Couldn’t save preferences. These changes apply until you quit.");
        return false;
    }

    private void RecheckSystemKey()
    {
        if (quitting || keys == null || keys.Listening || !OperatingSystem.IsMacOS() || busy || movie != null) return;
        if (prefs.Keys[BarAction.Quick] != MacQuick) return;
        var taken = NativeShell.SystemOwns(MacQuick);
        if (taken == systemConflict && (taken || !keys.Conflicts.Contains(BarAction.Quick))) return;
        keys.Apply();
        RefreshBindings();
        preferences?.RefreshShortcuts();
    }

    private void RefreshBindings()
    {
        if (keys == null) return;
        systemConflict = OperatingSystem.IsMacOS() && prefs.Keys[BarAction.Quick] == MacQuick && NativeShell.SystemOwns(MacQuick);
        SetupGuide.IsVisible = keys.Conflicts.Count > 0;
        KeyboardSettings.IsVisible = systemConflict;
        GuideTitle.Text = systemConflict ? "Use ⇧⌘3 for the quick menu" : "Shortcut unavailable";
        GuideText.Text = systemConflict
            ? "In Keyboard Shortcuts → Screenshots, turn off “Save picture of screen as a file”. Quishot will pick up ⇧⌘3 automatically."
            : "Another app or the system uses a shortcut. Choose a different one in Preferences.";
        if (OperatingSystem.IsMacOS() && prefs.Keys[BarAction.Quick] == MacQuick && keys.Conflicts.Contains(BarAction.Quick))
            conflictTimer.Start();
        else conflictTimer.Stop();
        RefreshMenu();
        UpdateOnboarding();
    }

    // macOS exposes the shortcuts sheet, but its Screenshots row has no
    // working URL anchor. Keep the final selection explicit in the guide.
    internal static bool OpenSystemKeyboard() =>
        MacAccess.Open("com.apple.Keyboard-Settings.extension?Shortcuts");

    private void OpenKeyboardSettings(object? sender, RoutedEventArgs e)
    {
        if (!OpenSystemKeyboard()) Warn("Open System Settings → Keyboard → Keyboard Shortcuts → Screenshots.");
    }

    private List<MenuEntry> MenuItems()
    {
        var entries = new List<MenuEntry>();
        void Add(BarAction action, string title, bool enabled = true) =>
            entries.Add(new((int)action, title, enabled && !busy, keys?.Hint(action) ?? ""));
        void Rule() => entries.Add(new(-1, "", false, ""));
        Add(BarAction.Panel, "Capture bar");
        Add(BarAction.Quick, "Quick menu");
        if (movie == null)
        {
            Rule();
            Add(BarAction.Region, "Capture region");
            Add(BarAction.Window, "Capture window");
            Add(BarAction.App, "Capture app");
            Add(BarAction.Screen, "Capture screen");
            Add(BarAction.Text, "Copy text");
            Add(BarAction.Edit, "Edit last screenshot", last != null);
            Add(BarAction.Pin, "Pin last screenshot", last != null);
            Add(BarAction.Record, "Record " + prefs.RecordScope.ToString().ToLowerInvariant());
            Rule();
            Add(BarAction.Brief, "Copy details for agent", saved != null);
            Add(BarAction.Export, "Export for agent", saved != null);
        }
        else
        {
            Add(BarAction.Mark, "Mark a moment");
            Add(BarAction.Stop, "Stop recording");
        }
        Rule();
        Add(BarAction.Files, "Open captures");
        Add(BarAction.Preferences, "Preferences…", movie == null);
        Rule();
        Add(BarAction.Quit, movie == null ? "Quit Quishot" : "Stop recording and quit");
        return entries;
    }

    private void RefreshMenu()
    {
        if (shell == null || quitting) return;
        hasMenu = shell.SetMenu(MenuItems(), movie != null);
        if (!hasMenu) Warn("Background menu unavailable. Closing the panel will quit Quishot.");
    }

    private void HidePanel()
    {
        if (busy || movie != null) return;
        if (hasMenu) Hide();
        else Close();
    }

    private void ShowPanel()
    {
        if (quitting || busy) return;
        NativeShell.Activate();
        if (preferences != null) { preferences.Activate(); return; }
        UpdateOnboarding();
        if (!IsVisible) Show();
        Activate();
    }

    private void OpenPreferences(object? sender, RoutedEventArgs e) => ShowPreferences();
    private void ManageShortcuts(object? sender, RoutedEventArgs e) => ShowPreferences(2);

    private void ShowPreferences(int page = 0)
    {
        if (busy || movie != null || quitting || keys == null) return;
        if (preferences != null) { preferences.Activate(); return; }
        bool restorePanel = IsVisible;
        NativeShell.Activate();
        Hide();
        var dialog = new PreferencesWindow(prefs, keys, page, () =>
        {
            SyncPanel();
            RefreshBindings();
            return Persist();
        }, RequestQuit, () => CheckUpdates(true));
        preferences = dialog;
        dialog.Closed += (_, _) =>
        {
            preferences = null;
            if (quitting) return;
            RefreshBindings();
            if (restorePanel) ShowPanel();
        };
        dialog.Show();
        dialog.Activate();
    }

    private async void RequestQuit()
    {
        if (quitting || busy) return;
        if (movie != null)
        {
            await Run(FinishMovie);
            if (Notice.IsVisible || movie != null) return;
        }
        quitting = true;
        palette?.Close();
        preferences?.Close();
        Close();
    }

    private async Task ToggleQuick()
    {
        if (palette != null) { palette.Close(); return; }
        toast?.Close();
        var anchor = NativeShell.CursorPosition();
        var screen = Screens.ScreenFromPoint(anchor) ?? Screens.Primary;
        if (screen == null) return;
        // The menu also serves recording controls and setup. Neither needs a screenshot.
        using var frozen = OperatingSystem.IsMacOS() && movie == null && MacAccess.Allowed ? new DesktopPick() : null;
        if (frozen != null)
        {
            preparingQuick = true;
            try
            {
                await Run(async () =>
                {
                    await frozen.Load(Screens.All.ToArray(), false, false);
                    frozen.ValidateScreens(Screens.All);
                });
                if (!preparingQuick || quitting || Notice.IsVisible) return;
            }
            finally { preparingQuick = false; }
        }
        var popup = new QuickPalette(movie != null, prefs.RememberRegion, region != null, saved != null,
            quickSelection, keys!, last != null);
        palette = popup;
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        popup.Closed += (_, _) =>
        {
            palette = null;
            frozen?.HideBackdrops();
            closed.TrySetResult();
        };
#if !WINDOWS
        frozen?.ShowBehindMenu(popup.Close);
#endif
        NativeShell.Activate();
        popup.Present(screen, anchor);
        await closed.Task;
        if (popup.Selected is not { } action || quitting) return;
        if (action is BarAction.Region or BarAction.Window or BarAction.App or BarAction.RecordApp or BarAction.Screen or
            BarAction.RecordRegion or BarAction.RecordWindow or BarAction.RecordScreen) quickSelection = action;
        // Window/App require an isolated window image. Recording always uses live frames.
        bool reuse = action is BarAction.Region or BarAction.Screen or BarAction.Text or BarAction.Repeat;
        if (!reuse) frozen?.Dispose();
        await Dispatch(action, anchor, reuse ? frozen : null);
    }

    private async void Dispatch(BarAction action) => await Dispatch(action, NativeShell.CursorPosition(), null);

    private async Task Dispatch(BarAction action, PixelPoint pointer, DesktopPick? frozen)
    {
        if (action == BarAction.Quick && preparingQuick) { preparingQuick = false; return; }
        if (quitting || busy) return;
        if (action == BarAction.Quit) { RequestQuit(); return; }
        if (preferences != null) { preferences.Activate(); return; }
        if (movie == null && onboardingEnabled && action is not (BarAction.Preferences or BarAction.Files or BarAction.Quit))
        {
            UpdateOnboarding();
            if (Welcome.IsVisible) { ShowPanel(); return; }
        }
        if (action == BarAction.Quick) { await ToggleQuick(); return; }
        palette?.Close();
        if (action == BarAction.Panel) { ShowPanel(); return; }
        if (action == BarAction.Files) { OpenFolder(null, new RoutedEventArgs()); return; }
        if (movie != null)
        {
            if (action == BarAction.Mark) await Run(AddMark);
            if (action is BarAction.Record or BarAction.Stop) await Run(FinishMovie);
            return;
        }
        switch (action)
        {
            case BarAction.Preferences: ShowPreferences(); return;
            case BarAction.Edit:
                if (last != null) await Run(EditLast);
                else Notify("Take a screenshot first.");
                return;
            case BarAction.Pin: PinLast(); return;
            case BarAction.Mark or BarAction.Stop: return;
            case BarAction.Brief: await Run(CopyDetails); return;
            case BarAction.Export:
                if (saved != null) await Run(ExportLast);
                else { ShowPanel(); Warn("Save a capture before exporting."); }
                return;
        }
        var target = action switch
        {
            BarAction.Window or BarAction.RecordWindow => Scope.Window,
            BarAction.Screen or BarAction.RecordScreen => Scope.Screen,
            BarAction.App or BarAction.RecordApp => Scope.App,
            BarAction.Record => prefs.RecordScope,
            _ => Scope.Region
        };
        Mode(action is BarAction.Record or BarAction.RecordRegion or BarAction.RecordWindow or BarAction.RecordApp or BarAction.RecordScreen);
        Select(target);
        await Run(() => CaptureSelection(pointer, action == BarAction.Repeat, action == BarAction.Text, frozen));
    }
}
