using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Quishot.Desktop;

internal static class MacAccess
{
    [DllImport("libQuishotCapture.dylib", EntryPoint = "quishot_screen_access")]
    private static extern int Screen(int request);
    [DllImport("libQuishotCapture.dylib", EntryPoint = "quishot_audio_status")]
    private static extern int Audio();

    internal static bool Allowed => !OperatingSystem.IsMacOS() || Screen(0) == 1;
    internal static bool Request() => OperatingSystem.IsMacOS() && Screen(1) == 1;
    internal static string Microphone => Audio() switch
    {
        1 => "Allowed", 0 => "Not requested", _ => "Off"
    };

    internal static bool Open(string path)
    {
        if (!OperatingSystem.IsMacOS()) return false;
        try
        {
            using var process = Process.Start(new ProcessStartInfo("/usr/bin/open")
            {
                UseShellExecute = false, ArgumentList = { "x-apple.systempreferences:" + path }
            });
            return process != null;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    internal static bool Privacy(string pane) => Open("com.apple.preference.security?Privacy_" + pane);
}

internal sealed partial class MainWindow
{
    private readonly DispatcherTimer accessTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private bool onboardingEnabled, requestedAccess;
    private enum Stage { Screen, Shortcut, Ready }

    private void InitializeOnboarding()
    {
        if (!OperatingSystem.IsMacOS()) return;
        onboardingEnabled = true;
        accessTimer.Tick += (_, _) => UpdateOnboarding();
        Activated += (_, _) => UpdateOnboarding();
        Closed += (_, _) => accessTimer.Stop();
        UpdateOnboarding();
    }

    private void UpdateOnboarding()
    {
        if (!onboardingEnabled || quitting || movie != null || busy || preferences != null) return;
        var allowed = MacAccess.Allowed;
        if (allowed && prefs.SetupComplete)
        {
            FinishGuide();
            return;
        }
        if (allowed) accessTimer.Stop();
        else if (!accessTimer.IsEnabled) accessTimer.Start();
        var shortcut = prefs.Keys[BarAction.Quick];
        var blocked = keys!.Conflicts.Contains(BarAction.Quick);
        var step = !allowed ? Stage.Screen : blocked ? Stage.Shortcut : Stage.Ready;
        DrawGuide(step, shortcut.IsOff ? "Quick menu shortcut off" : $"Quick menu    {shortcut}");
    }

    private void DrawGuide(Stage step, string shortcut)
    {
        Setup.IsVisible = false;
        Welcome.IsVisible = true;
        ScreenStep.IsVisible = step == Stage.Screen;
        KeyStep.IsVisible = step == Stage.Shortcut;
        ReadyStep.IsVisible = step == Stage.Ready;
        WelcomeTitle.Text = step switch
        {
            Stage.Screen => "Allow screen capture",
            Stage.Shortcut => "Set up the quick menu",
            _ => "You’re ready to capture"
        };
        ProgressText.Text = $"{(int)step + 1} of 3";
        WelcomeText.Text = step switch
        {
            Stage.Screen when requestedAccess => "Turn on Quishot in Screen & System Audio Recording. If macOS asks, quit and reopen Quishot.",
            Stage.Screen => "macOS uses Screen & System Audio Recording for screenshots and video. Quishot needs this access to capture your screen. Microphone access is separate.",
            Stage.Shortcut when systemConflict => "Select Screenshots in the left column. Uncheck only “Save picture of screen as a file”, then click Done. Quishot will pick up ⇧⌘3 automatically.",
            Stage.Shortcut => "Another app uses your quick menu shortcut. Choose another combination or continue without one.",
            _ => "Adjust your settings in Preferences or open the capture bar to get started."
        };
        OpenKeys.IsVisible = systemConflict;
        AllowScreen.Content = requestedAccess ? "Open System Settings" : "Continue";
        RestartPreview.IsVisible = requestedAccess;
        ReadyShortcut.Text = shortcut;
        if (step == Stage.Ready) LoginToggle.IsChecked = NativeShell.Login() == 1;
    }

    private void DismissSetup(object? sender, RoutedEventArgs e) => HidePanel();

    private void FinishGuide()
    {
        accessTimer.Stop();
        Welcome.IsVisible = false;
        Setup.IsVisible = true;
    }

    private void AllowAccess(object? sender, RoutedEventArgs e)
    {
        if (!requestedAccess)
        {
            requestedAccess = true;
            MacAccess.Request();
        }
        else if (!MacAccess.Privacy("ScreenCapture"))
            Warn("Open System Settings → Privacy & Security → Screen & System Audio Recording.");
        UpdateOnboarding();
    }

    private void RestartApp(object? sender, RoutedEventArgs e)
    {
        if (busy || movie != null || !OperatingSystem.IsMacOS()) return;
        var bundle = Directory.GetParent(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar))?.Parent;
        if (bundle?.Extension == ".app")
        {
            try
            {
                using var process = Process.Start(new ProcessStartInfo("/usr/bin/open")
                {
                    UseShellExecute = false, ArgumentList = { "-n", bundle.FullName }
                });
                if (process != null) { RequestQuit(); return; }
            }
            catch (System.ComponentModel.Win32Exception) { }
        }
        Warn("Quit Quishot from the menu bar, then reopen it from Applications.");
    }

    private void SkipKey(object? sender, RoutedEventArgs e)
    {
        if (keys?.Assign(BarAction.Quick, default) != null) return;
        Persist();
        RefreshBindings();
    }

    private void LoginClicked(object? sender, RoutedEventArgs e)
    {
        var state = NativeShell.Login(LoginToggle.IsChecked == true ? 1 : 0);
        LoginToggle.IsChecked = state == 1;
        if (state == 2) Warn("Allow Quishot in System Settings → Login Items.");
        if (state < 0) Warn("Couldn’t change the login item. Check System Settings.");
    }

    private void CompleteSetup(object? sender, RoutedEventArgs e)
    {
        if (!MacAccess.Allowed) { UpdateOnboarding(); return; }
        prefs.SetupComplete = true;
        Persist();
        FinishGuide();
        if (sender == SetupPreferences)
        {
            HidePanel();
            ShowPreferences();
        }
    }
}
