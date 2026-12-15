using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Quishot;

internal static partial class Checks
{
    private static async Task ColorChecks()
    {
        static void Click(Window window, string name) =>
            Descendants(window).OfType<Button>().Single(b => b.ToolTip?.ToString()?.StartsWith(name, StringComparison.Ordinal) == true)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var image = Raster(new Grid { Background = Brushes.White }, 840, 570);
        Editor Open() => new Editor(image, new System.Drawing.Rectangle(0, 0, 1440, 900), settings: Settings.Load());
        var editor = Open();
        await ShowPanel(editor);
        Assert(editor.Canvas.Paint == null, "Auto by default");
        Click(editor, "Annotation color #FF534B");
        string[] tools = ["Arrow", "Rectangle", "Freehand", "Numbered step", "Cover area"];
        foreach (int tool in new[] { 0, 3, 1, 2, 4, 0 })
        {
            Click(editor, tools[tool]);
            int y = 80 + tool * 100;
            editor.Canvas.Begin(new Point(100, y));
            editor.Canvas.Move(new Point(320, y + (tool is 1 or 4 ? 55 : 0)));
            editor.Canvas.End();
        }
        var result = editor.Canvas.Flatten();
        Assert(Pixel(result, 200, 80) == 0xff534b && Pixel(result, 200, 180) == 0xff534b &&
            Pixel(result, 200, 280) == 0xff534b && Pixel(result, 109, 380) == 0xff534b &&
            Pixel(result, 200, 500) == 0, "Red arrow, box, pen, step and black Cover");
        editor.Close();
        editor = Open();
        await ShowPanel(editor);
        Assert(editor.Canvas.Paint is SolidColorBrush brush && brush.Color == Color.FromRgb(255,83,75), "Reload red");
        Click(editor, "Choose a contrasting");
        Assert(Settings.Load().AnnotationColor == null, "Remember Auto");
        editor.Close();
        bool copied = false, details = false;
        var screenshot = new Feedback("Screenshot copied", () => details = true, () => {}, () => copied = true, () => {}, () => {});
        await ShowPanel(screenshot);
        await Proof(screenshot, "option-b-screenshot");
        var actions = Descendants(screenshot).OfType<Button>().Where(b => b.Content is "Copy text" or "For agent").ToArray();
        Assert(actions.Length == 2 && actions.All(b => b.Background is SolidColorBrush fill &&
            fill.Color == Color.FromRgb(65,65,70) && b.Foreground is SolidColorBrush text && text.Color.R > 235 &&
            b.FontSize == 14 && b.FontWeight == FontWeights.Normal && b.Padding == new Thickness(11,0,11,3) &&
            b.ActualHeight == 32 && b.TranslatePoint(new Point(b.ActualWidth, 0), screenshot).X <= screenshot.ActualWidth),
            "Copy text and For agent use matching charcoal buttons");
        Click(screenshot, "Copy text");
        Click(screenshot, "Copy the path");
        Assert(copied && details, "Both popup actions dispatch");
        screenshot.Close();
        var clipboard = new Feedback("Screenshot copied", copyText: () => {}, edit: () => {}, pin: () => {});
        await ShowPanel(clipboard);
        await Proof(clipboard, "option-b-clipboard");
        clipboard.Close();
        bool played = false;
        var feedback = new Feedback("Recording copied", () => {}, () => {}, play: () => played = true);
        await ShowPanel(feedback);
        await Proof(feedback, "recording-confirmation");
        Click(feedback, "Play recording");
        Assert(played, "Play recording");
        feedback.Close();
        Console.WriteLine("Windows editor colors, reload, Auto and Play passed");
    }
}
