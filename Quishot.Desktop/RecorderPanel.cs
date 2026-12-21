using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace Quishot.Desktop;

internal sealed partial class MainWindow
{
    private bool video;
    private TimeSpan lastSignal, markedUntil;
    private void RecordingLayout(bool active, bool voice = false)
    {
        Width = active ? (voice ? 350 : 237) : 414;
        PanelFrame.Padding = active ? new Avalonia.Thickness(0, 9) : new Avalonia.Thickness(14, 14, 14, 15);
        PanelFrame.CornerRadius = new Avalonia.CornerRadius(active ? ThemeTokens.RadiusCompact : ThemeTokens.RadiusPanel);
        Meter.IsVisible = active && voice;
        Setup.IsVisible = !active;
        RecordingBar.IsVisible = active;
        MarkLabel.Text = "Mark";
        markedUntil = TimeSpan.Zero;
    }
    private NativeMovie? movie;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(200) };

    private void InitializeRecorder()
    {
        timer.Tick += async (_, _) =>
        {
            if (movie == null) return;
            var elapsed = movie.Elapsed;
            Elapsed.Text = $"{(int)elapsed.TotalMinutes:00}:{elapsed.Seconds:00}";
            if (movie.Elapsed >= markedUntil) MarkLabel.Text = "Mark";
            if (Meter.IsVisible)
            {
                if (movie.Level > .0001) lastSignal = movie.Elapsed;
                LevelBar.Width = Math.Clamp(Math.Sqrt(movie.Level) * 115, 0, 86);
                RefreshMarks();
            }
            if (!busy && movie.Ended) await Run(FinishMovie);
        };
    }

    private void ScreenshotMode(object? sender, RoutedEventArgs e)
    {
        Mode(false);
        Select(photoScope);
    }
    private void MovieMode(object? sender, RoutedEventArgs e)
    {
        Mode(true);
        if (shell != null) Select(prefs.RecordScope);
    }

    private void Mode(bool record)
    {
        video = record;
        PhotoTab.Classes.Set("selected", !record);
        MovieTab.Classes.Set("selected", record);
        Mic.IsVisible = record;
        ActionText.Text = record ? "Record" : "Capture";
        SyncTools();
        Notice.IsVisible = false;
    }

    private void RefreshMarks()
    {
        string input = Mic.IsChecked == true ? "Mic on" : "Mic off";
        bool silent = Meter.IsVisible && movie!.Elapsed - lastSignal > TimeSpan.FromSeconds(3);
        if (silent) input = "No mic signal";
        MarkCount.Foreground = Avalonia.Media.SolidColorBrush.Parse(silent ? ThemeTokens.Red : ThemeTokens.Muted);
        MarkCount.Text = input;
    }

    private async Task StartMovie(MovieTarget target)
    {
        if (checkingPattern && target.Window?.Pid != Environment.ProcessId)
            throw new IOException("Refusing to record anything outside the test window.");
        var pending = new NativeMovie(target, Capture.NewPath(folder, "mp4"), Mic.IsChecked == true);
        try
        {
            NativeMovie.Protect(this, true);
            await pending.Start();
        }
        catch
        {
            pending.Dispose();
            NativeMovie.Protect(this, false);
            throw;
        }
        movie = pending;
        RecordingLayout(true, Mic.IsChecked == true);
        lastSignal = TimeSpan.Zero;
        LevelBar.Width = 0;

        Topmost = true;
        Elapsed.Text = "00:00";
        RefreshMarks();
        timer.Start();
    }

    private async void MarkMoment(object? sender, RoutedEventArgs e) => await Run(AddMark);
    private async Task AddMark()
    {
        if (movie == null) return;
        await movie.Mark();
        markedUntil = movie.Elapsed + TimeSpan.FromSeconds(1.4);
        MarkLabel.Text = $"#{movie.Count}";
        RefreshMarks();
    }

    private async void StopRecording(object? sender, RoutedEventArgs e) => await Run(FinishMovie);

    private async Task FinishMovie()
    {
        if (movie == null) return;
        palette?.Close();
        timer.Stop();
        Elapsed.Text = "Saving…";
        Capture output;
        try { output = await movie.Stop(); }
        finally
        {
            movie.Dispose();
            movie = null;
            Topmost = false;
            NativeMovie.Protect(this, false);
            RecordingLayout(false);
        }

        saved = output;
        recordThumbnail?.Dispose();
        recordThumbnail = null;
        Thumbnail.Source = null;
        CopyLast.IsVisible = false;
        Export.Content = "Export for agent";
        Recent.IsVisible = Brief.IsEnabled = true;
        var count = output.Marks!.Count;
        IncludeVideo.IsVisible = count > 0;
        MovieIcon.IsVisible = count == 0;
        Result.Text = "Video saved";
        Dimensions.Text = $"{output.Width} × {output.Height}  ·  {count} {(count == 1 ? "mark" : "marks")}";
        if (count > 0)
        {
            output.SaveBrief();
            using var stream = File.OpenRead(output.Marks[^1].Path);
            CaptureFile.Verify(stream, output.Marks[^1].Identity);
            recordThumbnail = new Bitmap(stream);
            Thumbnail.Source = recordThumbnail;
        }
        if (!checkingPattern && !quitting) await CopyMovie(output);
    }
}
