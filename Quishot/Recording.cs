using ScreenRecorderLib;
using System.Diagnostics;

namespace Quishot;

// The same window handle drives both stills and video. Never replace a failed
// window capture with a screen crop, which could include an overlapping app.
internal sealed class Recording : IDisposable
{
    private const int FramesPerSecond = 30;
    private readonly Recorder recorder;
    private readonly Target target;
    private readonly Func<PointI>? pointer;
    private readonly PointerHalo halo;
    private readonly PointerMotion? motion;
    private readonly int padding;
    private readonly Stopwatch watch = new();
    private readonly TaskCompletionSource finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly DispatcherTimer tracker = new() { Interval = TimeSpan.FromMilliseconds(16) };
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

    public Recording(Target target, string path, bool voice, string? microphone, Func<PointI>? pointer = null,
        bool demoBackground = false, bool smoothPointer = false, RecordingQuality quality = RecordingQuality.Standard)
    {
        this.target = target;
        this.pointer = pointer;
        if (target.Bounds.Width < 32 || target.Bounds.Height < 32)
            throw new InvalidOperationException("Choose a larger area for video.");
        var sources = Sources(target, !smoothPointer);
        var size = Recorder.GetOutputDimensionsForRecordingSources(sources).CombinedOutputSize;
        var w = (int)size.Width & ~1;
        var h = (int)size.Height & ~1;
        List<RecordingOverlayBase> layers = [];
        if (demoBackground && target.Handle != 0 && target.Scope is Scope.Window or Scope.App)
        {
            padding = Math.Clamp(Math.Min(w, h) / 8, 16, 128) & ~1;
            layers.Add(DemoBackdrop.Frame(sources, w, h, padding));
            w += padding * 2;
            h += padding * 2;
        }
        else sources.Add(WindowsRecording.TimingTile(w));
        if (smoothPointer)
        {
            motion = new PointerMotion();
            tracker.Interval = TimeSpan.FromMilliseconds(8);
        }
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
        halo = new PointerHalo(w, h, smoothPointer);
        layers.Add(halo.Layer);
        var previewScale = Math.Min(.5, 768d / Math.Max(w, h));
        recorder = Recorder.CreateRecorder(new RecorderOptions
        {
            SourceOptions = new SourceOptions { RecordingSources = sources },
            OutputOptions = new OutputOptions
            {
                RecorderMode = RecorderMode.Video,
                SourceRect = new ScreenRect(0, 0, w, h),
                OutputFrameSize = new ScreenSize(w, h),
                IsVideoFramePreviewEnabled = true,
                VideoFramePreviewSize = new ScreenSize(Math.Max(1, Math.Round(w * previewScale)), Math.Max(1, Math.Round(h * previewScale)))
            },
            AudioOptions = audio,
            VideoEncoderOptions = new VideoEncoderOptions
            {
                Framerate = FramesPerSecond,
                IsFixedFramerate = true,
                IsHardwareEncodingEnabled = true,
                IsMp4FastStartEnabled = true,
                Bitrate = quality.Bitrate(w, h),
                Encoder = new H264VideoEncoder { EncoderProfile = H264Profile.High, BitrateMode = H264BitrateControlMode.CBR }
            },
            SnapshotOptions = new SnapshotOptions { SnapshotFormat = ImageFormat.PNG },
            MouseOptions = new MouseOptions
            {
                IsMousePointerEnabled = !smoothPointer,
                // The built-in click painter has no pointer coordinates when
                // cursor capture is off. Color the centered ring instead.
                IsMouseClicksDetected = false
            },
            OverlayOptions = new OverLayOptions { Overlays = layers }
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
        recorder.OnFrameRecorded += (_, frame) =>
        {
            halo.Sample(recorder, frame.BitmapData);
            if (motion != null)
            {
                PointI? tip;
                int button;
                lock (motion) tip = motion.Frame(Elapsed.TotalSeconds, 1d / FramesPerSecond, out button);
                halo.MoveSmoothed(recorder, tip, button);
            }
            Interlocked.Exchange(ref afterFrame, null)?.Invoke();
        };
        if (voice) recorder.OnAudioPacketRecorded += (_, e) => Peak = e.AudioData?.Gain ?? 0;
        tracker.Tick += (_, _) => Follow();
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
        if (pointer == null) Native.MouseButtonDown();
        Follow();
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

    private void Follow()
    {
        if (stopping || Finished.IsCompleted) return;
        var point = pointer?.Invoke() ?? Forms.Cursor.Position;
        int button = pointer == null ? Native.MouseButtonDown() : 0;
        var frame = target.Current;
        if (target.Handle != 0 && (!Native.IsWindowVisible(target.Handle) || Native.IsIconic(target.Handle)))
        {
            Stop();
            return;
        }
        if (frame.Width <= 0 || frame.Height <= 0)
        {
            if (motion != null) { lock (motion) motion.Reset(); }
            else halo.Move(recorder, null, 0);
            return;
        }
        double scale = Math.Min((double)(Output.Width - 2 * padding) / frame.Width, (double)(Output.Height - 2 * padding) / frame.Height);
        PointI Map(int x, int y) => new((int)((x - frame.Left - frame.Width / 2d) * scale + Output.Width / 2d),
                                       (int)((y - frame.Top - frame.Height / 2d) * scale + Output.Height / 2d));
        var pixel = Map(point.X, point.Y);
        if (motion != null)
        {
            lock (motion)
            {
                if (frame.Contains(point)) motion.Sample(pixel, Elapsed.TotalSeconds, button);
                else
                {
                    var start = Map(frame.Left, frame.Top);
                    var end = Map(frame.Right, frame.Bottom);
                    motion.Leave(pixel, RectI.FromLTRB(start.X, start.Y, end.X, end.Y), Elapsed.TotalSeconds);
                }
            }
            return;
        }
        PointI? center = null;
        if (frame.Contains(point))
        {
            // An injected point has no associated Windows cursor.
            var offset = pointer == null ? halo.NativeCenter() : PointI.Empty;
            center = new PointI(pixel.X + (int)Math.Round(offset.X * scale), pixel.Y + (int)Math.Round(offset.Y * scale));
        }
        halo.Move(recorder, center, button);
    }

    public void Dispose()
    {
        Stop();
        recorder.Dispose();
    }
}
