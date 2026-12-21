using static Quishot.UI;

namespace Quishot;

internal enum Tool { Arrow, Box, Pen, Step, Cover }

internal sealed class Markup : FrameworkElement
{
    private sealed record Mark(Tool Tool, Brush Brush, List<Point> Points, int Number, bool Automatic);
    private readonly List<Mark> marks = [];
    private readonly Stack<Mark> future = [];
    private readonly BitmapSource bitmap;
    private readonly double line;
    private Mark? current;
    private MouseButton? drawingButton;
    public Tool Tool { get; set; }
    private AutoInk? ink;
    public Brush? Paint { get; set; }
    public bool CanUndo => marks.Count > 0;
    public bool CanRedo => future.Count > 0;
    public event Action? Changed;

    public Markup(BitmapSource bitmap)
    {
        this.bitmap = bitmap;
        Width = bitmap.PixelWidth;
        Height = bitmap.PixelHeight;
        line = Math.Clamp(Math.Max(Width, Height) / 370, 3, 12);
        Cursor = Cursors.Cross;
        MouseDown += (_, e) =>
        {
            if (drawingButton != null || e.ChangedButton is not (MouseButton.Left or MouseButton.Right)) return;
            if (!CaptureMouse()) return;
            drawingButton = e.ChangedButton;
            Begin(e.GetPosition(this), e.ChangedButton);
            e.Handled = true;
        };
        MouseMove += (_, e) => { if (IsMouseCaptured) Move(e.GetPosition(this)); };
        MouseUp += (_, e) =>
        {
            if (!IsMouseCaptured || drawingButton != e.ChangedButton) return;
            Move(e.GetPosition(this));
            End();
            ReleaseMouseCapture();
            e.Handled = true;
        };
        LostMouseCapture += (_, _) => { current = null; drawingButton = null; InvalidateVisual(); };
    }

    internal void Begin(Point start, MouseButton button = MouseButton.Left)
    {
        var tool = button == MouseButton.Right ? Tool.Box : Tool;
        List<Point> points = [start];
        bool automatic = Paint == null && tool != Tool.Cover;
        var brush = automatic ? (ink ??= new AutoInk(bitmap)).Choose(tool, points, line, null) : Paint ?? Brushes.Black;
        current = new Mark(tool, brush, points, 1 + marks.Count(m => m.Tool == Tool.Step), automatic);
        InvalidateVisual();
    }

    internal void Move(Point point)
    {
        if (current == null || current.Tool == Tool.Step) return;
        var pts = current.Points;
        var p = new Point(Math.Clamp(point.X, 0, Width), Math.Clamp(point.Y, 0, Height));
        if (current.Tool != Tool.Pen && pts.Count > 1) pts[^1] = p;
        else if ((p - pts[^1]).Length > .5) pts.Add(p);
        if (current.Automatic)
            current = current with { Brush = ink!.Choose(current.Tool, pts, line, current.Brush) };
        InvalidateVisual();
    }

    internal void End()
    {
        if (current is { } mark && (mark.Tool == Tool.Step || mark.Points.Count > 1))
        {
            marks.Add(mark);
            future.Clear();
            Changed?.Invoke();
        }
        current = null;
        InvalidateVisual();
    }

    internal void Undo()
    {
        if (current != null) current = null;
        else if (CanUndo) { future.Push(marks[^1]); marks.RemoveAt(marks.Count - 1); }
        Changed?.Invoke();
        InvalidateVisual();
    }

    internal void Redo()
    {
        if (future.TryPop(out var mark)) marks.Add(mark);
        Changed?.Invoke();
        InvalidateVisual();
    }

    private void DrawMark(DrawingContext dc, Mark m)
    {
        var edge = Contrast.Luminance(((SolidColorBrush)m.Brush).Color) > .18 ? Brushes.Black : Brushes.White;
        if (m.Automatic && m.Tool != Tool.Step)
        {
            dc.PushOpacity(.88);
            Stroke(dc, m, edge, line + Math.Max(3, line * .55));
            dc.Pop();
        }
        Stroke(dc, m, m.Brush, line);
    }

    private void Stroke(DrawingContext dc, Mark m, Brush brush, double thickness)
    {
        var a = m.Points[0];
        var b = m.Points[^1];
        var pen = new Pen(brush, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        switch (m.Tool)
        {
            case Tool.Arrow:
                if ((b - a).Length < 1) return;
                var (left, right) = AutoInk.ArrowHead(a, b, line);
                dc.DrawLine(pen, a, b);
                dc.DrawLine(pen, b, left);
                dc.DrawLine(pen, b, right);
                break;
            case Tool.Box:
                dc.DrawRoundedRectangle(null, pen, new Rect(a, b), line * 1.6, line * 1.6);
                break;
            case Tool.Cover:
                // Fully cover edge pixels, even at fractional preview scales.
                dc.DrawRectangle(Brushes.Black, null, new Rect(
                    new Point(Math.Floor(Math.Min(a.X, b.X)), Math.Floor(Math.Min(a.Y, b.Y))),
                    new Point(Math.Ceiling(Math.Max(a.X, b.X)), Math.Ceiling(Math.Max(a.Y, b.Y)))));
                break;
            case Tool.Pen:
                var path = new StreamGeometry();
                using (var ctx = path.Open())
                {
                    ctx.BeginFigure(a, false, false);
                    ctx.PolyLineTo(m.Points, true, true);
                }
                dc.DrawGeometry(null, pen, path);
                break;
            case Tool.Step:
                var foreground = Contrast.Luminance(((SolidColorBrush)m.Brush).Color) > .18 ? Ink : White;
                dc.DrawEllipse(m.Brush, new Pen(m.Automatic ? foreground : White, line * .55), a, line * 5, line * 5);
                var label = new FormattedText(m.Number.ToString(), System.Globalization.CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, new Typeface(UI.UiFont, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), line * 5.4,
                    foreground, 1);
                dc.DrawText(label, new Point(a.X - label.Width / 2, a.Y - label.Height / 2));
                break;
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawImage(bitmap, new Rect(0, 0, Width, Height));
        foreach (var m in marks) DrawMark(dc, m);
        if (current != null) DrawMark(dc, current);
    }

    public BitmapSource Flatten()
    {
        var drawing = new DrawingVisual();
        using (var dc = drawing.RenderOpen()) OnRender(dc);
        var output = new RenderTargetBitmap((int)Width, (int)Height, 96, 96, PixelFormats.Pbgra32);
        output.Render(drawing);
        output.Freeze();
        return output;
    }
}

internal sealed class Editor : PanelWindow
{
    internal Markup Canvas { get; }
    private readonly TextBlock hint = Label("", 12, Muted);
    private readonly Button copyText;
    private CancellationTokenSource? reading;
    public bool TextCopied { get; private set; }

    internal async void CopyText()
    {
        if (reading != null || !IsVisible || !copyText.IsVisible) return;
        using var request = new CancellationTokenSource();
        reading = request;
        copyText.IsEnabled = false;
        hint.Text = "Reading text…";
        try
        {
            // Only read visible pixels. Covered text must never be extracted
            // from the original bitmap behind the annotations.
            var message = await ScreenText.CopyAsync(Canvas.Flatten(), request.Token);
            if (!request.IsCancellationRequested)
            {
                hint.Text = message;
                TextCopied |= message == ScreenText.Copied;
            }
        }
        finally
        {
            copyText.IsEnabled = true;
            reading = null;
        }
    }

    public Editor(BitmapSource image, RectI area, bool privacy = false, bool textOnly = false, bool save = true, Settings? settings = null)
        : base("Edit screenshot", Math.Min(Math.Max(680, image.PixelWidth + 34), Math.Min(1120, area.Width * .8)),
            Math.Min(Math.Max(320, image.PixelHeight + 120), Math.Min(820, area.Height * .79)), ThemeTokens.RadiusPanel, taskbar: true)
    {
        Canvas = new Markup(image);
        var tools = Row();
        var buttons = new List<Button>();
        string[] names = ["arrow", "box", "pen", "step", "hide"];
        string[] titles = ["Arrow · Left drag", "Rectangle · Right drag anytime", "Freehand", "Numbered step",
            privacy ? "Cover area · Drag to redact" : "Cover area · Original was already copied"];
        void ShowHint() => hint.Text = privacy
            ? (textOnly ? "Review before OCR   ·   Only text will be copied" : "Privacy mode   ·   Nothing copied or saved yet")
            : $"Left {(Canvas.Tool == Tool.Step ? "click" : "drag")}   {Canvas.Tool}       ·       Right drag   Box";
        void Choose(Tool tool)
        {
            Canvas.Tool = tool;
            ShowHint();
            for (int i = 0; i < buttons.Count; i++)
            {
                buttons[i].Background = i == (int)tool ? Active : Brushes.Transparent;
                buttons[i].Foreground = i == (int)tool ? White : Muted;
            }
        }
        foreach (var tool in Enum.GetValues<Tool>())
        {
            var button = IconButton(names[(int)tool], titles[(int)tool], () => Choose(tool));
            buttons.Add(button);
            tools.Children.Add(button);
        }
        Choose(privacy ? Tool.Cover : Tool.Arrow);
        if (privacy) hint.Foreground = Amber;
        var colors = Row();
        var dots = new List<Border>();
        var automatic = Button("Auto", "Choose a contrasting color for each annotation", null, 47);
        automatic.Click += (_, _) => SelectColor(null, null, null);
        colors.Children.Add(automatic);
        colors.Children.Add(Gap(3));
        void SelectColor(Brush? brush, Border? active, string? hex, bool persist = true)
        {
            Canvas.Paint = brush;
            if (persist && settings != null && settings.AnnotationColor != hex)
            {
                settings.AnnotationColor = hex;
                settings.Save();
            }
            automatic.Background = brush == null ? Active : Brushes.Transparent;
            automatic.Foreground = brush == null ? White : Muted;
            foreach (var dot in dots) dot.BorderBrush = dot == active ? Accent : Brushes.Transparent;
        }
        SelectColor(null, null, null, false);
        foreach (var hex in AnnotationColors.Swatches)
        {
            var brush = Color(hex);
            var dot = new Border { CornerRadius = new CornerRadius(9), Background = brush, Width = 17, Height = 17, BorderThickness = new Thickness(2) };
            dots.Add(dot);
            colors.Children.Add(Button(dot, "Annotation color " + hex, () => SelectColor(brush, dot, hex), 30));
            if (settings?.AnnotationColor == hex) SelectColor(brush, dot, hex, false);
        }
        var undo = IconButton("undo", "Undo   Ctrl + Z", Canvas.Undo);
        var redo = IconButton("redo", "Redo   Ctrl + Y", Canvas.Redo);
        undo.IsEnabled = redo.IsEnabled = false;
        Canvas.Changed += () =>
        {
            reading?.Cancel();
            ShowHint();
            undo.IsEnabled = Canvas.CanUndo;
            redo.IsEnabled = Canvas.CanRedo;
        };
        Closed += (_, _) => reading?.Cancel();
        var left = Row(Surface(tools), Gap(9), colors, Gap(9), new Border { Width = 1, Height = 16, Background = Hairline }, Gap(9), undo, redo);
        var cancel = Button("Cancel", privacy ? "Discard capture" : "Keep original", Close);
        var right = Row(cancel, Gap(9),
            Button(textOnly ? "Copy text" : save ? "Copy & save" : "Copy",
                textOnly ? "Copy reviewed text   Enter" : save ? "Copy and save changes   Enter" : "Copy changes   Enter",
                () => DialogResult = true, 111, true));
        var top = Opposite(left, right);
        top.Margin = new Thickness(0, 0, 0, 12);
        DockPanel.SetDock(top, Dock.Top);
        var view = new Viewbox { Stretch = Stretch.Uniform, Child = Canvas, ClipToBounds = true };
        var stage = new Border
        {
            CornerRadius = new CornerRadius(ThemeTokens.RadiusTile),
            Background = SurfaceSunk,
            BorderBrush = Hairline,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(7),
            Child = view
        };
        copyText = Button(Row(Icon("text", 15), Gap(6), "Copy text".AsLabel()), "Copy text from this screenshot", CopyText);
        copyText.Foreground = White;
        var size = Label($"{image.PixelWidth} × {image.PixelHeight}", 12, Muted, tabular: true);
        var footer = Opposite(hint, privacy ? size : Row(size, Gap(12),
            new Border { Width = 1, Height = 14, Background = Hairline }, Gap(7), copyText));
        footer.Margin = new Thickness(2, 7, 0, -5);
        DockPanel.SetDock(footer, Dock.Bottom);
        Body.Child = new DockPanel { Margin = new Thickness(14), Children = { top, footer, stage } };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
            else if (Canvas.IsMouseCaptured) { e.Handled = true; return; }
            else if (e.Key == Key.Enter && cancel.IsKeyboardFocused) Close();
            else if ((e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None) ||
                (!privacy && Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.S or Key.C)) DialogResult = true;
            else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Z) Canvas.Undo();
            else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Y) Canvas.Redo();
            else return;
            e.Handled = true;
        };
    }
}
