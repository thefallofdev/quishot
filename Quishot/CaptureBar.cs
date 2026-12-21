using static Quishot.UI;

namespace Quishot;

internal sealed class CaptureBar : PanelWindow
{
    private readonly Settings prefs;
    private readonly Button shot, movie, action, brief;
    private readonly Button[] choices = new Button[4];
    private readonly Switch edit, mic, backdrop, smoothing;
    private readonly StackPanel review = Row(Icon("hide", 16, Amber), Gap(8), Label("Privacy mode", 13, Amber, true));
    private readonly StackPanel demoOptions;
    private readonly Button update;
    private ReleaseResult? release;
    private bool recording;
    private Scope photoScope;
    private Scope Current => recording ? prefs.RecordScope : photoScope;
    public event Action<Scope, bool>? Requested;
    public event Action? OpenSettings, OpenFolder, CopyBrief;

    public CaptureBar(Settings prefs) : base("Quishot", 414, 220, ThemeTokens.RadiusPanel, taskbar: true)
    {
        this.prefs = prefs;
        shot = Button(Row(Icon("camera", 15), Gap(7), "Screenshot".AsLabel()), "Screenshot", () => Mode(false), 116);
        movie = Button(Row(Icon("video", 15), Gap(7), "Record".AsLabel()), "Record", () => Mode(true), 92);
        var tabs = Surface(Row(shot, movie), ThemeTokens.RadiusSegment);
        brief = IconButton("copy", "Copy last capture details for an agent", () => CopyBrief?.Invoke());
        var utilities = Row(brief, IconButton("folder", "Open captures", () => OpenFolder?.Invoke()),
            IconButton("settings", "Settings and shortcuts", () => OpenSettings?.Invoke()),
            Gap(6), new Border { Width = 1, Height = 15, Background = Hairline }, Gap(6), IconButton("close", "Hide to tray   Esc", Hide));
        var top = Opposite(tabs, utilities);
        var scopes = Row();
        foreach (Scope scope in Enum.GetValues<Scope>())
        {
            var picture = new ScopeDrawing(scope);
            var label = new TextBlock { Text = scope.ToString(), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 5, 0, 0) };
            var items = new StackPanel { Children = { picture, label } };
            var choice = Button(items, scope.ToString(), () => Select(scope), 90);
            choice.Height = 78;
            choice.Resources["ButtonRadius"] = new CornerRadius(ThemeTokens.RadiusTile);
            if (scope != Scope.Region) scopes.Children.Add(Gap(8));
            scopes.Children.Add(choice);
            choices[(int)scope] = choice;
        }
        scopes.Margin = new Thickness(0, 13, 0, 13);
        edit = new Switch("Edit after capture", prefs.Edit, value => { prefs.Edit = value; prefs.Save(); });
        mic = new Switch("Microphone", prefs.Voice, value => { prefs.Voice = value; prefs.Save(); });
        edit.ToolTip = "Copy immediately, then open the editor";
        mic.ToolTip = "Use the microphone selected in Settings";
        backdrop = new Switch("Demo background", prefs.DemoBackground, value => { prefs.DemoBackground = value; prefs.Save(); });
        ToolTipService.SetShowOnDisabled(backdrop, true);
        smoothing = new Switch("Smooth pointer", prefs.SmoothPointer, value => { prefs.SmoothPointer = value; prefs.Save(); });
        smoothing.ToolTip = "Ease recorded movement and soften jitter, including clicks and drags";
        demoOptions = Row(backdrop, Gap(12), smoothing);
        demoOptions.Margin = new Thickness(-4, 8, 0, 0);
        review.ToolTip = "Review before copying or saving. Change this in Capture settings.";
        review.Margin = new Thickness(6, 0, 0, 0);
        var switches = new Grid { Children = { edit, mic, review }, Margin = new Thickness(-4, 0, 0, 0) };
        action = Button("Capture", "Capture", () => Requested?.Invoke(Current, recording), 123, true);
        action.IsDefault = true;
        var bottom = Opposite(switches, action);
        update = Button("", "View release on GitHub", null);
        update.Click += (_, _) =>
        {
            if (release?.OpenPage() != true) update.Content = "Couldn’t open GitHub";
        };
        update.Visibility = Visibility.Collapsed;
        update.Foreground = Accent;
        update.Height = 32;
        update.Margin = new Thickness(0, 5, 0, 0);
        Body.Child = new StackPanel
        {
            Margin = new Thickness(14),
            Children ={top,scopes,Rule(),demoOptions,
            new Border { Padding=new Thickness(0,10,0,0),Child=bottom },update }
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Hide(); e.Handled = true; }
            if (e.Key is Key.Left or Key.Right)
            {
                Select((Scope)(((int)Current + (e.Key == Key.Right ? 1 : 3)) % 4));
                e.Handled = true;
            }
            if (e.Key == Key.Enter && Keyboard.FocusedElement is not System.Windows.Controls.Button)
            {
                e.Handled = true;
                Requested?.Invoke(Current, recording);
            }
        };
        Closing += (_, e) => { if (!Quitting) { e.Cancel = true; Hide(); } };
        Mode(false);
        CanCopy = false;
    }

    public bool Quitting { get; set; }
    public bool CanCopy { set => brief.IsEnabled = value; }
    public void Refresh()
    {
        edit.Sync(prefs.Edit);
        mic.Sync(prefs.Voice);
        backdrop.Sync(prefs.DemoBackground);
        smoothing.Sync(prefs.SmoothPointer);
        edit.Visibility = recording || prefs.Privacy ? Visibility.Collapsed : Visibility.Visible;
        review.Visibility = recording || !prefs.Privacy ? Visibility.Collapsed : Visibility.Visible;
        for (int i = 0; i < 4; i++)
        {
            var choice = choices[i];
            bool selected = i == (int)Current;
            choice.Foreground = selected ? White : Muted;
            choice.Background = selected ? SelectedTile : Brushes.Transparent;
            choice.BorderBrush = selected ? SelectedTileBorder : Brushes.Transparent;
            var drawing = (ScopeDrawing)((StackPanel)choice.Content).Children[0];
            drawing.Selected = selected;
            drawing.InvalidateVisual();
            choice.ToolTip = (Scope)i == Scope.App ? (prefs.HighlightWindows ? "Click a window or press Tab for the app list" : "Choose from the app list") :
                recording ? $"Record {(Scope)i}" : $"{(Scope)i}   {prefs.Keys[Enum.Parse<Command>(((Scope)i).ToString())]}";
        }
        action.ToolTip = recording ? $"Start or stop   {prefs.Keys[Command.Record]}" : $"Capture {Current.ToString().ToLowerInvariant()}   Enter";
        backdrop.IsEnabled = Current is Scope.Window or Scope.App;
        backdrop.Opacity = backdrop.IsEnabled ? 1 : .46;
        backdrop.ToolTip = backdrop.IsEnabled ? "Frame this window on a soft backdrop" : "Choose Window or App to add a background";
        brief.ToolTip = $"Copy details for an agent   {prefs.Keys[Command.Brief]}";
    }

    private void Select(Scope scope)
    {
        if (recording) { prefs.RecordScope = scope; prefs.Save(); }
        else photoScope = scope;
        Refresh();
    }

    internal void ShowUpdate(ReleaseResult result)
    {
        release = result;
        update.Visibility = result.Tag == null ? Visibility.Collapsed : Visibility.Visible;
        update.Content = $"Update available · {result.Tag}    View release ↗";
        ResizeBar();
    }

    private void ResizeBar() => Height = 220 + Shadow * 2 + (recording ? 38 : 0) + (release?.Tag == null ? 0 : 37);

    internal void Mode(bool video)
    {
        recording = video;
        demoOptions.Visibility = video ? Visibility.Visible : Visibility.Collapsed;
        ResizeBar();
        shot.Foreground = video ? Muted : White;
        movie.Foreground = video ? White : Muted;
        shot.Background = video ? Brushes.Transparent : Active;
        movie.Background = video ? Active : Brushes.Transparent;
        mic.Visibility = video ? Visibility.Visible : Visibility.Collapsed;
        action.Content = Row(Label(video ? "Record" : "Capture", 13, Ink, true), Gap(13), Icon("return", 15, ReturnOnIce));
        Refresh();
    }
}

internal static class InlineText
{
    public static TextBlock AsLabel(this string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center };
}

// Monochrome illustrations keep each target distinguishable without decorative color.
internal sealed class ScopeDrawing : FrameworkElement
{
    private readonly Scope scope;
    public bool Selected { get; set; }
    public ScopeDrawing(Scope scope) { this.scope = scope; Width = 54; Height = 36; }
    protected override void OnRender(DrawingContext c)
    {
        var edge = Selected ? White : ScopeIdle;
        var edgeColor = ((SolidColorBrush)edge).Color;
        var outline = new Pen(edge, 1.5) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        var surface = new LinearGradientBrush(
            edgeColor with { A = (byte)(Selected ? 42 : 22) },
            edgeColor with { A = (byte)(Selected ? 8 : 4) }, 80);
        switch (scope)
        {
            case Scope.Region:
                var dashes = outline.Clone();
                dashes.DashStyle = new DashStyle(new double[] { 2.35, 2.35 }, 0);
                dashes.DashCap = PenLineCap.Round;
                c.DrawRoundedRectangle(surface, dashes, new Rect(6, 3, 39, 27), 4, 4);
                c.DrawGeometry(Selected ? Brushes.White : edge, new Pen(Bg, 1.5) { LineJoin = PenLineJoin.Round },
                    Geometry.Parse("M33,15 L49,24 42,26 46,32 42,35 38,28 33,33 Z"));
                break;
            case Scope.Window:
                c.DrawRoundedRectangle(surface, new Pen(ScopeBack, 1.35), new Rect(6, 3, 32, 23), 4, 4);
                c.DrawRoundedRectangle(Color("#0B0B0D"), outline, new Rect(15, 9, 34, 24), 4, 4);
                c.DrawRoundedRectangle(surface, null, new Rect(16, 10, 32, 22), 3, 3);
                c.DrawLine(new Pen(edge, 1), new Point(15, 16.5), new Point(49, 16.5));
                for (int i = 0; i < 3; i++) c.DrawEllipse(edge, null, new Point(20 + i * 4, 13), 1, 1);
                break;
            case Scope.App:
                for (int i = 0; i < 4; i++)
                    c.DrawRoundedRectangle(surface, outline, new Rect(13 + 16 * (i % 2), 4 + 16 * (i / 2), 12, 12), 3.5, 3.5);
                break;
            case Scope.Screen:
                c.DrawRoundedRectangle(surface, outline, new Rect(6, 3, 42, 25), 4, 4);
                c.DrawLine(outline, new Point(27, 28), new Point(27, 33));
                c.DrawLine(outline, new Point(19, 33), new Point(35, 33));
                c.DrawGeometry(Color(Selected ? "#38DEDEE4" : "#1AFFFFFF"), null,
                    Geometry.Parse("M7 22 Q19 12 29 18 Q40 23 47 13 V24 Q47 27 44 27 H10 Q7 27 7 24 Z"));
                break;
        }
    }
}
