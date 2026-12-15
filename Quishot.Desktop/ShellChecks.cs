using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using static Quishot.Desktop.KeyBinding;

namespace Quishot.Desktop;

internal sealed partial class MainWindow
{
    private async Task WaitForPalette()
    {
        for (int i = 0; i < 500 && palette?.IsVisible != true; i++) await Task.Delay(10);
        if (palette?.IsVisible != true) throw new IOException("Quick menu did not open. " + Notice.Text);
    }

    private async Task CheckShell(string output, Action<bool, string> check)
    {
        settingsRoot = Path.Combine(output, "settings");
        async Task Proof(Window window, string name)
        {
            await Task.Delay(360);
            var size = PixelSize.FromSize(window.Bounds.Size, 2);
            using var image = new RenderTargetBitmap(size, new Vector(192, 192));
            image.Render(window);
            image.Save(Path.Combine(output, name + ".png"), PngBitmapEncoderOptions.Default);
            foreach (var label in window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible))
            {
                var pos = label.TranslatePoint(default, window)!.Value;
                if (pos.X < -1 || pos.Y < -1 || pos.X + label.Bounds.Width > window.Bounds.Width + 1 ||
                    pos.Y + label.Bounds.Height > window.Bounds.Height + 1)
                    throw new InvalidOperationException($"Label outside {name} at {pos}, size {label.Bounds.Size}");
            }
        }

        StartSession();
        await Proof(this, "guide");
        check(hasMenu && shell != null, "Installed the native status menu");
        check(OperatingSystem.IsMacOS() ? prefs.Keys[BarAction.Quick] == MacQuick &&
              keys!.Conflicts.Contains(BarAction.Quick) == NativeShell.SystemOwns(MacQuick) &&
              SetupGuide.IsVisible == NativeShell.SystemOwns(MacQuick) && KeyboardSettings.IsVisible == SetupGuide.IsVisible :
              prefs.Keys.Values.All(k => k.IsOff), "Platform defaults and system conflict detection");
        if (OperatingSystem.IsMacOS())
        {
            var conflict = systemConflict;
            systemConflict = true;
            DrawGuide(Stage.Screen, "");
            await Proof(this, "setup-screen");
            requestedAccess = true;
            DrawGuide(Stage.Screen, "");
            await Proof(this, "setup-access");
            requestedAccess = false;
            DrawGuide(Stage.Shortcut, "");
            await Proof(this, "setup-key");
            DrawGuide(Stage.Ready, $"Quick menu    {MacQuick}");
            await Proof(this, "setup-ready");
            if (MacAccess.Allowed)
            {
                SetupPreferences.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                await Task.Delay(250);
                check(preferences?.IsVisible == true && !IsVisible && PreviewPreferences.Load(settingsRoot, out _).SetupComplete,
                    "Setup opens Preferences and remembers completion");
                preferences!.Close();
                await Task.Delay(200);
                check(!IsVisible && !busy, "Closing setup preferences leaves the panel hidden");
                ShowPanel();
            }
            FinishGuide();
            systemConflict = conflict;
        }
        check(!shell!.InvokeMenu(BarAction.Brief), "Unsaved capture details are disabled");
        HidePanel();
        check(shell.InvokeMenu(BarAction.Preferences), "Menu preferences with panel hidden");
        await Task.Delay(350);
        var hiddenDialog = preferences ?? throw new IOException("Missing preferences");
        hiddenDialog.AutomaticUpdates.IsChecked = false;
        int requests = 0;
        var feed = System.Text.Json.JsonSerializer.Serialize(new[] {
            new { tag_name = "v0.7.0-preview.2", draft = false, prerelease = true,
                assets = new[] { new { name = Package, size = 1, state = "uploaded" } } }
        });
        updates = new ReleaseCheck(settingsRoot, Package, "0.7.0-preview.1", () => { requests++; return Task.FromResult(feed); });
        await CheckUpdates(false);
        check(requests == 0 && !PreviewPreferences.Load(settingsRoot, out _).AutomaticUpdates,
            "Turning off automatic checks persists and prevents requests");
        hiddenDialog.UpdateButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        for (int i = 0; i < 100 && !hiddenDialog.UpdateButton.IsEnabled; i++) await Task.Delay(30);
        check(requests == 1 && hiddenDialog.IsVisible && !IsVisible &&
            hiddenDialog.UpdateButton.Content?.ToString()?.StartsWith("View update", StringComparison.Ordinal) == true,
            "Manual check works with polling off and shows its result in Preferences");
        await Proof(hiddenDialog, "manual-update");
        hiddenDialog.AutomaticUpdates.IsChecked = true;
        hiddenDialog.Close();
        ShowUpdate(null, null);
        await Task.Delay(350);
        check(!IsVisible && preferences == null, "Closing menu preferences keeps the capture bar hidden");
        if (OperatingSystem.IsMacOS() && !NativeShell.SystemOwns(MacQuick))
        {
            // Exercise a real exclusive registration conflict without touching
            // any system preferences or sending key presses to other apps.
            keys!.Suspend();
            const int temporaryOwner = 180;
            check(shell.Register(temporaryOwner, MacQuick), "Temporarily reserve the free Mac default");
            try
            {
                keys.Apply();
                RefreshBindings();
                check(keys.Registration(BarAction.Quick) == 0 && SetupGuide.IsVisible &&
                    !KeyboardSettings.IsVisible, "Detect another owner without blaming the system screenshot setting");
            }
            finally { shell.Unregister(temporaryOwner); }
            for (int wait = 0; wait < 60 && keys.Registration(BarAction.Quick) == 0; wait++) await Task.Delay(100);
            var activeDefault = keys.Registration(BarAction.Quick);
            check(activeDefault != 0 && !SetupGuide.IsVisible && !IsVisible,
                "Automatic retry acquired Shift+Command+3 with capture bar hidden");
            check(shell.InvokeKey(activeDefault), "Delivered native press and release to the Shift+Command+3 registration");
            await WaitForPalette();
            check(palette?.IsVisible == true && !IsVisible, "Mac default opens the quick menu in the background");
            await Proof(palette!, "default-quick");
            palette!.Close();
        }
        check(!IsVisible && shell.InvokeMenu(BarAction.Panel), "Invoke capture bar from native menu while hidden");
        await Task.Delay(300);
        check(IsVisible, "Capture bar reopened");
        if (OperatingSystem.IsMacOS() && keys!.Registration(BarAction.Quick) != 0)
        {
            await Task.Delay(700);
            check(shell.InvokeKey(keys.Registration(BarAction.Quick)), "Mac default with capture bar open");
            await WaitForPalette();
            await Task.Delay(250);
            check(palette?.IsVisible == true, "Quick menu stayed open with the capture bar present");
            palette!.Close();
        }
        check(shell.InvokeMenu(BarAction.Preferences), "Invoke preferences from native menu");
        await Task.Delay(400);
        var dialog = preferences ?? throw new InvalidOperationException("Preferences did not open");
        check(dialog.VersionLabel.Text == "v" + ReleaseCheck.AppVersion(typeof(App).Assembly),
            "Preferences shows the installed version without the commit hash");
        updates = new ReleaseCheck(settingsRoot, Package, "0.7.0", () => Task.FromResult("[]"));
        dialog.UpdateButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        for (int i = 0; i < 100 && dialog.UpdateButton.Content?.ToString() != new ReleaseResult(null).Message; i++)
            await Task.Delay(20);
        check(dialog.IsVisible && dialog.UpdateButton.Content?.ToString() == "You’re up to date",
            "Manual check confirms the current version inside Preferences");
        await Proof(dialog, "general");
        check(prefs.Quality == RecordingQuality.Standard, "Standard recording quality by default");
        foreach (var level in Enum.GetValues<RecordingQuality>())
        {
            var option = dialog.Qualities.Children.OfType<Button>().Single(b => Equals(b.Tag, level));
            option.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            check(option.Classes.Contains("selected") && PreviewPreferences.Load(settingsRoot, out _).Quality == level &&
                dialog.QualityHint.Text == level.Hint(), $"Selected and saved {level} quality");
        }
        await Proof(dialog, "quality");
        dialog.Target.SelectedItem = Scope.Window;
        await Proof(dialog, "window-target");
        if (OperatingSystem.IsMacOS())
        {
            dialog.SelectTab(3);
            await Proof(dialog, "permissions");
        }
        dialog.SelectTab(1);
        await Proof(dialog, "capture");
        dialog.SelectTab(2);
        await Proof(dialog, "shortcuts");
        var combo = new KeyBinding(KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Shift, Key.F9);
        dialog.Listen(BarAction.Quick);
        dialog.Assign(combo);
        check(keys!.Registration(BarAction.Quick) != 0 && !keys.Listening && !SetupGuide.IsVisible, "Registered an isolated test shortcut");
        if (OperatingSystem.IsMacOS() && NativeShell.SystemOwns(MacQuick))
        {
            dialog.Listen(BarAction.Quick);
            dialog.Assign(MacQuick);
            check(keys.Listening && prefs.Keys[BarAction.Quick] == combo, "A system shortcut cannot replace a working binding");
            dialog.Assign(default);
            dialog.Listen(BarAction.Quick);
            dialog.Assign(MacQuick);
            check(SetupGuide.IsVisible && !keys.Listening && keys.Registration(BarAction.Quick) == 0,
                "Reinstating the default shows the guide without claiming Apple's shortcut");
            dialog.Listen(BarAction.Quick);
            dialog.Assign(combo);
        }
        dialog.Listen(BarAction.Window);
        dialog.Assign(combo);
        check(keys.Listening && prefs.Keys[BarAction.Window].IsOff, "Rejected a duplicate");
        dialog.Assign(new KeyBinding(KeyModifiers.None, Key.A));
        check(keys.Listening, "Rejected an unmodified typing key");
        dialog.Assign(default);
        check(!keys.Listening, "Disabled binding");
        dialog.SelectTab(1);
        dialog.SaveImages.IsChecked = false;
        dialog.Privacy.IsChecked = true;
        dialog.Highlight.IsChecked = false;
        dialog.SelectTab(0);
        dialog.Target.SelectedItem = Scope.App;
        dialog.Demo.IsChecked = dialog.Smooth.IsChecked = true;
        dialog.Close();
        await Task.Delay(300);
        check(IsVisible, "Return to an already visible capture bar");
        check(PrivateLabel.IsVisible && !EditAfter.IsVisible, "Privacy displaces immediate editing on the capture bar");
        IncludeVideo.IsChecked = false;
        var loaded = PreviewPreferences.Load(settingsRoot, out var damaged);
        check(!damaged && loaded.Keys[BarAction.Quick] == combo && !loaded.SaveImages && !loaded.IncludeVideo &&
            loaded.Demo && loaded.Smooth && !loaded.Microphone && loaded.Privacy && !loaded.Highlight && loaded.RecordScope == Scope.App &&
            loaded.Quality == RecordingQuality.Maximum,
            "Saved shortcuts, privacy, app, clipboard-only and export preferences");
        HidePanel();
        var token = keys.Registration(BarAction.Quick);
        check(shell.InvokeKey(token), "Dispatched OS hotkey event with panel hidden");
        await WaitForPalette();
        var popup = palette ?? throw new InvalidOperationException("Quick menu did not open");
        await Proof(popup, "quick");
        var area = popup.Screens.ScreenFromWindow(popup)!.WorkingArea;
        var size = PixelSize.FromSize(popup.Bounds.Size, OperatingSystem.IsMacOS() ? 1 : popup.RenderScaling);
        check(popup.Position.X >= area.X - 1 && popup.Position.Y >= area.Y - 1 &&
            popup.Position.X + size.Width <= area.Right + 1 && popup.Position.Y + size.Height <= area.Bottom + 1,
            "Quick menu fits the display work area");
        popup.Close();
        check(palette == null && !IsVisible, "Quick dismissal leaves the panel hidden");
        check(shell.InvokeKey(token), "Reopened quick menu from the same registration");
        await WaitForPalette();
        popup = palette ?? throw new InvalidOperationException("Quick menu did not reopen");
        popup.Step(-1);
        popup.Step(-1);
        popup.Step(-1);
        popup.AcceptCurrent();
        await Task.Delay(320);
        check(popup.Selected == BarAction.Panel && IsVisible, "Navigate past disabled rows and open the capture bar");
        foreach (var visible in new[] { true, false })
        {
            if (!visible) HidePanel();
            check(IsVisible == visible && shell.InvokeKey(token), $"Open quick menu with bar visible={visible}");
            await WaitForPalette();
            palette!.Step(-1);
            palette.AcceptCurrent();
            for (int i = 0; i < 100 && preferences == null; i++) await Task.Delay(20);
            check(preferences?.IsVisible == true && !IsVisible, "Quick menu opens Preferences without the bar");
            preferences!.Close();
            await Task.Delay(150);
            check(IsVisible == visible, $"Closing quick menu Preferences restores bar visible={visible}");
        }
        keys.Suspend();
        keys.Receive(token);
        await Task.Delay(100);
        check(palette == null, "Ignored a stale key after unregistration");
        keys.Apply();
        check(keys.Registration(BarAction.Quick) != 0, "Reacquired shortcut");
        File.WriteAllText(Path.Combine(settingsRoot, "preferences.json"), "{");
        loaded = PreviewPreferences.Load(settingsRoot, out damaged);
        check(damaged && loaded.Privacy && !loaded.SaveImages && !loaded.Microphone && loaded.Keys.Values.All(k => k.IsOff),
            "Bad preferences keep saving, narration and shortcuts off");
        quitting = true;
    }
}
