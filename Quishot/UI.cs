using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Automation;

namespace Quishot;

internal static class UI
{
    public static SolidColorBrush Color(string hex)
    {
        var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        return brush;
    }
    public static readonly Brush White = Color("#F6F6F8"), Ink = Color("#19191C"), Muted = Color("#B9B9C2"),
        Accent = Color("#CABEFF"), Hairline = Color("#19FFFFFF"), Active = Color("#444448"), Coral = Color("#FF756F");

    public static TextBlock Label(string text, double size = 13, Brush? color = null, bool bold = false) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = color ?? White,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis
    };

    public static StackPanel Row(params UIElement[] items)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var item in items) row.Children.Add(item);
        return row;
    }

    public static Border Gap(double width) => new() { Width = width };
    public static Border Rule() => new() { Height = 1, Background = Hairline };
    public static Grid Opposite(FrameworkElement left, FrameworkElement right)
    {
        left.HorizontalAlignment = HorizontalAlignment.Left;
        right.HorizontalAlignment = HorizontalAlignment.Right;
        return new Grid { Children = { left, right } };
    }

    public static Border Surface(UIElement child, double radius = 10, double padding = 3) => new()
    {
        CornerRadius = new CornerRadius(radius),
        Background = Ink,
        Child = child,
        Padding = new Thickness(padding),
        BorderBrush = Color("#0EFFFFFF"),
        BorderThickness = new Thickness(1)
    };

    public static Button Button(object content, string title, Action? click, double width = double.NaN, bool primary = false)
    {
        var button = new Button { Content = content, Width = width, ToolTip = title, RenderTransformOrigin = new Point(.5, .5) };
        AutomationProperties.SetName(button, title);
        if (primary) button.SetResourceReference(FrameworkElement.StyleProperty, "Primary");
        if (click != null) button.Click += (_, _) => click();
        var scale = new ScaleTransform();
        button.RenderTransform = scale;
        button.PreviewMouseLeftButtonDown += (_, _) => Press(.97);
        button.PreviewMouseLeftButtonUp += (_, _) => Press(1);
        button.LostMouseCapture += (_, _) => Press(1);
        return button;

        void Press(double to)
        {
            if (!SystemParameters.ClientAreaAnimation || scale.ScaleX == to) return;
            var duration = TimeSpan.FromMilliseconds(125);
            var motion = new DoubleAnimationUsingKeyFrames { Duration = duration, FillBehavior = FillBehavior.Stop };
            motion.KeyFrames.Add(new DiscreteDoubleKeyFrame(scale.ScaleX, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            motion.KeyFrames.Add(new SplineDoubleKeyFrame(to, KeyTime.FromTimeSpan(duration), new KeySpline(.23, 1, .32, 1)));
            scale.ScaleX = scale.ScaleY = to;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, motion);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, motion);
        }
    }
    public static Button IconButton(string name, string title, Action click) => Button(Icon(name), title, click, 33);

    private static readonly Dictionary<string, string> Icons = new()
    {
        ["pin"] = "M13 3 L21 11 M14.5 4.5 L8.5 9.5 L5 9 L3.5 10.5 L13.5 20.5 L15 19 L14.5 15.5 L19.5 9.5 M8.5 15.5 L3 21",
        ["repeat"] = "M4 10 A8.5 8.5 0 1 1 5 17 M4 4 V10 H10 M9 10 V16 H15 V10 H13",
        ["export"] = "M4 11 V19 Q4 21 6 21 H18 Q20 21 20 19 V11 M12 15 V3 M7 8 L12 3 L17 8",
        ["Region"] = "M3 8 V5 Q3 3 5 3 H8 M16 3 H19 Q21 3 21 5 V8 M21 16 V19 Q21 21 19 21 H16 M8 21 H5 Q3 21 3 19 V16 M12 3 h.2 M3 12 v.2 M21 12 v.2 M12 21 h.2",
        ["Window"] = "M5 4 H19 Q22 4 22 7 V17 Q22 20 19 20 H5 Q2 20 2 17 V7 Q2 4 5 4Z M3 9 H21 M6 6.5 h.1 M9 6.5 h.1",
        ["App"] = "M4 3 H9 Q10 3 10 4 V9 Q10 10 9 10 H4 Q3 10 3 9 V4 Q3 3 4 3 Z M15 3 H20 Q21 3 21 4 V9 Q21 10 20 10 H15 Q14 10 14 9 V4 Q14 3 15 3Z M4 14 H9 Q10 14 10 15 V20 Q10 21 9 21 H4 Q3 21 3 20 V15 Q3 14 4 14 Z M15 14 H20 Q21 14 21 15 V20 Q21 21 20 21 H15 Q14 21 14 20 V15 Q14 14 15 14Z",
        ["Screen"] = "M4 3 H20 Q22 3 22 5 V15 Q22 17 20 17 H4 Q2 17 2 15 V5 Q2 3 4 3 Z M12 17 V21 M7 21 H17",
        ["stop"] = "M5 5 H19 V19 H5 Z",
        ["camera"] = "M3 7 H6 L8 4 H16 L18 7 H20 Q22 7 22 9 V18 Q22 20 20 20 H4 Q2 20 2 18 V9 Q2 7 3 7 Z M16 13 A4 4 0 1 1 8 13 A4 4 0 1 1 16 13",
        ["video"] = "M5 5 H13 Q16 5 16 8 V16 Q16 19 13 19 H5 Q2 19 2 16 V8 Q2 5 5 5 Z M16 10 L22 6 V18 L16 14",
        ["folder"] = "M2 8 V6 Q2 4 4 4 H9 L12 7 H20 Q22 7 22 9 V18 Q22 20 20 20 H4 Q2 20 2 18Z M2 10 H22",
        ["settings"] = "M10 2 H14 L14.8 4.4 L17 5.6 L19.4 5 L21.5 8.5 L19.7 10.4 V13.6 L21.5 15.5 L19.4 19 L17 18.4 L14.8 19.6 L14 22 H10 L9.2 19.6 L7 18.4 L4.6 19 L2.5 15.5 L4.3 13.6 V10.4 L2.5 8.5 L4.6 5 L7 5.6 L9.2 4.4Z M15.4 12 A3.4 3.4 0 1 1 8.6 12 A3.4 3.4 0 1 1 15.4 12",
        ["close"] = "M6 6 L18 18 M6 18 L18 6",
        ["return"] = "M21 5 V12 Q21 15 18 15 H3 M8 10 L3 15 8 20",
        ["copy"] = "M10 8 H19 Q21 8 21 10 V20 Q21 22 19 22 H10 Q8 22 8 20 V10 Q8 8 10 8 Z M15 5 V4 Q15 2 13 2 H5 Q3 2 3 4 V14 Q3 16 5 16 H5",
        ["text"] = "M2 8 V5 Q2 3 4 3 H8 M16 3 H20 Q22 3 22 5 V8 M22 16 V19 Q22 21 20 21 H16 M8 21 H4 Q2 21 2 19 V16 M8 9 V8 H16 V9 M12 8 V16 M10 16 H14",
        ["mic"] = "M9 5 A3 3 0 1 1 15 5 V12 A3 3 0 1 1 9 12Z M5 11 V12 A7 7 0 0 0 19 12 V11 M12 19 V22",
        ["play"] = "M7 4 L20 12 L7 20 Z",
        ["mark"] = "M7 3 H17 Q19 3 19 5 V21 L12 16 L5 21 V5 Q5 3 7 3Z",
        ["tick"] = "M4 12 L10 18 L20 6",
        ["back"] = "M14 5 L7 12 14 19",
        ["arrow"] = "M4 20 L20 4 M9 4 H20 V15",
        ["box"] = "M6 4 H18 Q21 4 21 7 V17 Q21 20 18 20 H6 Q3 20 3 17 V7 Q3 4 6 4Z",
        ["step"] = "M22 12 A10 10 0 1 1 2 12 A10 10 0 1 1 22 12 M10 10 L12 8 V16",
        ["pen"] = "M4 15 L16 3 Q17 2 18 3 L21 6 Q22 7 21 8 L9 20 L3 21Z M13 6 L18 11",
        ["undo"] = "M3 10 H14 A6 6 0 0 1 14 22 H10 M8 5 L3 10 8 15",
        ["redo"] = "M21 10 H10 A6 6 0 0 0 10 22 H14 M16 5 L21 10 16 15",
        ["hide"] = "M4 6 H20 V18 H4 Z M4 12 H20 M8 9 H16 M8 15 H16",
        ["expand"] = "M5 9 L12 16 19 9",
        ["menu"] = "M3 5 H21 V19 H3 Z M7 10 H17 M7 14 H14",
        ["power"] = "M12 3 V12 M6.5 5.8 A9 9 0 1 0 17.5 5.8",
        ["info"] = "M22 12 A10 10 0 1 1 2 12 A10 10 0 1 1 22 12 M12 11 V16 M12 7.5 V8"
    };

    public static Viewbox Icon(string name, double size = 17, Brush? brush = null)
    {
        var path = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(Icons[name]),
            StrokeThickness = 1.8,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };
        if (brush != null) path.Stroke = brush;
        else path.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground")
        { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        return new Viewbox { Width = size, Height = size, Child = new Canvas { Width = 24, Height = 24, Children = { path } } };
    }
}

internal class PanelWindow : Window
{
    protected readonly Border Body;
    public const int Shadow = 22;
    public PanelWindow(string title, double width, double height, double radius = 19, bool taskbar = false)
    {
        Title = title;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = taskbar;
        if (taskbar) Icon = Branding.WindowIcon;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        Width = width + Shadow * 2;
        Height = height + Shadow * 2;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        Foreground = UI.White;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        Body = new Border
        {
            Margin = new Thickness(Shadow),
            CornerRadius = new CornerRadius(radius),
            BorderThickness = new Thickness(1),
            BorderBrush = new LinearGradientBrush(Colors.White with { A = 64 }, Colors.White with { A = 25 }, 90),
            Background = new LinearGradientBrush(System.Windows.Media.Color.FromRgb(46, 46, 51), System.Windows.Media.Color.FromRgb(33, 33, 37), 90),
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 21, ShadowDepth = 6, Direction = 270, Opacity = .38 }
        };
        Content = Body;
        Body.MouseLeftButtonDown += (_, e) => { if (e.LeftButton == MouseButtonState.Pressed) DragMove(); };
    }

    public void Present(RectI area, double y = .5, double x = .5)
    {
        Native.Place(this, area, y, x);
        Show();
        if (ShowActivated) Activate();
    }
}

internal sealed class Switch : Button
{
    private readonly Border track;
    private readonly TranslateTransform thumb = new();
    private readonly Action<bool> sync;
    public void Sync(bool current) => sync(current);
    public Switch(string label, bool value, Action<bool> changed) : this(label, value, next => { changed(next); return true; }) { }

    public Switch(string label, bool value, Func<bool, bool> changed)
    {
        SetResourceReference(StyleProperty, typeof(Button));
        var dot = new Border
        {
            Background = Brushes.White,
            Width = 14,
            Height = 14,
            CornerRadius = new CornerRadius(7),
            HorizontalAlignment = HorizontalAlignment.Left,
            RenderTransform = thumb
        };
        track = new Border { Width = 31, Height = 18, CornerRadius = new CornerRadius(9), Padding = new Thickness(2), Child = dot };
        Content = UI.Row(track, UI.Gap(9), UI.Label(label));
        Padding = new Thickness(5, 2, 7, 2);
        void Update(bool animate)
        {
            track.Background = value ? UI.Color("#9680F5") : UI.Color("#595960");
            var from = thumb.X;
            thumb.BeginAnimation(TranslateTransform.XProperty, null);
            thumb.X = value ? 13 : 0;
            if (animate && SystemParameters.ClientAreaAnimation)
            {
                var motion = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
                motion.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                motion.KeyFrames.Add(new SplineDoubleKeyFrame(thumb.X, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(150)), new KeySpline(.77, 0, .175, 1)));
                thumb.BeginAnimation(TranslateTransform.XProperty, motion);
            }
            AutomationProperties.SetName(this, label + (value ? " on" : " off"));
        }
        sync = current =>
        {
            if (current == value) return;
            value = current;
            Update(false);
        };
        Click += (_, _) =>
        {
            if (!changed(!value)) return;
            value = !value;
            Update(IsMouseOver && InputManager.Current.MostRecentInputDevice is MouseDevice);
        };
        Update(false);
    }
}
