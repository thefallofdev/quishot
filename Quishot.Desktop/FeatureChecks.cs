using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace Quishot.Desktop;

internal sealed partial class MainWindow
{
    private async Task CheckFeatures(IClassicDesktopStyleApplicationLifetime lifetime, string root, Action<bool, string> check)
    {
        async Task Proof(Window window, string name)
        {
            await Task.Delay(350);
            using var render = new RenderTargetBitmap(PixelSize.FromSize(window.Bounds.Size, 1), new Vector(96, 96));
            render.Render(window);
            render.Save(Path.Combine(root, name + ".png"), PngBitmapEncoderOptions.Default);
        }
        Hide();
        using var sample = new SKBitmap(1200, 640, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(sample);
        using var paint = new SKPaint { IsAntialias = true };
        canvas.Clear(new SKColor(30, 31, 40));
        paint.Color = new SKColor(52, 52, 64);
        canvas.DrawRoundRect(56, 54, 1088, 532, 24, 24, paint);
        using var type = SKTypeface.FromFamilyName(OperatingSystem.IsMacOS() ? "Helvetica Neue" : "Segoe UI", SKFontStyle.Bold);
        using var title = new SKFont(type, 58);
        using var body = new SKFont(type, 44);
        paint.Color = new SKColor(197, 183, 255);
        canvas.DrawText("Quishot workspace", 108, 170, SKTextAlign.Left, title, paint);
        paint.Color = SKColors.White;
        canvas.DrawText("Project   ORCHARD", 108, 300, SKTextAlign.Left, body, paint);
        canvas.DrawText("Private   SUNFLOWER", 108, 410, SKTextAlign.Left, body, paint);
        paint.Color = new SKColor(101, 219, 184);
        canvas.DrawText("Ready to share", 108, 520, SKTextAlign.Left, body, paint);
        using var original = Raster.Copy(sample);
        var raw = await LocalText.Read(original);
        check(raw.Contains("ORCHARD", StringComparison.OrdinalIgnoreCase) && raw.Contains("SUNFLOWER", StringComparison.OrdinalIgnoreCase),
            "Local OCR reads both lines before redaction");
        prefs.Privacy = true;
        var before = LocalText.Version();
        foreach (var textOnly in new[] { true, false })
        {
            var cancel = ReviewNew(Raster.Copy(sample), Scope.Region, textOnly);
            await Task.Delay(300);
            var review = lifetime.Windows.OfType<ReviewWindow>().Single();
            check(review.Ink.Tool == InkTool.Cover && review.AsText == textOnly, "Privacy opens on Cover");
            review.Close();
            check(!await cancel && last == null && saved == null && !Directory.Exists(folder) && LocalText.Version() == before,
                "Cancel leaves clipboard, recent capture and disk untouched");
        }
        var editor = new ReviewWindow(original, true, false, true);
        var task = editor.Review();
        await Task.Delay(300);
        var ink = editor.Ink;
        ink.Begin(new Point(704.25, 439.6));
        ink.End(new Point(293.1, 352.7));
        await Proof(editor, "privacy");
        ink.Undo();
        check(!ink.CanUndo && ink.CanRedo, "Undo removes the only cover");
        ink.Redo();
        editor.Submit();
        using var result = await task ?? throw new IOException("Missing reviewed screenshot");
        using var flattened = Raster.Read(result);
        check(result.PixelSize == original.PixelSize && flattened.GetPixel(293, 352) == SKColors.Black &&
            flattened.GetPixel(704, 439) == SKColors.Black && flattened.GetPixel(700, 350) == sample.GetPixel(700, 350),
            "Opaque cover rounds outward without resampling the screenshot");
        var safeText = await LocalText.Read(result);
        check(safeText.Contains("ORCHARD", StringComparison.OrdinalIgnoreCase) && !safeText.Contains("SUNFLOWER", StringComparison.OrdinalIgnoreCase),
            "Local OCR reads the reviewed pixels only");
        var edits = new ReviewWindow(result, false, false, true);
        var reviewed = edits.Review();
        await Task.Delay(200);
        void Mark(InkTool tool, Point a, Point b, bool right = false)
        {
            edits.Ink.Tool = tool;
            edits.Ink.Begin(a, right);
            edits.Ink.End(b);
        }
        Mark(InkTool.Arrow, new(900, 206), new(636, 267));
        Mark(InkTool.Arrow, new(90, 238), new(607, 324), true);
        Mark(InkTool.Step, new(74, 279), new(74, 279));
        Mark(InkTool.Step, new(74, 500), new(74, 500));
        Mark(InkTool.Pen, new(110, 545), new(436, 545));
        edits.Select(InkTool.Arrow);
        check(edits.Tools.Children.Count == 5 && edits.Colors.Children.Count == 5 &&
            edits.Tools.TranslatePoint(default, edits)!.Value.Y < edits.Viewport.TranslatePoint(default, edits)!.Value.Y,
            "Five tools and Auto plus four colors above the image");
        string copied = "";
        await edits.CopyReviewedText(value => { copied = value; return Task.CompletedTask; });
        check(edits.IsVisible && !reviewed.IsCompleted && edits.Ink.CanUndo &&
            copied.Contains("ORCHARD", StringComparison.OrdinalIgnoreCase) &&
            !copied.Contains("SUNFLOWER", StringComparison.OrdinalIgnoreCase), "Copy text keeps the reviewed image editable");
        edits.Select(InkTool.Arrow);
        await Proof(edits, "editor");
        edits.Submit();
        last = await reviewed;
        last!.Save(Path.Combine(root, "output.png"), PngBitmapEncoderOptions.Default);
        using var drawn = Raster.Read(last!);
        check(drawn.GetPixel(280, 542).Red < 30 && drawn.GetPixel(280, 545).Red > 220,
            "Automatic ink includes the contrasting outline");
        check(drawn.GetPixel(200, 545) != sample.GetPixel(200, 545) && drawn.GetPixel(200, 238) != sample.GetPixel(200, 238),
            "Pen and right-drag box appear in final pixels");
        var profile = new PreviewPreferences();
        var storage = Path.Combine(root, "colors");
        void Remember(string? color)
        {
            profile.AnnotationColor = color;
            check(profile.Save(storage), "Save color preference");
        }
        static void Click(Control button) => ((Button)button).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        var manual = new ReviewWindow(original, false, false, true, profile.AnnotationColor, Remember);
        var manualTask = manual.Review();
        await Task.Delay(250);
        check(manual.Ink.Paint == null, "New profile defaults to Auto");
        Click(manual.Colors.Children[1]);
        foreach (int tool in new[] { 0, 3, 1, 2, 4, 0 })
        {
            Click(manual.Tools.Children[tool]);
            check(manual.Ink.Paint is ISolidColorBrush brush && brush.Color == Color.Parse("#FF534B"), "Keep red across tool switches");
            int y = 80 + tool * 100;
            manual.Ink.Begin(new(100, y));
            manual.Ink.End(new(320, y + (tool is 1 or 4 ? 55 : 0)));
        }
        await Proof(manual, "manual");
        using var painted = manual.Ink.Flatten();
        using var pixels = Raster.Read(painted);
        var red = new SKColor(255, 83, 75);
        check(pixels.GetPixel(200, 80) == red && pixels.GetPixel(200, 180) == red &&
            pixels.GetPixel(200, 280) == red && pixels.GetPixel(109, 380) == red &&
            pixels.GetPixel(200, 500) == SKColors.Black, "Red arrow, box, pen and step with opaque black Cover");
        manual.Close();
        (await manualTask)?.Dispose();
        profile = PreviewPreferences.Load(storage, out _);
        var reopened = new ReviewWindow(original, false, false, true, profile.AnnotationColor, Remember);
        var next = reopened.Review();
        check(reopened.Ink.Paint is ISolidColorBrush restored && restored.Color == Color.Parse("#FF534B"), "Reload red in a new editor");
        Click(reopened.Colors.Children[0]);
        check(PreviewPreferences.Load(storage, out _).AnnotationColor == null, "Auto clears saved color");
        reopened.Close();
        (await next)?.Dispose();
        PinLast();
        PinLast();
        await Task.Delay(180);
        var pin = pins.First();
        await Proof(pin, "pin");
        var width = pin.Width;
        pin.ScaleTo(.5);
        check(pins.Count == 2 && pin.Width < width, "Independent floating pins resize");
        pin.ScaleTo(1);
        check(Math.Abs(pin.Width - width) < .1, "Pin reset restores its original size");
        foreach (var p in pins.ToArray()) p.Close();
        check(pins.Count == 0, "All pins released");
        Notify("Screenshot copied", true, true);
        await Proof(toast!, "confirmation");
        var panel = (Border)toast!.Content!;
        check(panel.Background is ISolidColorBrush panelBg && panelBg.Color == Color.FromRgb(0, 0, 0) &&
            panel.BorderBrush is ISolidColorBrush panelRim && panelRim.Color == Color.FromArgb(0x40, 255, 255, 255),
            "Confirmation uses pure Black surface and crisp white floating outline");
        foreach (var button in new[] { toast!.Text, toast.Details })
            check(button.IsVisible && button.Background is ISolidColorBrush fill && fill.Color == Color.FromRgb(0, 0, 0) &&
                button.BorderBrush is ISolidColorBrush edge && edge.Color == Color.FromArgb(0x2E, 255, 255, 255) &&
                button.Foreground is ISolidColorBrush foreground && foreground.Color.R > 235 && button.FontSize == 12.5 &&
                button.Padding == new Thickness(10, 0, 10, 0) && button.Bounds.Height == 28,
                $"{button.Content} uses the hairline Black popup style");
        toast!.Close();
        foreach (var action in new[] { BarAction.Text, BarAction.Brief })
        {
            BarAction? selected = null;
            var popup = new Confirmation("Screenshot copied", true, action == BarAction.Brief, value => selected = value);
            popup.Present();
            if (action == BarAction.Text)
            {
                await Proof(popup, "clipboard");
                check(!popup.Details.IsVisible, "Clipboard-only popup hides For agent");
            }
            var button = action == BarAction.Text ? popup.Text : popup.Details;
            button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            check(selected == action && !popup.IsVisible, $"{button.Content} dispatches and dismisses confirmation");
        }
        bool played = false;
        Notify("Recording copied", fileActions: true, playback: () => played = true);
        await Proof(toast!, "video");
        toast!.Play.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        check(played && toast == null, "Play dispatches the recording action and dismisses confirmation");
        var choices = new[] { new Candidate(1,1,0,0,400,240,"Calendar","Team schedule"),
            new Candidate(2,2,0,0,600,480,"Notes","Review notes"), new Candidate(3,3,0,0,700,500,"Terminal","Build output") };
        var apps = new ApplicationList(choices);
        var choosing = apps.Pick();
        await Proof(apps, "apps");
        apps.Accept(choices[1]);
        check(await choosing == choices[1], "App list returns the selected window identity");
        var plan = FramePlan.Map(new PixelRect(-100, 20, 200, 120),
            [new DisplayMap(1, new(-600, 0, 600, 320), new(1200, 640)), new DisplayMap(2, new(0, 0, 1200, 640), new(1200, 640))]);
        check(plan.Tiles[0].Source == new PixelRect(1000, 40, 200, 240) &&
            plan.Tiles[1].Source == new PixelRect(0, 20, 100, 120) && plan.Tiles[1].Destination == new PixelRect(200, 0, 200, 240),
            "Mixed density and negative origin source rectangles");
        using var right = new SKBitmap(1200, 640);
        right.Erase(SKColors.Green);
        using var green = Raster.Copy(right);
        using var composite = plan.Compose(id => id == 1 ? original : green);
        using var joined = Raster.Read(composite);
        check(joined.Width == 400 && joined.Height == 240 && joined.GetPixel(199, 50) == sample.GetPixel(1199, 90) &&
            joined.GetPixel(200, 50) == SKColors.Green, "Actual mixed density composition has no gap or overlap");
        check(LocalText.Version() == before && !Directory.Exists(folder), "Feature checks never publish the test screenshot");
        quitting = true;
    }
}
