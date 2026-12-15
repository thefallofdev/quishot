#if !WINDOWS
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;

namespace Quishot.Desktop;

internal sealed class NativeMovie(MovieTarget target, string path, bool narration) : MovieSession(target, path, narration)
{
    private delegate void MovieEvent(int token, int code, int width, int height);
    private static readonly MovieEvent Callback = OnEvent;
    private static int next;
    private static NativeMovie? current;
    private readonly int token = Interlocked.Increment(ref next);

    [DllImport(PlatformCapture.Library, EntryPoint = "quishot_start_movie")]
    private static extern void StartMovie(int token, [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        uint display, uint window, int pid, int x, int y, int width, int height, int microphone,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? inputId, int flags,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string layout, MovieEvent callback);
    [DllImport(PlatformCapture.Library, EntryPoint = "quishot_mark_movie")]
    private static extern void MarkMovie(int token, nint context, PlatformCapture.Receive receive);
    [DllImport(PlatformCapture.Library, EntryPoint = "quishot_stop_movie")]
    private static extern void StopMovie(int token);

    public static void Protect(Window panel, bool recording) { /* SCContentFilter excludes this app. */ }

    protected override void Begin()
    {
        current = this;
        var rect = Target.Bounds;
        StartMovie(token, Path, (uint)Target.Display, (uint)(Target.Window?.Id ?? 0), Target.Window?.Pid ?? 0,
            rect.X, rect.Y, rect.Width, rect.Height, Narration ? 1 : 0, Target.InputId,
            (Target.Demo ? 1 : 0) | (Target.Smooth ? 2 : 0) | (Target.Quality.Multiplier() << 2),
            System.Text.Json.JsonSerializer.Serialize((Target.Tiles ?? []).Select(t => new long[]
            {
                t.Display, t.Source.X, t.Source.Y, t.Source.Width, t.Source.Height, t.Destination.X,
                t.Destination.Y, t.Destination.Width, t.Destination.Height
            })),Callback);
    }

    private static void OnEvent(int token, int code, int width, int height)
    {
        if (current is not { } movie || movie.token != token) return;
        if (code == 7) { movie.Level = width / 100000d; return; }
        if (code == 0) movie.Ready.TrySetResult(new PixelSize(width, height));
        else if (code == 1 && movie.Ready.Task.IsCompletedSuccessfully) movie.Finished.TrySetResult();
        else movie.Fail(code switch
        {
            3 => "The selected window or display is unavailable.",
            4 => "Choose an available microphone and allow access in System Settings → Privacy & Security.",
            5 => "Allow screen recording in System Settings → Privacy & Security.",
            6 => "Video recording requires macOS 15 or newer.",
            8 => "Could not exclude the recording controls. Reopen Quishot and try again.",
            _ => "macOS could not complete the recording. Check the selected window and available disk space."
        });
    }

    protected override void End() => StopMovie(token);
    protected override async Task<TimeSpan?> Snapshot(string png)
    {
        var bytes = await PlatformCapture.Invoke(ctx => MarkMovie(token, ctx, PlatformCapture.Callback));
        if (bytes.Length < 16) throw new IOException("Missing video frame.");
        var pts = System.Buffers.Binary.BinaryPrimitives.ReadInt64LittleEndian(bytes);
        CaptureFile.WriteNew(png, bytes[8..]);
        return TimeSpan.FromTicks(pts);
    }

    public override void Dispose()
    {
        if (current != this) return;
        current = null;
        if (!Ended) End();
    }
}
#endif
