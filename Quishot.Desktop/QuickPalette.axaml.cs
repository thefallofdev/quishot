using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Shape = Avalonia.Controls.Shapes.Path;

namespace Quishot.Desktop;

internal sealed partial class QuickPalette : Window
{
    private readonly List<(BarAction Action, Button Button, TextBlock Hint, string Keys, Shape Glyph)> rows = [];
    private readonly IBrush idleGlyph = SolidColorBrush.Parse(ThemeTokens.ScopeIdle);
    private readonly IBrush activeGlyph = SolidColorBrush.Parse(ThemeTokens.TextStrong);
    private readonly IBrush activeHint = SolidColorBrush.Parse(ThemeTokens.Ice);
    private readonly IBrush idleHint = SolidColorBrush.Parse(ThemeTokens.Section);
    private int index;
    private double wheel;
    private PixelPoint anchor;
    private bool closing, stepped;
    internal BarAction? Selected { get; private set; }

    internal QuickPalette(bool recording, bool remember, bool hasRegion, bool saved, BarAction initial, GlobalKeys keys, bool hasShot)
    {
        InitializeComponent();
        var section = SolidColorBrush.Parse(ThemeTokens.Section);
        var red = SolidColorBrush.Parse(ThemeTokens.Red);
        var rule = SolidColorBrush.Parse(ThemeTokens.RuleSubtle);
        void Section(string title, bool first = false)
        {
            var header = new Grid { Height = 24, Margin = new Thickness(9, 0) };
            header.Children.Add(new TextBlock { Text = title, FontSize = 11, FontWeight = FontWeight.Medium, Foreground = section });
            if (first) header.Children.Add(new TextBlock { Text = "Esc", FontSize = 11, Foreground = section, HorizontalAlignment = HorizontalAlignment.Right });
            List.Children.Add(header);
        }
        void Rule() => List.Children.Add(new Border { Background = rule, Height = 1, Margin = new Thickness(6, 4) });
        void Item(BarAction action, string title, string geometry, bool enabled = true)
        {
            var key = keys.Hint(action);
            var hint = new TextBlock { Text = key, FontSize = 11, Foreground = idleHint, TextTrimming = TextTrimming.CharacterEllipsis };
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("15,*,Auto"), ColumnSpacing = 9, Width = 184 };
            var shape = new Shape
            {
                Width = 24, Height = 24,
                Data = Geometry.Parse(geometry),
                Stroke = action == BarAction.Stop ? red : idleGlyph,
                StrokeThickness = 1.7,
                StrokeLineCap = PenLineCap.Round,
                StrokeJoin = PenLineJoin.Round
            };
            var glyph = new Viewbox { Width = 15, Height = 15, Child = shape };
            grid.Children.Add(glyph);
            var name = new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis };
            Grid.SetColumn(name, 1);
            Grid.SetColumn(hint, 2);
            grid.Children.Add(name);
            grid.Children.Add(hint);
            var button = new Button { Content = grid, IsEnabled = enabled, Focusable = false };
            AutomationProperties.SetName(button, title);
            button.Classes.Add("item");
            List.Children.Add(button);
            if (!enabled) return;
            int i = rows.Count;
            rows.Add((action, button, hint, key, shape));
            button.Click += (_, _) => Accept(stepped && AtAnchor() ? index : i);
            button.PointerMoved += (_, _) =>
            {
                if (stepped && AtAnchor()) return;
                stepped = false;
                if (i != index) Paint(i);
            };
        }
        if (recording)
        {
            Section("Recording", true);
            Item(BarAction.Mark, "Mark moment", "M7 3 H17 Q19 3 19 5 V21 L12 16 L5 21 V5 Q5 3 7 3Z");
            Item(BarAction.Stop, "Stop recording", "M5 5 H19 V19 H5 Z");
        }
        else
        {
            foreach (bool video in new[] { false, true })
            {
                Section(video ? "Record" : "Screenshot", !video);
                Item(video ? BarAction.RecordRegion : BarAction.Region, "Region", "M3 8 V5 Q3 3 5 3 H8 M16 3 H19 Q21 3 21 5 V8 M21 16 V19 Q21 21 19 21 H16 M8 21 H5 Q3 21 3 19 V16 M12 3 h.2 M3 12 v.2 M21 12 v.2 M12 21 h.2");
                Item(video ? BarAction.RecordWindow : BarAction.Window, "Window", "M5 4 H19 Q22 4 22 7 V17 Q22 20 19 20 H5 Q2 20 2 17 V7 Q2 4 5 4Z M3 9 H21 M6 6.5 h.1 M9 6.5 h.1");
                Item(video ? BarAction.RecordApp : BarAction.App, "App", "M4 3 H9 Q10 3 10 4 V9 Q10 10 9 10 H4 Q3 10 3 9 V4 Q3 3 4 3 Z M15 3 H20 Q21 3 21 4 V9 Q21 10 20 10 H15 Q14 10 14 9 V4 Q14 3 15 3Z M4 14 H9 Q10 14 10 15 V20 Q10 21 9 21 H4 Q3 21 3 20 V15 Q3 14 4 14 Z M15 14 H20 Q21 14 21 15 V20 Q21 21 20 21 H15 Q14 21 14 20 V15 Q14 14 15 14Z");
                Item(video ? BarAction.RecordScreen : BarAction.Screen, "Screen", "M4 3 H20 Q22 3 22 5 V15 Q22 17 20 17 H4 Q2 17 2 15 V5 Q2 3 4 3 Z M12 17 V21 M7 21 H17");
            }
            Rule();
            Item(BarAction.Panel, "Capture bar", "M3 5 H21 V19 H3 Z M7 10 H17 M7 14 H14");
            if (remember) Item(BarAction.Repeat, "Repeat last region", "M4 10 A8.5 8.5 0 1 1 5 17 M4 4 V10 H10 M9 10 V16 H15 V10 H13", hasRegion);
            Item(BarAction.Export, "Export for agent", "M4 11 V19 Q4 21 6 21 H18 Q20 21 20 19 V11 M12 15 V3 M7 8 L12 3 L17 8", saved);
            Item(BarAction.Text, "Copy text", "M2 8 V5 Q2 3 4 3 H8 M16 3 H20 Q22 3 22 5 V8 M22 16 V19 Q22 21 20 21 H16 M8 21 H4 Q2 21 2 19 V16 M8 9 V8 H16 V9 M12 8 V16 M10 16 H14");
            Item(BarAction.Edit, "Edit last screenshot", "M4 15 L16 3 Q17 2 18 3 L21 6 Q22 7 21 8 L9 20 L3 21Z M13 6 L18 11", hasShot);
            Item(BarAction.Pin, "Pin last screenshot", "M13 3 L21 11 M14.5 4.5 L8.5 9.5 L5 9 L3.5 10.5 L13.5 20.5 L15 19 L14.5 15.5 L19.5 9.5 M8.5 15.5 L3 21", hasShot);
            Rule();
            Item(BarAction.Preferences, "Preferences", "M10 2 H14 L14.8 4.4 L17 5.6 L19.4 5 L21.5 8.5 L19.7 10.4 V13.6 L21.5 15.5 L19.4 19 L17 18.4 L14.8 19.6 L14 22 H10 L9.2 19.6 L7 18.4 L4.6 19 L2.5 15.5 L4.3 13.6 V10.4 L2.5 8.5 L4.6 5 L7 5.6 L9.2 4.4Z M15.4 12 A3.4 3.4 0 1 1 8.6 12 A3.4 3.4 0 1 1 15.4 12");
        }
        Paint(Math.Max(0, rows.FindIndex(r => r.Action == initial)));
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
            else if (e.Key is Key.Enter or Key.Space) AcceptCurrent();
            else if (e.Key is Key.Down or Key.Up) Step(e.Key == Key.Down ? 1 : -1);
            else return;
            e.Handled = true;
        };
        AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            wheel += e.Delta.Y;
            if (Math.Abs(wheel) >= 1) { Step(-Math.Sign(wheel)); wheel = 0; }
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            var state = e.GetCurrentPoint(this).Properties;
            if (state.IsRightButtonPressed) { e.Handled = true; Close(); }
            else if (state.IsLeftButtonPressed && stepped && AtAnchor()) { e.Handled = true; AcceptCurrent(); }
        }, RoutingStrategies.Tunnel);
        Closing += (_, _) => closing = true;
        Deactivated += (_, _) => { if (!closing && IsVisible) Close(); };
    }

    internal void Step(int delta)
    {
        anchor = NativeShell.CursorPosition();
        stepped = true;
        Paint((index + delta + rows.Count) % rows.Count);
        rows[index].Button.BringIntoView();
    }

    private void Paint(int i)
    {
        index = i;
        for (int j = 0; j < rows.Count; j++)
        {
            var row = rows[j];
            bool current = j == i;
            row.Button.Classes.Set("current", current);
            row.Hint.Text = current ? "↵" : row.Keys;
            row.Hint.Foreground = current ? activeHint : idleHint;
            if (row.Action != BarAction.Stop) row.Glyph.Stroke = current ? activeGlyph : idleGlyph;
        }
    }

    private bool AtAnchor()
    {
        var p = NativeShell.CursorPosition();
        return Math.Abs(p.X - anchor.X) + Math.Abs(p.Y - anchor.Y) < 4;
    }

    internal void AcceptCurrent() => Accept(index);

    private void Accept(int i)
    {
        if (closing) return;
        Selected = rows[i].Action;
        Close();
    }

    internal void Present(Screen screen, PixelPoint point)
    {
        anchor = point;
        stepped = true;
        var area = screen.WorkingArea;
        var scale = OperatingSystem.IsMacOS() ? 1 : screen.Scaling;
        MaxHeight = area.Height / scale - 12;
        List.Measure(new Size(Width - 12, double.PositiveInfinity));
        var height = Math.Min(MaxHeight, List.DesiredSize.Height + 12);
        var current = rows[index].Button;
        double center = 6 + List.Children.TakeWhile(c => c != current).Sum(c => c.DesiredSize.Height) + current.DesiredSize.Height / 2;
        int x = (int)(point.X - Width * scale / 2);
        int y = (int)(point.Y - Math.Min(center, height - 8) * scale);
        Position = new PixelPoint(Math.Clamp(x, area.X, Math.Max(area.X, area.Right - (int)Math.Ceiling(Width * scale))),
            Math.Clamp(y, area.Y, Math.Max(area.Y, area.Bottom - (int)Math.Ceiling(height * scale))));
        NativeMovie.Protect(this, true);
        Show();
#if !WINDOWS
        PlatformCapture.RaiseQuick();
#endif
        Activate();
        Focus();
        Dispatcher.UIThread.Post(() => rows[index].Button.BringIntoView(), DispatcherPriority.Loaded);
    }
}
