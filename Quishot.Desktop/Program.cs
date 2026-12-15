using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Quishot.Desktop;

internal sealed class App : Application
{
    public App() => Name = "Quishot";

    [STAThread]
    public static int Main(string[] args) =>
        AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);

    public override void Initialize()
    {
#if !WINDOWS
        var about = new NativeMenuItem("About Quishot");
        about.Click += (_, _) => NativeShell.ShowAbout();
        NativeMenu.SetMenu(this, new NativeMenu { Items = { about } });
#endif
        RequestedThemeVariant = ThemeVariant.Dark;
        Styles.Add(new FluentTheme());
        // Platform defaults have very different baselines at the same nominal size.
        Styles.Add(new Style(s => s.Is<Window>())
        {
            Setters = { new Setter(Window.FontFamilyProperty, new FontFamily("Segoe UI Variable Text, Segoe UI, Helvetica Neue")) }
        });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = Avalonia.Controls.ShutdownMode.OnMainWindowClose;
            var window = new MainWindow();
            desktop.MainWindow = window;
            if (desktop.Args is ["--check-finish" or "--check-speed" or "--check-freeze" or "--check-preview" or "--check-live" or "--check-video" or "--check-mic" or
                "--check-updates" or "--check-layout" or "--check-layout-native" or "--check-shell" or "--check-features" or "--check-effects"])
                window.RunChecks(desktop, desktop.Args[0]);
            else
            {
                window.ConnectDesktop(desktop, desktop.Args is ["--tray"]);
                window.MonitorUpdates();
            }
        }
        base.OnFrameworkInitializationCompleted();
    }
}
