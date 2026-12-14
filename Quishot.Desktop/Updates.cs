using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Quishot.Desktop;

internal sealed partial class MainWindow
{
    private static string Package => OperatingSystem.IsMacOS()
        ? "Quishot-macOS-arm64.zip" : "Quishot-Preview-win-x64.zip";
    private ReleaseCheck updates = ReleaseCheck.ForApp(typeof(App).Assembly,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QuishotPreview"), Package);
    private ReleaseResult? available;
    private int messageId;

    internal void MonitorUpdates()
    {
        var poll = new DispatcherTimer { Interval = TimeSpan.FromMinutes(15) };
        poll.Tick += async (_, _) => await CheckUpdates(false);
        Opened += async (_, _) =>
        {
            if (poll.IsEnabled) return;
            poll.Start();
            await CheckUpdates(false);
        };
        Closed += (_, _) => poll.Stop();
    }

    private async Task<ReleaseResult> CheckUpdates(bool manual)
    {
        if (busy || movie != null || (!manual && !prefs.AutomaticUpdates)) return new(null);
        int id = ++messageId;
        var result = await updates.Check(manual);
        if (id == messageId && (manual || prefs.AutomaticUpdates))
        {
            available = result.Tag != null ? result with { Failed = false } : null;
            ShowUpdate(available?.Message, available);
        }
        return result;
    }

    private void ShowUpdate(string? text, ReleaseResult? release)
    {
        UpdateMessage.Text = text;
        ViewRelease.IsVisible = release != null;
        UpdateRow.IsVisible = text != null;
    }

    private void OpenRelease(object? sender, RoutedEventArgs e)
    {
        if (available?.OpenPage() != true) Warn("Couldn’t open GitHub. Check your default browser.");
    }
}
