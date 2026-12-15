#if WINDOWS
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using ScreenRecorderLib;

namespace Quishot.Desktop;

internal sealed class NativeMovie(MovieTarget target, string path, bool narration) : MovieSession(target, path, narration)
{
    private Recorder? recorder;
    private Action? afterFrame;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        internal int Length;
        internal int X, Y, Right, Bottom, WorkX, WorkY, WorkRight, WorkBottom, Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] internal string Device;
    }
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out int pid);
    [DllImport("user32.dll")]
    private static extern bool SetWindowDisplayAffinity(nint hwnd, uint affinity);
    [DllImport("user32.dll")]
    private static extern bool RedrawWindow(nint hwnd, nint rect, nint region, uint flags);

    public static void Protect(Window panel, bool recording)
    {
        if (!SetWindowDisplayAffinity(panel.TryGetPlatformHandle()!.Handle, recording ? 0x11u : 0) && recording)
            throw new IOException("Windows could not exclude the recording controls.");
    }

    protected override void Begin()
    {
        var sources = new List<RecordingSourceBase>();
        if (Target.Window is { } window)
        {
            if (GetWindowThreadProcessId((nint)window.Id, out var pid) == 0 || pid != window.Pid)
                throw new IOException("The selected window is no longer available.");
            sources.Add(new WindowRecordingSource((nint)window.Id) { IsCursorCaptureEnabled = true, IsBorderRequired = false });
        }
        else
        {
            foreach (var tile in Target.Tiles ?? [new Tile(Target.Display,Target.Bounds,new PixelRect(Target.Bounds.Size))])
            {
                var info = new MonitorInfo { Length = Marshal.SizeOf<MonitorInfo>() };
                if (!GetMonitorInfo((nint)tile.Display, ref info)) throw new IOException("The display was disconnected.");
                var r = tile.Source;
                var part = tile.Destination;
                sources.Add(new DisplayRecordingSource(info.Device)
                {
                    RecorderApi = RecorderApi.WindowsGraphicsCapture, IsCursorCaptureEnabled = true, IsBorderRequired = false,
                    Position = new ScreenPoint(part.X,part.Y),
                    SourceRect = new ScreenRect(r.X,r.Y,r.Width,r.Height),
                    OutputSize = new ScreenSize(part.Width,part.Height)
                });
            }
        }

        var output = Recorder.GetOutputDimensionsForRecordingSources(sources).CombinedOutputSize;
        int width = (int)output.Width & ~1, height = (int)output.Height & ~1;
        sources.Add(WindowsRecording.TimingTile(width));
        var audio = new AudioOptions { IsAudioEnabled = Narration, AudioSources = [] };
        if (Narration)
        {
            var input = Target.InputId == null ? CaptureAudioSource.Default :
                Recorder.GetSystemAudioCaptureDevices().Find(device => device.DeviceName == Target.InputId);
            audio.AudioSources.Add(input ?? throw new IOException("Choose an available microphone in Preferences."));
            audio.Bitrate = AudioBitrate.bitrate_128kbps;
            audio.Channels = AudioChannels.Stereo;
        }
        recorder = Recorder.CreateRecorder(new RecorderOptions
        {
            AudioOptions = audio,
            SourceOptions = new SourceOptions { RecordingSources = sources },
            OutputOptions = new OutputOptions
            {
                RecorderMode = RecorderMode.Video, OutputFrameSize = new ScreenSize(width, height),
                SourceRect = new ScreenRect(0, 0, width, height)
            },
            VideoEncoderOptions = new VideoEncoderOptions
            {
                Framerate = 30, IsFixedFramerate = true, IsHardwareEncodingEnabled = true, IsMp4FastStartEnabled = true,
                Bitrate = Target.Quality.Bitrate(width, height),
                Encoder = new H264VideoEncoder { EncoderProfile = H264Profile.High, BitrateMode = H264BitrateControlMode.CBR }
            },
            SnapshotOptions = new SnapshotOptions { SnapshotFormat = ImageFormat.PNG }
        });
        if (Narration) recorder.OnAudioPacketRecorded += (_, e) => Level = e.AudioData?.Gain ?? 0;
        recorder.OnStatusChanged += (_, e) =>
        {
            if (e.Status == RecorderStatus.Recording) Ready.TrySetResult(new PixelSize(width, height));
        };
        recorder.OnRecordingFailed += (_, _) => Fail("Recording failed. Check your input device and available disk space.");
        recorder.OnRecordingComplete += (_, _) => Finished.TrySetResult();
        recorder.OnFrameRecorded += (_, _) => Interlocked.Exchange(ref afterFrame, null)?.Invoke();
        recorder.Record(Path);
    }

    protected override void End() => recorder?.Stop();

    protected override async Task PrepareFrames()
    {
        if (Target.Window is not { } window) return;
        // Windows Graphics Capture consumes the initial frame to size its
        // buffers. Static windows need a fresh paint even under another app.
        for (int i = 0; i < 12 && !Ready.Task.IsCompleted; i++)
        {
            await Task.WhenAny(Ready.Task, Task.Delay(60));
            RedrawWindow((nint)window.Id, 0, 0, 0x81);
        }
        if (Ready.Task.IsCompletedSuccessfully) RedrawWindow((nint)window.Id, 0, 0, 0x81);
    }

    protected override async Task<TimeSpan?> Snapshot(string png)
    {
        var saved = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Take the snapshot on the encoder's frame callback, never during a GPU draw.
        Interlocked.Exchange(ref afterFrame, () =>
        {
            try { saved.TrySetResult(recorder!.TakeSnapshot(png)); }
            catch { saved.TrySetResult(false); }
        });
        try
        {
            if (await Task.WhenAny(saved.Task, Finished.Task).WaitAsync(TimeSpan.FromSeconds(5)) != saved.Task || !await saved.Task)
                throw new IOException("Could not mark that frame.");
        }
        finally { Interlocked.Exchange(ref afterFrame, null); }
        return null;
    }

    public override void Dispose() => recorder?.Dispose();
}
#endif
