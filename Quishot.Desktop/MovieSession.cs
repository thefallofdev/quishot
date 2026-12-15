using System.Diagnostics;
using Avalonia;

namespace Quishot.Desktop;

internal sealed record MovieTarget(Scope Scope, nint Display, PixelRect Bounds, Candidate? Window, string? InputId = null,
    Tile[]? Tiles = null, bool Demo = false, bool Smooth = false, RecordingQuality Quality = RecordingQuality.Standard);

// Native encoders own the file until they finish. Capture takes a file identity,
// so constructing it any earlier would invalidate the first export.
internal abstract class MovieSession(MovieTarget target, string path, bool narration) : IDisposable
{
    protected readonly MovieTarget Target = target;
    protected readonly string Path = path;
    protected readonly bool Narration = narration;
    protected readonly TaskCompletionSource<PixelSize> Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    protected readonly TaskCompletionSource Finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Stopwatch clock = new();
    private readonly List<Moment> marks = [];
    private PixelSize size;
    private bool stopping;
    public TimeSpan Elapsed => clock.Elapsed;
    public int Count => marks.Count;
    private double level;
    public double Level { get => Volatile.Read(ref level); protected set => Volatile.Write(ref level, value); }
    public bool Ended => Finished.Task.IsCompleted;

    protected abstract void Begin();
    protected virtual Task PrepareFrames() => Task.CompletedTask;
    protected abstract void End();
    protected abstract Task<TimeSpan?> Snapshot(string png);
    public abstract void Dispose();

    protected void Fail(string reason)
    {
        var error = new IOException(reason);
        if (!Ready.TrySetException(error)) Finished.TrySetException(error);
        else Finished.TrySetResult();
    }

    public async Task Start()
    {
        if (Target.Bounds.Width < 32 || Target.Bounds.Height < 32)
            throw new IOException("Select a larger area for video.");
        Begin();
        await PrepareFrames();
        size = await Ready.Task.WaitAsync(TimeSpan.FromSeconds(60));
        clock.Start();
    }

    public async Task Mark()
    {
        if (stopping || Ended) return;
        var time = Elapsed;
        var file = System.IO.Path.ChangeExtension(Path, null) + $" - {Count + 1:00}.png";
        if (File.Exists(file)) throw new IOException("The marked frame path is already in use.");
        time = await Snapshot(file) ?? time;
        var moment = new Moment(time, file);
        if (moment.Identity is not { Size: > 0 }) throw new IOException("The frame could not be saved.");
        marks.Add(moment);
    }

    public async Task<Capture> Stop()
    {
        if (!stopping && !Ended) End();
        stopping = true;
        clock.Stop();
        await Finished.Task.WaitAsync(TimeSpan.FromSeconds(25));
        var capture = new Capture(Path, Target.Scope, size.Width, size.Height, marks);
        if (capture.Identity is not { Size: > 0 }) throw new IOException("The video could not be finalized.");
        return capture;
    }
}
