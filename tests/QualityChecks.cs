using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Quishot;
using Forms = System.Windows.Forms;

internal static partial class Checks
{
    private static async Task QualityChecks()
    {
        var prefs = Settings.Load();
        Assert(prefs.Quality == RecordingQuality.Standard, "Standard quality on first launch");
        foreach (var action in prefs.Keys.Keys.ToArray()) prefs.Keys[action] = new(0, System.Windows.Input.Key.None);
        using var keys = new Hotkeys(new Window(), prefs);
        var screen = Forms.Screen.AllScreens.FirstOrDefault(s => !s.Bounds.Contains(Forms.Cursor.Position)) ?? Forms.Screen.PrimaryScreen!;
        var options = new Preferences(prefs, keys, () => { });
        options.Present(screen.WorkingArea);
        options.SelectTab(0);
        await Task.Delay(250);
        foreach (var level in Enum.GetValues<RecordingQuality>())
        {
            var choice = Descendants(options).OfType<Button>().Single(b =>
                AutomationProperties.GetName(b) == $"{level} video quality");
            Assert(choice.IsVisible && choice.IsEnabled && choice.ActualWidth > 60, $"{level} option visible");
            choice.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Proof(options, "quality-" + level);
            Assert(Settings.Load().Quality == level && choice.Background == UI.Active &&
                Descendants(options).OfType<TextBlock>().Any(t => t.IsVisible && t.Text == level.Hint() &&
                    t.ActualWidth >= t.DesiredSize.Width), $"Selected and saved {level} video quality");
        }
        options.Close();

        // Use the same scrolling text in each recording. A mostly empty
        // window can encode far below the bitrate target at every setting.
        var transform = new TranslateTransform();
        var rows = new TextBlock
        {
            FontFamily = new FontFamily("Consolas"), FontSize = 15, Foreground = Brushes.WhiteSmoke,
            VerticalAlignment = VerticalAlignment.Top, RenderTransform = transform, Margin = new Thickness(20),
            Height = 2700, LineHeight = 22,
            Text = string.Join("\n", Enumerable.Range(0, 120).Select(i =>
                $"{i:000}   Recording {i * 1567:X6}     Small text and moving details     {i * 1937:D6}    " +
                $"Quishot  /  Window capture    Frame {i * 23:D4}    Sample {i * 119:D6}"))
        };
        var fixture = new Window
        {
            Title = "Quishot quality check", Width = 1102, Height = 782,
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false,
            Background = new SolidColorBrush(Color.FromRgb(18, 20, 27)),
            Content = new Canvas { ClipToBounds = true, Children = { rows } }
        };
        Native.Place(fixture, screen.WorkingArea);
        fixture.Show();
        try
        {
            await Task.Delay(250);
            var hwnd = new WindowInteropHelper(fixture).Handle;
            var target = new Target(Scope.Window, Native.Frame(hwnd), hwnd);
            long previous = 0;
            foreach (var level in Enum.GetValues<RecordingQuality>())
            {
                var path = Path.Combine(Dir, $"quality-{level}.mp4");
                File.Delete(path);
                transform.BeginAnimation(TranslateTransform.YProperty, null);
                await Task.Delay(160);
                using var recording = new Recording(target, path, false, null,
                    () => target.Bounds.Location + new System.Drawing.Size(550, 370),
                    demoBackground: true, smoothPointer: true, quality: level);
                await recording.Start();
                transform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -1540, TimeSpan.FromSeconds(3)));
                await Task.Delay(3200);
                recording.Stop();
                await recording.Finished.WaitAsync(TimeSpan.FromSeconds(10));
                Probe(path, false);
                var probe = new ProcessStartInfo("ffprobe") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
                foreach (var arg in new[] { "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=bit_rate", "-of", "csv=p=0", path })
                    probe.ArgumentList.Add(arg);
                using var result = Process.Start(probe)!;
                long rate = long.Parse(result.StandardOutput.ReadToEnd().Trim(), System.Globalization.CultureInfo.InvariantCulture);
                result.WaitForExit();
                Assert(result.ExitCode == 0 && recording.Output.Width == 1294 && recording.Output.Height == 974 &&
                    rate > previous * 1.2, $"{level} recorded at {rate:N0} bits/s with unchanged dimensions");
                previous = rate;
            }
        }
        finally { fixture.Close(); }
    }
}
