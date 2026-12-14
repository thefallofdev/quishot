using ScreenRecorderLib;
using System.Diagnostics;

namespace Quishot;

// The same window handle drives both stills and video. Never replace a failed
// window capture with a screen crop, which could include an overlapping app.
internal sealed class Recording : IDisposable
{
    private readonly Recorder recorder;
    private readonly Target target;
    private readonly ImageOverlay halo;
    private readonly Stopwatch watch = new();
    private readonly TaskCompletionSource finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly DispatcherTimer tracker = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private PointI? lastOffset;
    private Action? afterFrame;
    private bool stopping, marking;
    public Capture Output { get; }
    public Task Finished => finished.Task;
    public TimeSpan Elapsed => watch.Elapsed;
    public double Peak { get; private set; }

    public static List<RecordableAudioCaptureDevice> Mics() => Recorder.GetSystemAudioCaptureDevices();

    internal static List<RecordingSourceBase> Sources(Target target, bool cursor)
    {
        target.Check();
        if (target.Handle != 0)
            return [new WindowRecordingSource(target.Handle) { IsCursorCaptureEnabled = cursor, IsBorderRequired = false }];
        var sources = new List<RecordingSourceBase>();
        foreach (var screen in Forms.Screen.AllScreens)
        {
            var part = RectI.Intersect(screen.Bounds, target.Bounds);
            if (part.Width <= 0 || part.Height <= 0) continue;
            var origin = screen.Bounds.Location;
            sources.Add(new DisplayRecordingSource(screen.DeviceName)
            {
                RecorderApi = RecorderApi.WindowsGraphicsCapture,
                IsCursorCaptureEnabled = cursor,
                IsBorderRequired = false,
                Position = new ScreenPoint(part.Left - target.Bounds.Left, part.Top - target.Bounds.Top),
                SourceRect = new ScreenRect(part.X - origin.X, part.Y - origin.Y, part.Width, part.Height),
                OutputSize = new ScreenSize(part.Width, part.Height)
            });
        }
        if (sources.Count == 0) throw new InvalidOperationException("Select an area on a connected display.");
        return sources;
    }

    public Recording(Target target, string path, bool voice, string? microphone)
    {
        this.target = target;
        if (target.Bounds.Width < 32 || target.Bounds.Height < 32)
            throw new InvalidOperationException("Choose a larger area for video.");
        var sources = Sources(target, true);
        var size = Recorder.GetOutputDimensionsForRecordingSources(sources).CombinedOutputSize;
        var w = (int)size.Width & ~1;
        var h = (int)size.Height & ~1;
        Output = new Capture(path, target.Scope, w, h, []);
        var audio = new AudioOptions { IsAudioEnabled = voice, AudioSources = [] };
        if (voice)
        {
            var device = microphone == null ? CaptureAudioSource.Default : Mics().Find(m => m.DeviceName == microphone);
            if (device == null) throw new InvalidOperationException("Microphone unavailable. Check your input in Settings.");
            audio.AudioSources.Add(device);
            audio.Bitrate = AudioBitrate.bitrate_128kbps;
            audio.Channels = AudioChannels.Stereo;
        }
        halo = new ImageOverlay
        {
            AnchorPoint = Anchor.TopLeft,
            Offset = new ScreenSize(-80, -80),
            Size = new ScreenSize(64, 64),
            SourcePath = HaloImage()
        };
        recorder = Recorder.CreateRecorder(new RecorderOptions
        {
            SourceOptions = new SourceOptions { RecordingSources = sources },
            OutputOptions = new OutputOptions { RecorderMode = RecorderMode.Video, OutputFrameSize = new ScreenSize(w, h) },
            AudioOptions = audio,
            VideoEncoderOptions = new VideoEncoderOptions
            {
                Framerate = 30,
                IsFixedFramerate = true,
                IsHardwareEncodingEnabled = true,
                IsMp4FastStartEnabled = true,
                Bitrate = Math.Clamp((int)(w * (double)h * 4), 2_000_000, 32_000_000),
                Encoder = new H264VideoEncoder { EncoderProfile = H264Profile.High, BitrateMode = H264BitrateControlMode.CBR }
            },
            SnapshotOptions = new SnapshotOptions { SnapshotFormat = ImageFormat.PNG },
            MouseOptions = new MouseOptions
            {
                IsMousePointerEnabled = true,
                IsMouseClicksDetected = true,
                MouseClickDetectionRadius = 24,
                MouseClickDetectionDuration = 360,
                MouseLeftClickDetectionColor = "#FFA649",
                MouseRightClickDetectionColor = "#B8A0FF"
            },
            OverlayOptions = new OverLayOptions { Overlays = [halo] }
        });
        recorder.OnStatusChanged += (_, e) =>
        {
            if (e.Status == RecorderStatus.Recording) { watch.Start(); ready.TrySetResult(); }
        };
        recorder.OnRecordingFailed += (_, e) =>
        {
            var error = new InvalidOperationException(e.Error);
            ready.TrySetException(error);
            finished.TrySetException(error);
        };
        recorder.OnRecordingComplete += (_, _) => finished.TrySetResult();
        // TakeSnapshot draws the overlays again with the encoder's graphics
        // context. Run it between frames so the two draws can't race and
        // stretch the cursor highlight across the entire marked image.
        recorder.OnFrameRecorded += (_, _) => Interlocked.Exchange(ref afterFrame, null)?.Invoke();
        if (voice) recorder.OnAudioPacketRecorded += (_, e) => Peak = e.AudioData?.Gain ?? 0;
        tracker.Tick += (_, _) => Follow(Forms.Cursor.Position);
    }

    public async Task Start()
    {
        recorder.Record(Output.Path);
        // The recorder drops the first window frame while it sizes its frame
        // pool. Ask a static app for a fresh paint, even if it's behind another.
        if (target.Handle != 0)
        {
            for (int i = 0; i < 12 && !ready.Task.IsCompleted; i++)
            {
                await Task.WhenAny(ready.Task, Task.Delay(60));
                if (!ready.Task.IsCompleted) Native.RedrawWindow(target.Handle, 0, 0, 0x81);
            }
        }
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
        if (target.Handle != 0) Native.RedrawWindow(target.Handle, 0, 0, 0x81);
        Follow(Forms.Cursor.Position);
        tracker.Start();
    }

    public void Stop()
    {
        if (stopping) return;
        stopping = true;
        tracker.Stop();
        watch.Stop();
        if (!marking && !Finished.IsCompleted) recorder.Stop();
    }

    public async Task MarkAsync()
    {
        if (stopping || marking || Finished.IsCompleted) return;
        var moments = Output.Marks!;
        var png = Path.Combine(Path.GetDirectoryName(Output.Path)!, Path.GetFileNameWithoutExtension(Output.Path) + $" - {moments.Count + 1:00}.png");
        var time = Elapsed;
        var saved = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        marking = true;
        try
        {
            Interlocked.Exchange(ref afterFrame, () =>
            {
                try { saved.TrySetResult(recorder.TakeSnapshot(png)); }
                catch (Exception ex) { saved.TrySetException(ex); }
            });
            if (await Task.WhenAny(saved.Task, Finished).WaitAsync(TimeSpan.FromSeconds(5)) != saved.Task || !await saved.Task)
                throw new IOException("Could not save that frame. Try again in a moment.");
            moments.Add(new Moment(time, png));
        }
        finally
        {
            Interlocked.Exchange(ref afterFrame, null);
            marking = false;
            if (stopping && !Finished.IsCompleted) recorder.Stop();
        }
    }

    private static string HaloImage()
    {
        Directory.CreateDirectory(Settings.Root);
        var path = Path.Combine(Settings.Root, "pointer.png");
        using var image = new Drawing.Bitmap(64, 64);
        using var g = Drawing.Graphics.FromImage(image);
        g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var shade = new Drawing.Pen(Drawing.Color.FromArgb(162, 32, 21, 68), 6);
        using var rim = new Drawing.Pen(Drawing.Color.FromArgb(255, 192, 167, 255), 3);
        using var tint = new Drawing.SolidBrush(Drawing.Color.FromArgb(31, 167, 139, 255));
        g.FillEllipse(tint, 6, 6, 52, 52);
        g.DrawEllipse(shade, 6, 6, 52, 52);
        g.DrawEllipse(rim, 6, 6, 52, 52);
        image.Save(path, Drawing.Imaging.ImageFormat.Png);
        return path;
    }

    private void Follow(PointI point)
    {
        if (stopping || Finished.IsCompleted) return;
        var frame = target.Current;
        if (target.Handle != 0 && (!Native.IsWindowVisible(target.Handle) || Native.IsIconic(target.Handle)))
        {
            Stop();
            return;
        }
        var offset = new PointI(-80, -80);
        if (frame.Contains(point))
        {
            double scale = Math.Min((double)Output.Width / frame.Width, (double)Output.Height / frame.Height);
            offset = new PointI((int)((point.X - frame.Left - frame.Width / 2d) * scale + Output.Width / 2d) - 32,
                                (int)((point.Y - frame.Top - frame.Height / 2d) * scale + Output.Height / 2d) - 32);
        }
        if (lastOffset == offset) return;
        lastOffset = offset;
        halo.Offset = new ScreenSize(offset.X, offset.Y);
        recorder.GetDynamicOptionsBuilder().SetUpdatedOverlay(halo).Apply();
    }

    public void Dispose()
    {
        Stop();
        recorder.Dispose();
    }
}
