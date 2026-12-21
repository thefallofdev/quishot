using static Quishot.UI;

namespace Quishot;

internal sealed class Feedback : PanelWindow
{
    public Feedback(string text, Action? copy = null, Action? folder = null, Action? copyText = null, Action? edit = null, Action? pin = null, Action? play = null)
        : base(text, copyText != null ? (copy == null ? 368 : 472) : copy == null ? 364 : play == null ? 348 : 380, 56, ThemeTokens.RadiusCompact)
    {
        ShowActivated = false;
        SourceInitialized += (_, _) => Native.SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, 0x11);
        bool capture = copy != null || copyText != null;
        var label = Label(text, 13, White, !capture);
        label.FontWeight = capture ? FontWeights.Medium : FontWeights.SemiBold;
        label.Margin = new Thickness(9, 0, 6, 0);
        label.HorizontalAlignment = HorizontalAlignment.Left;
        label.MaxWidth = copy == null ? 268 : 170;
        label.TextWrapping = TextWrapping.Wrap;
        label.MaxHeight = 38;
        var actions = Row();
        if (edit != null) actions.Children.Add(IconButton("pen", "Edit screenshot", edit));
        if (pin != null) actions.Children.Add(IconButton("pin", "Pin screenshot", pin));
        static Button PopupAction(string text, string title, Action click)
        {
            var button = Button(text, title, click);
            button.Resources["ButtonRadius"] = new CornerRadius(ThemeTokens.RadiusRow);
            button.Background = Bg;
            button.BorderBrush = GhostBorder;
            button.Foreground = Text;
            button.FontWeight = FontWeights.Medium;
            button.FontSize = 12.5;
            button.Padding = new Thickness(10, 0, 10, 0);
            button.MinHeight = 28;
            button.Height = 28;
            return button;
        }
        if (copyText != null) actions.Children.Add(PopupAction("Copy text", "Copy text from this screenshot", copyText));
        if (copyText != null && copy != null) actions.Children.Add(Gap(6));
        if (copy != null)
            actions.Children.Add(PopupAction("For agent", "Copy the path and any marked moments", copy));
        if (play != null) actions.Children.Add(IconButton("play", "Play recording", play));
        if (folder != null) actions.Children.Add(IconButton("folder", "Open captures", folder));
        actions.Children.Add(IconButton("close", "Dismiss", Close));
        var icon = Icon(capture ? "tick" : "info", 17, capture ? Green : Accent);
        DockPanel.SetDock(actions, Dock.Right);
        var content = new DockPanel { Children = { actions, icon, label } };
        content.Margin = new Thickness(13, 0, 8, 0);
        Body.Child = content;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(capture ? 4 : 5) };
        timer.Tick += (_, _) => { if (!IsMouseOver) Close(); };
        Loaded += (_, _) => { GlideIn(); timer.Start(); };
        Closed += (_, _) => timer.Stop();
    }
}

internal sealed class RecordingBar : PanelWindow
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(90) };
    private readonly TextBlock time = Label("00:00", 13.5, White, bold: true, tabular: true);
    private readonly TextBlock mark = Label("Mark", 12.5, Text, bold: false, tabular: true);
    private readonly TextBlock signal = Label("Listening", 11.5, Muted);
    private readonly Border level = new() { Height = 4, CornerRadius = new CornerRadius(2), Background = Accent, HorizontalAlignment = HorizontalAlignment.Left };
    private DateTime marked;

    public RecordingBar(Recording recording, Settings prefs, Action add, Action stop)
        : base("Recording", prefs.Voice ? 350 : 237, 54, ThemeTokens.RadiusCompact)
    {
        ShowActivated = false;
        mark.FontWeight = FontWeights.Medium;
        var counter = Row(new Border { Background = Coral, Width = 8, Height = 8, CornerRadius = new CornerRadius(4) }, Gap(8), time);
        counter.Width = 75;
        var group = Row(counter);
        if (prefs.Voice)
        {
            var meter = new StackPanel
            {
                Width = 92,
                VerticalAlignment = VerticalAlignment.Center,
                Children ={signal,
                new Border { Width=86,Height=4,Background=MeterTrack,Child=level,CornerRadius=new CornerRadius(2),Margin=new Thickness(0,4,0,0),HorizontalAlignment=HorizontalAlignment.Left } }
            };
            group.Children.Add(meter);
        }
        var marker = Button(Row(Icon("mark", 14, IconColor), Gap(5), mark), "Mark a frame   " + prefs.Keys[Command.Mark], add, 77);
        marker.Background = SelectedTile;
        marker.BorderBrush = Hairline;
        marker.Height = 34;
        var finish = Button(new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(2.5), Background = Ink },
            "Stop recording   " + prefs.Keys[Command.Record], stop, 34, true);
        finish.Height = 34;
        finish.Padding = new Thickness(2);
        group.Children.Add(Gap(7));
        group.Children.Add(marker);
        group.Children.Add(Gap(9));
        group.Children.Add(finish);
        group.HorizontalAlignment = HorizontalAlignment.Center;
        Body.Child = group;
        SourceInitialized += (_, _) => Native.SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, 0x11);
        var lastAudio = DateTime.UtcNow;
        timer.Tick += (_, _) =>
        {
            var t = recording.Elapsed;
            time.Text = $"{(int)t.TotalMinutes:00}:{t.Seconds:00}";
            if ((DateTime.UtcNow - marked).TotalMilliseconds > 1400) mark.Text = "Mark";
            if (!prefs.Voice) return;
            var peak = recording.Peak;
            level.Width = Math.Clamp(Math.Sqrt(Math.Max(0, peak)) * 115, 0, 86);
            if (peak > 0) lastAudio = DateTime.UtcNow;
            var silent = (DateTime.UtcNow - lastAudio).TotalSeconds > 3;
            signal.Foreground = silent ? Coral : Muted;
            signal.Text = silent ? "No mic signal" : "Mic on";
        };
        Loaded += (_, _) => timer.Start();
        Closed += (_, _) => timer.Stop();
        Closing += (_, e) => { if (!recording.Finished.IsCompleted) { e.Cancel = true; stop(); } };
    }

    public void Marked(int number)
    {
        mark.Text = $"#{number}";
        marked = DateTime.UtcNow;
    }
}
