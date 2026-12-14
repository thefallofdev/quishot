using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Quishot;

internal static partial class Checks
{
    private const string Sample = "Build failed\r\nCannot find module";

    private static Grid OcrContent(bool dark, double fontSize = 26, string content = Sample)
    {
        var text = new TextBlock
        {
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = fontSize,
            Text = content,
            Foreground = dark ? Brushes.White : Brushes.Black,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        return new Grid { Background = dark ? UI.Ink : Brushes.White, Children = { text } };
    }

    private static BitmapSource Raster(Grid grid, int width = 540, int height = 140)
    {
        grid.Measure(new Size(width, height));
        grid.Arrange(new Rect(0, 0, width, height));
        grid.UpdateLayout();
        var shot = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        shot.Render(grid);
        shot.Freeze();
        return shot;
    }

    private static async Task OcrChecks()
    {
        Directory.CreateDirectory(Settings.Root);
        var previous = new Settings { Edit = true, Folder = Path.Combine(Settings.Root, "Custom folder") };
        previous.Keys.Remove(Command.Text);
        previous.Keys.Remove(Command.Repeat);
        previous.Keys.Remove(Command.Export);
        previous.Keys.Remove(Command.EditLast);
        previous.Keys.Remove(Command.PinLast);
        previous.Keys[Command.Brief] = new Shortcut(ModifierKeys.Control | ModifierKeys.Shift, Key.D2);
        previous.Keys[Command.Screen] = new Shortcut(ModifierKeys.None, Key.None);
        previous.Save();
        var config = Path.Combine(Settings.Root, "settings.json");
        File.WriteAllText(config, File.ReadAllText(config).Replace("\"SaveScreenshots\":true,", ""));
        var migrated = Settings.Load();
        Assert(migrated.SaveScreenshots && !migrated.Privacy && migrated.RememberRegion && migrated.HighlightWindows && migrated.IncludeVideo &&
            migrated.Keys[Command.Repeat].Key == Key.None && migrated.Keys[Command.Export].Key == Key.None &&
            migrated.Keys[Command.EditLast].Key == Key.None && migrated.Keys[Command.PinLast].Key == Key.None,
            "Existing profiles gain capture defaults without assigning new hotkeys");
        Assert(migrated.Edit && migrated.Folder == previous.Folder && migrated.Keys[Command.Screen].Key == Key.None
            && migrated.Keys[Command.Brief] == previous.Keys[Command.Brief] && migrated.Keys[Command.Text].Key == Key.None,
            "Existing preferences, disabled shortcuts and custom Ctrl + Shift + 2 preserved");
        previous.Keys[Command.Brief] = new Settings().Keys[Command.Brief];
        previous.Save();
        Assert(Settings.Load().Keys[Command.Text].Key == Key.D2, "Upgrade assigns the available OCR shortcut");
        using var tray = Branding.TrayIcon();
        Assert(tray.Width == System.Windows.Forms.SystemInformation.SmallIconSize.Width &&
            Branding.WindowIcon.Decoder!.Frames.Count >= 6 && Branding.Wordmark.PixelWidth > 500, "Embedded tray artwork, taskbar icon sizes and settings wordmark");

        foreach (bool dark in new[] { true, false })
            foreach (int size in new[] { 14, 26 })
            {
                var image = Raster(OcrContent(dark, size));
                var result = await ScreenText.ReadAsync(image);
                Console.WriteLine($"Windows OCR ({size}px, dark={dark}) {result}");
                Assert(result == Sample, "Both lines recognized in order");
            }
        var blank = Raster(OcrContent(false, 20, ""));
        Assert(await ScreenText.ReadAsync(blank) == "", "Blank selection has no text");
        var canvas = new Markup(Raster(OcrContent(false)));
        canvas.Tool = Tool.Cover;
        canvas.Begin(new Point(0, 0));
        canvas.Move(new Point(540, 70));
        canvas.End();
        var after = await ScreenText.ReadAsync(canvas.Flatten());
        Console.WriteLine("With a cover: " + after);
        Assert(after == "Cannot find module", "Editor captures visible text only");
        var wide = Raster(OcrContent(true, 32), 10500, 200);
        Assert(await ScreenText.ReadAsync(wide) == Sample, "Selection wider than the OCR engine limit");
    }
}
