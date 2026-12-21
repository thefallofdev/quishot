using System.Diagnostics;
using ScreenRecorderLib;
using static Quishot.UI;

namespace Quishot;

internal record Choice(string Title, string Icon, string? Section = null, Scope? Scope = null, bool Record = false,
    Target? Target = null, string? Subtitle = null, Command? Action = null, bool Divider = false);

internal sealed class QuickMenu : PanelWindow
{
    private readonly List<Choice> choices;
    private readonly StackPanel list = new() { Margin = new Thickness(5) };
    private readonly List<(Border Row, int Index, FrameworkElement ReturnIcon, System.Windows.Shapes.Path? IconPath, TextBlock Caption)> visible = [];
    private PointI anchor;
    private int scroll, first;
    private bool pinned = true;
    private readonly bool apps;
    private readonly string heading;
    private const int Page = 7;
    private const int AppRowHeight = 44;
    private int rowHeight = 29;
    public static readonly Choice SettingsItem = new("Settings", "settings", Divider: true);
    public int Index { get; private set; }
    public Choice? Result { get; private set; }

    public static List<Choice> Actions(bool active, bool rememberRegion = true)
    {
        if (active) return [new("Mark moment", "mark", "Recording"), new("Stop recording", "stop")];
        var choices = new List<Choice>();
        foreach (bool video in new[] { false, true })
            foreach (Scope scope in Enum.GetValues<Scope>())
                choices.Add(new Choice(scope.ToString(), scope.ToString(),
                    scope == Scope.Region ? video ? "Record" : "Screenshot" : null, scope, video));
        choices.Add(new("Capture bar", "menu", Divider: true));
        if (rememberRegion) choices.Add(new("Repeat last region", "repeat", Action: Command.Repeat));
        choices.Add(new("Export for agent", "export", Action: Command.Export));
        choices.Add(new("Copy text", "text", Action: Command.Text));
        choices.Add(new("Edit last screenshot", "pen", Action: Command.EditLast));
        choices.Add(new("Pin last screenshot", "pin", Action: Command.PinLast));
        choices.Add(SettingsItem);
        return choices;
    }

    public static List<Choice> Apps()
    {
        var items = new List<Choice>();
        foreach (var w in Recorder.GetWindows().Where(w => w.Pid != Environment.ProcessId && w.Pid.HasValue))
        {
            try
            {
                using var process = Process.GetProcessById(w.Pid!.Value);
                var entry = new Target(Scope.App, Native.Frame(w.Handle), w.Handle);
                items.Add(new Choice(process.ProcessName, "App", Target: entry, Subtitle: w.Title));
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
        return items.OrderBy(x => x.Title, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public QuickMenu(List<Choice> choices, int initial = 0, bool apps = false, string heading = "Choose an app")
        : base(apps ? "Choose an app" : "Quick capture", apps ? 332 : 214,
            (apps ? Math.Min(Page, choices.Count) * AppRowHeight + 25 : choices.Count * 29 + choices.Sum(Spacing)) + 12,
            ThemeTokens.RadiusCompact)
    {
        this.apps = apps;
        this.heading = heading;
        // A recording can be marked or stopped from here. Keep this palette
        // out of both the saved movie and the stills created by Mark.
        SourceInitialized += (_, _) => Native.SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, 0x11);
        this.choices = choices;
        Index = Math.Clamp(initial, 0, choices.Count - 1);
        Body.Child = list;
        Build();
        PreviewMouseWheel += (_, e) => { Wheel(e.Delta); e.Handled = true; };
        PreviewMouseMove += (_, e) =>
        {
            var pos = Forms.Cursor.Position;
            if (Math.Abs(pos.X - anchor.X) + Math.Abs(pos.Y - anchor.Y) < 5) return;
            pinned = false;
            Hover(e.GetPosition(list));
        };
        PreviewMouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (!pinned && !Hover(e.GetPosition(list))) { Close(); return; }
            Accept();
        };
        PreviewMouseRightButtonDown += (_, e) => { e.Handled = true; Close(); };
        PreviewKeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Key.Escape: Close(); break;
                case Key.Return: case Key.Space: Accept(); break;
                case Key.Down: Change(1); break;
                case Key.Up: Change(-1); break;
                default: return;
            }
            e.Handled = true;
        };
        // WPF can send Deactivated while Close is still unwinding the modal
        // window. Detach first so Escape and right-click cannot close twice.
        Deactivated += Dismiss;
        Closing += (_, _) => Deactivated -= Dismiss;
    }

    private void Dismiss(object? sender, EventArgs e)
    {
        if (IsVisible && Result == null) Close();
    }

    private static int Spacing(Choice choice) => (choice.Section != null ? 24 : 0) + (choice.Divider ? 9 : 0);

    public Choice? Pick()
    {
        anchor = Forms.Cursor.Position;
        var area = Forms.Screen.FromPoint(anchor).WorkingArea;
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        Native.Place(this, area);
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (!apps)
        {
            // Leave every command reachable on a short or scaled desktop.
            int box = 12 + choices.Sum(Spacing);
            int available = (int)Math.Floor(area.Height / dpi) - box - 8;
            rowHeight = Math.Clamp(available / choices.Count, 22, 29);
            if (rowHeight != 29)
            {
                Height = Shadow * 2 + box + choices.Count * rowHeight;
                Build();
            }
        }
        int w = (int)Math.Round(Width * dpi), h = (int)Math.Round(Height * dpi);
        var rowTop = apps ? 31 + (Index - first) * AppRowHeight + AppRowHeight / 2 :
            6 + choices.Take(Index + 1).Sum(Spacing) + Index * rowHeight + rowHeight / 2;
        var x = Math.Clamp(anchor.X - (int)(w * .54), area.Left - Shadow, Math.Max(area.Left, area.Right - w + Shadow));
        var y = Math.Clamp(anchor.Y - (int)((Shadow + rowTop) * dpi), area.Top - Shadow, Math.Max(area.Top, area.Bottom - h + Shadow));
        Native.SetWindowPos(hwnd, -1, x, y, w, h, 0x10);
        Loaded += (_, _) => { Activate(); Focus(); Mouse.Capture(this, CaptureMode.SubTree); };
        Closed += (_, _) => { if (IsMouseCaptureWithin) Mouse.Capture(null); };
        ShowDialog();
        return Result;
    }

    private void Build()
    {
        list.Children.Clear();
        visible.Clear();
        if (apps) list.Children.Add(Header(heading, true));
        for (int i = first; i < (apps ? Math.Min(first + Page, choices.Count) : choices.Count); i++)
        {
            var choice = choices[i];
            if (choice.Section != null) list.Children.Add(Header(choice.Section, i == 0));
            if (choice.Divider)
                list.Children.Add(new Border { Height = 9, Padding = new Thickness(6, 4, 6, 4), Child = new Border { Height = 1, Background = RuleSubtle } });
            var caption = Label(choice.Title, 12.5, Text, apps);
            caption.MaxWidth = 256;
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { caption } };
            if (choice.Subtitle != null)
            {
                var sub = Label(choice.Subtitle, 11.5, Muted);
                sub.MaxWidth = 256;
                text.Children.Add(sub);
            }
            var icon = Icon(choice.Icon, 15, choice.Icon == "stop" ? Coral : ScopeIdle);
            var iconPath = choice.Icon != "stop" && icon is Viewbox vb && vb.Child is Canvas canvas && canvas.Children[0] is System.Windows.Shapes.Path p ? p : null;
            var returnIcon = Icon("return", 14, Accent);
            var row = new Border
            {
                Height = apps ? AppRowHeight : rowHeight,
                CornerRadius = new CornerRadius(ThemeTokens.RadiusRow),
                Padding = new Thickness(9, 0, 9, 0),
                Child = Opposite(Row(icon, Gap(9), text), returnIcon)
            };
            System.Windows.Automation.AutomationProperties.SetName(row, choice.Title);
            list.Children.Add(row);
            visible.Add((row, i, returnIcon, iconPath, caption));
        }
        Paint();
    }

    private static Grid Header(string title, bool escape)
    {
        var label = Label(title, 11, SectionColor, tabular: true);
        label.FontWeight = FontWeights.Medium;
        var header = Opposite(label, Label(escape ? "Esc" : "", 11, SectionColor));
        header.Height = 24;
        header.Margin = new Thickness(9, 0, 9, 0);
        return header;
    }

    private void Paint()
    {
        foreach (var (row, i, returnIcon, iconPath, caption) in visible)
        {
            bool current = i == Index;
            row.Background = current ? MenuSelected : Brushes.Transparent;
            returnIcon.Opacity = current ? 1 : 0;
            if (iconPath != null) iconPath.Stroke = current ? White : ScopeIdle;
            caption.Foreground = current ? White : Text;
        }
        if (apps) ((TextBlock)((Grid)list.Children[0]).Children[0]).Text = $"{heading}     {Index + 1} / {choices.Count}";
    }

    private bool Hover(Point point)
    {
        foreach (var (row, index, _, _, _) in visible)
        {
            var pos = list.TranslatePoint(point, row);
            if (pos.X < 0 || pos.X >= row.ActualWidth || pos.Y < 0 || pos.Y >= row.ActualHeight) continue;
            if (Index != index) { Index = index; Paint(); }
            return true;
        }
        return false;
    }

    internal void Wheel(int delta)
    {
        scroll += delta;
        while (Math.Abs(scroll) >= 120)
        {
            int direction = Math.Sign(scroll);
            Change(-direction);
            scroll -= direction * 120;
        }
    }

    private void Change(int change)
    {
        pinned = true;
        anchor = Forms.Cursor.Position;
        Index = (Index + choices.Count + change) % choices.Count;
        if (apps && (Index < first || Index >= first + Page))
        {
            first = Index < first ? Index : Index - Page + 1;
            Build();
        }
        else Paint();
    }

    private void Accept()
    {
        Result = choices[Index];
        DialogResult = true;
    }
}
