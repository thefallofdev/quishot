using static Quishot.UI;

namespace Quishot;

internal sealed class Feedback : PanelWindow
{
    public Feedback(string text, Action? copy = null, Action? folder = null, Action? copyText = null, Action? edit = null, Action? pin = null, Action? play = null)
        : base(text, copyText != null ? (copy == null ? 370 : 478) : copy == null ? 372 : play == null ? 354 : 387, 62, 16)
    {
        ShowActivated = false;
        SourceInitialized += (_, _) => Native.SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, 0x11);
        bool capture = copy != null || copyText != null;
        var label = Label(text, capture ? 14 : 13, White, !capture);
        if (capture) label.LineHeight = 18;
        label.Margin = new Thickness(10, 0, 4, capture ? 3 : 0);
        label.HorizontalAlignment = HorizontalAlignment.Left;
        label.MaxWidth = copy == null ? 270 : 173;
        label.TextWrapping = TextWrapping.Wrap;
        label.MaxHeight = 40;
        var actions = Row();
        if (edit != null) actions.Children.Add(IconButton("pen", "Edit screenshot", edit));
        if (pin != null) actions.Children.Add(IconButton("pin", "Pin screenshot", pin));
        static Button PopupAction(string text, string title, Action click)
        {
            var button = Button(text, title, click);
            button.Resources["ButtonRadius"] = new CornerRadius(8);
            button.Background = Color("#414146");
            button.BorderBrush = Color("#10FFFFFF");
            button.Foreground = Color("#F4F4F7");
            button.FontWeight = FontWeights.Normal;
            button.FontSize = 14;
            TextBlock.SetLineHeight(button, 18);
            // Center the visible letters, accounting for the font's ascent.
            button.Padding = new Thickness(11, 0, 11, 3);
            button.Height = 32;
            return button;
        }
        if (copyText != null) actions.Children.Add(PopupAction("Copy text", "Copy text from this screenshot", copyText));
        if (copyText != null && copy != null) actions.Children.Add(Gap(6));
        if (copy != null)
            actions.Children.Add(PopupAction("For agent", "Copy the path and any marked moments", copy));
        if (play != null) actions.Children.Add(IconButton("play", "Play recording", play));
        if (folder != null) actions.Children.Add(IconButton("folder", "Open captures", folder));
        actions.Children.Add(IconButton("close", "Dismiss", Close));
        var icon = Icon(capture ? "tick" : "info", 19, Accent);
        DockPanel.SetDock(actions, Dock.Right);
        var content = new DockPanel { Children = { actions, icon, label } };
        content.Margin = new Thickness(14, 0, 8, 0);
        Body.Child = content;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(capture ? 4 : 5) };
        timer.Tick += (_, _) => { if (!IsMouseOver) Close(); };
        Loaded += (_, _) => timer.Start();
        Closed += (_, _) => timer.Stop();
    }
}

internal sealed class RecordingBar : PanelWindow
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(90) };
    private readonly TextBlock time = Label("00:00", 14, White, true);
    private readonly TextBlock mark = Label("Mark", 13, White, true);
    private readonly TextBlock signal = Label("Listening", 12, Muted);
    private readonly Border level = new() { Height = 4, CornerRadius = new CornerRadius(2), Background = Accent, HorizontalAlignment = HorizontalAlignment.Left };
    private DateTime marked;

    public RecordingBar(Recording recording, Settings prefs, Action add, Action stop)
        : base("Recording", prefs.Voice ? 350 : 237, 54, 16)
    {
        ShowActivated = false;
        var counter = Row(new Border { Background = Coral, Width = 9, Height = 9, CornerRadius = new CornerRadius(6) }, Gap(9), time);
        counter.Width = 77;
        var group = Row(counter);
        if (prefs.Voice)
        {
            var meter = new StackPanel
            {
                Width = 92,
                VerticalAlignment = VerticalAlignment.Center,
                Children ={signal,
                new Border { Width=86,Height=4,Background=Active,Child=level,CornerRadius=new CornerRadius(2),Margin=new Thickness(0,4,0,0),HorizontalAlignment=HorizontalAlignment.Left } }
            };
            group.Children.Add(meter);
        }
        var marker = Button(Row(Icon("mark", 15), Gap(5), mark), "Mark a frame   " + prefs.Keys[Command.Mark], add, 77);
        var finish = Button(new Border { Width = 13, Height = 13, CornerRadius = new CornerRadius(3), Background = Ink },
            "Stop recording   " + prefs.Keys[Command.Record], stop, 36, true);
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
