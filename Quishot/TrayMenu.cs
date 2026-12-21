using static Quishot.UI;

namespace Quishot;

internal enum TrayAction { Bar, Quick, Stop, Brief, Files, Settings, Quit }

// Construct on demand so the tray app doesn't keep a popup window or its
// resources alive between clicks.
internal sealed class TrayMenu : PanelWindow
{
    private readonly StackPanel list = new() { Margin = new Thickness(5) };
    public event Action<TrayAction>? Selected;

    public TrayMenu(Settings prefs, bool recording, bool hasCapture)
        : base("Quishot tray menu", 282, 212 + (recording ? 30 : 0), ThemeTokens.RadiusCompact)
    {
        SourceInitialized += (_, _) => Native.SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, 0x11);
        Body.Child = list;
        void Item(TrayAction action, string icon, string text, Command? key = null, bool enabled = true)
        {
            string shortcut = key is Command command && prefs.Keys[command].Key != Key.None
                ? prefs.Keys[command].ToString() : "";
            var hint = Label(shortcut, 11, SectionColor, tabular: true);
            hint.MaxWidth = 96;
            var title = Row(Icon(icon, 15, action == TrayAction.Stop ? Coral : ScopeIdle), Gap(9), Label(text, 12.5, Text));
            var content = Opposite(title, hint);
            content.Width = 250;
            var button = Button(content, text, () =>
            {
                Close();
                Selected?.Invoke(action);
            });
            button.Resources["ButtonRadius"] = new CornerRadius(ThemeTokens.RadiusRow);
            button.Height = 30;
            button.MinHeight = 30;
            button.IsEnabled = enabled;
            button.Opacity = enabled ? 1 : .42;
            button.ToolTip = null;
            list.Children.Add(button);
        }
        void Divide() => list.Children.Add(new Border { Height = 9, Padding = new Thickness(6, 4, 6, 4), Child = new Border { Height = 1, Background = RuleSubtle } });
        Item(TrayAction.Bar, "camera", "Capture bar");
        Item(TrayAction.Quick, "menu", "Quick menu", Command.Quick);
        if (recording) Item(TrayAction.Stop, "stop", "Stop recording", Command.Record);
        Divide();
        Item(TrayAction.Brief, "copy", "Copy details for agent", Command.Brief, hasCapture);
        Item(TrayAction.Files, "folder", "Open captures");
        Item(TrayAction.Settings, "settings", "Settings", enabled: !recording);
        Divide();
        Item(TrayAction.Quit, "power", "Quit Quishot");
        KeyboardNavigation.SetDirectionalNavigation(list, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetTabNavigation(list, KeyboardNavigationMode.Cycle);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; Close(); }
            else if (e.Key is Key.Down or Key.Up)
            {
                var items = list.Children.OfType<Button>().Where(b => b.IsEnabled).ToList();
                int index = items.FindIndex(b => b.IsKeyboardFocused);
                int next = e.Key == Key.Down ? index + 1 : index <= 0 ? items.Count - 1 : index - 1;
                items[next % items.Count].Focus();
                e.Handled = true;
            }
        };
        PreviewMouseRightButtonDown += (_, e) => { e.Handled = true; Close(); };
        Deactivated += Dismiss;
        Closing += (_, _) => Deactivated -= Dismiss;
    }

    private void Dismiss(object? sender, EventArgs args) { if (IsVisible) Close(); }

    public void ShowAt(PointI anchor)
    {
        var screen = Forms.Screen.FromPoint(anchor).WorkingArea;
        Native.Place(this, screen);
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int w = (int)Math.Ceiling(Width * scale), h = (int)Math.Ceiling(Height * scale);
        int margin = (int)Math.Round((Shadow - 8) * scale);
        int x = Math.Clamp(anchor.X - w / 2, screen.Left - margin, Math.Max(screen.Left - margin, screen.Right - w + margin));
        int y = anchor.Y - h + margin;
        if (y < screen.Top - margin) y = Math.Min(anchor.Y - margin, screen.Bottom - h + margin);
        var handle = new WindowInteropHelper(this).Handle;
        Native.SetWindowPos(handle, -1, x, Math.Min(y, screen.Bottom - h + margin), w, h, 0x10);
        Show();
        Native.SetForegroundWindow(handle);
        Activate();
        Focus();
    }
}
