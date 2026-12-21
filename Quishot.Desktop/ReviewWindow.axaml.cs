using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Quishot.Desktop;

internal sealed partial class ReviewWindow : Window
{
    private readonly TaskCompletionSource<Bitmap?> result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal readonly InkSurface Ink;
    internal bool AsText { get; private set; }
    private readonly bool privacy;

    internal ReviewWindow(Bitmap image, bool privacy, bool textOnly, bool save, string? selectedColor = null, Action<string?>? remember = null)
    {
        InitializeComponent();
        this.privacy = privacy;
        AsText = textOnly;
        Ink = new InkSurface(image);
        Viewport.Child = Ink;
        SizeText.Text = $"{image.PixelSize.Width} × {image.PixelSize.Height}";
        if (privacy) Tip.Foreground = SolidColorBrush.Parse(ThemeTokens.Amber);
        Apply.Content = textOnly ? "Copy text" : save ? "Copy & save" : "Copy";
        TextActions.IsVisible = !privacy && !textOnly;
        string[] paths = [
            "M4 20 L20 4 M9 4 H20 V15",
            "M6 4 H18 Q21 4 21 7 V17 Q21 20 18 20 H6 Q3 20 3 17 V7 Q3 4 6 4Z",
            "M4 15 L16 3 Q17 2 18 3 L21 6 Q22 7 21 8 L9 20 L3 21Z M13 6 L18 11",
            "M22 12 A10 10 0 1 1 2 12 A10 10 0 1 1 22 12 M10 10 L12 8 V16",
            "M4 6 H20 V18 H4 Z M4 12 H20 M8 9 H16 M8 15 H16"
        ];
        foreach (var tool in Enum.GetValues<InkTool>())
        {
            var button = new Button { Tag = tool, Content = new Viewbox
            {
                Child = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(paths[(int)tool]) }
            }};
            button.Classes.Add("glyph");
            string label = tool == InkTool.Step ? "Numbered step" : tool.ToString();
            Avalonia.Automation.AutomationProperties.SetName(button, label);
            ToolTip.SetTip(button, label);
            button.Click += (_, _) => Select(tool);
            Tools.Children.Add(button);
        }
        var initial = AnnotationColors.Restore(selectedColor);
        foreach (var color in AnnotationColors.Swatches.Cast<string?>().Prepend(null))
        {
            var brush = color == null ? null : SolidColorBrush.Parse(color);
            var button = new Button();
            if (brush == null) { button.Content = "Auto"; button.Width = 47; button.Margin = new Thickness(0, 0, 3, 0); }
            else
            {
                button.Classes.Add("swatch");
                button.Content = new Border { Background = brush, CornerRadius = new CornerRadius(9), Width = 17, Height = 17, BorderThickness = new Thickness(2), Classes = { "dot" } };
                Avalonia.Automation.AutomationProperties.SetName(button, "Color " + color);
            }
            button.Click += (_, _) =>
            {
                Ink.Paint = brush;
                remember?.Invoke(color);
                foreach (var c in Colors.Children) c.Classes.Set("active", c == button);
            };
            if (color == initial) Ink.Paint = brush;
            button.Classes.Set("active", color == initial);
            Colors.Children.Add(button);
        }
        Ink.Changed += () => { revision++; Refresh(); ShowHint(); };
        Select(privacy ? InkTool.Cover : InkTool.Arrow);
        Refresh();
        Closed += (_, _) => { revision++; Ink.Release(); result.TrySetResult(null); };
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
    }
    private void Refresh() { Undo.IsEnabled = Ink.CanUndo; Redo.IsEnabled = Ink.CanRedo; }
    internal void Select(InkTool tool)
    {
        Ink.Tool = tool;
        foreach (var button in Tools.Children.OfType<Button>()) button.Classes.Set("active", Equals(button.Tag, tool));
        ShowHint();
    }
    private int revision;
    private void ShowHint() => Tip.Text = privacy
        ? (AsText ? "Review before OCR   ·   Only text will be copied" : "Privacy mode   ·   Nothing copied or saved yet")
        : $"Left {(Ink.Tool == InkTool.Step ? "click" : "drag")}   {Ink.Tool}       ·       Right drag   Box";

    internal Task<Bitmap?> Review()
    {
        if ((Screens.ScreenFromPoint(NativeShell.CursorPosition()) ?? Screens.Primary) is { } screen)
        {
            var area = screen.WorkingArea;
            var scale = OperatingSystem.IsMacOS() ? 1 : screen.Scaling;
            Width = Math.Min(Math.Max(680, Ink.Width + 34), Math.Min(1120, area.Width / scale * .8));
            Height = Math.Min(Math.Max(320, Ink.Height + 120), Math.Min(820, area.Height / scale * .79));
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint(area.X + (int)((area.Width - Width * scale) / 2), area.Y + (int)((area.Height - Height * scale) / 2));
        }
        NativeShell.Activate();
        Show();
        Activate();
        return result.Task;
    }
    private void OnKey(object? sender, KeyEventArgs e)
    {
        var mods = e.KeyModifiers;
        var command = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        if (e.Key == Key.Escape) Close();
        else if (e.Key == Key.Enter && mods == KeyModifiers.None && e.Source is not Button) Submit();
        else if (mods == command && e.Key == Key.Z) Ink.Undo();
        else if ((mods == (command | KeyModifiers.Shift) && e.Key == Key.Z) || (mods == command && e.Key == Key.Y)) Ink.Redo();
        else if (!privacy && mods == command && e.Key is Key.S or Key.C) Submit();
        else return;
        e.Handled = true;
    }
    private void Drag(object? sender, PointerPressedEventArgs e) { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e); }
    private void UndoMark(object? sender, RoutedEventArgs e) => Ink.Undo();
    private void RedoMark(object? sender, RoutedEventArgs e) => Ink.Redo();
    private void Discard(object? sender, RoutedEventArgs e) => Close();
    private async void ReadText(object? sender, RoutedEventArgs e) =>
        await CopyReviewedText(async text => await (Clipboard ?? throw new IOException()).SetTextAsync(text));

    internal async Task CopyReviewedText(Func<string, Task> publish)
    {
        if (privacy || !TextOnly.IsEnabled) return;
        var request = revision;
        TextOnly.IsEnabled = false;
        Tip.Text = "Reading text…";
        try
        {
            var before = LocalText.Version();
            using var image = Ink.Flatten();
            var text = await LocalText.Read(image);
            if (revision != request || !IsVisible) return;
            if (text.Length == 0) { Tip.Text = "No text found."; return; }
            if (LocalText.Version() != before) { Tip.Text = "Kept your newer clipboard item."; return; }
            await publish(text);
            if (revision == request) Tip.Text = "Text copied";
        }
        catch (Exception) { if (revision == request) Tip.Text = "Couldn’t copy text. Try again."; }
        finally { TextOnly.IsEnabled = true; }
    }
    private void Confirm(object? sender, RoutedEventArgs e) => Submit();
    internal void Submit()
    {
        if (result.Task.IsCompleted) return;
        try { result.TrySetResult(Ink.Flatten()); }
        catch (Exception) { result.TrySetException(new IOException("Couldn’t render the edited image.")); }
        Close();
    }
}
