#if !WINDOWS
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Quishot.Desktop;

internal static class PlatformCapture
{
    internal const string Library = "libQuishotCapture.dylib";
    internal delegate void Receive(nint context, nint data, int length, int error);
    internal static readonly Receive Callback = Complete;

    [DllImport(Library, EntryPoint = "quishot_display")]
    private static extern nint DisplayId();
    [DllImport(Library, EntryPoint = "quishot_display_at")]
    private static extern nint At(int x, int y);
    public static nint DisplayAt(PixelPoint point) => At(point.X, point.Y);
    [DllImport(Library, EntryPoint = "quishot_present_picker")]
    internal static extern void PresentPicker(uint display);
    [DllImport(Library, EntryPoint = "quishot_raise_quick")]
    internal static extern void RaiseQuick();
    [DllImport(Library, EntryPoint = "quishot_capture")]
    private static extern void Capture(uint display, uint window, int pid, nint context, Receive callback);
    [DllImport(Library, EntryPoint = "quishot_windows")]
    private static extern void Enumerate(uint display, int width, int height, nint context, Receive callback);

    public static nint Display(Window owner) => DisplayId();

    private delegate void ReceiveFrame(nint context, nint pixels, int width, int height, int error);
    private static readonly ReceiveFrame FrameCallback = CompleteFrame;
    [DllImport(Library, EntryPoint = "quishot_display_frame")]
    private static extern void DisplayFrame(uint display, int excludeSelf, nint context, ReceiveFrame callback);

    private static void CompleteFrame(nint context, nint pixels, int width, int height, int error)
    {
        var handle = GCHandle.FromIntPtr(context);
        var task = (TaskCompletionSource<Bitmap>)handle.Target!;
        handle.Free();
        try
        {
            if (error != 0 || pixels == 0) throw Failure(error);
            var frame = new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Premul, pixels,
                new PixelSize(width, height), new Vector(96, 96), checked(width * 4));
            if (!task.TrySetResult(frame)) frame.Dispose();
        }
        catch (Exception ex) { task.TrySetException(ex); }
    }

    internal static async Task<Bitmap> TakeDisplay(nint display, bool excludeSelf)
    {
        var task = new TaskCompletionSource<Bitmap>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handle = GCHandle.Alloc(task);
        try { DisplayFrame((uint)display, excludeSelf ? 1 : 0, GCHandle.ToIntPtr(handle), FrameCallback); }
        catch { handle.Free(); throw; }
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        using var registration = timeout.Token.Register(() => task.TrySetException(new TimeoutException()));
        return await task.Task;
    }

    // The borrowed Swift buffer is valid only for the duration of this callback.
    private static void Complete(nint context, nint data, int length, int error)
    {
        var handle = GCHandle.FromIntPtr(context);
        var task = (TaskCompletionSource<byte[]>)handle.Target!;
        handle.Free();
        if (error != 0)
        {
            task.TrySetException(Failure(error));
            return;
        }
        var result = new byte[length];
        if (length != 0) Marshal.Copy(data, result, 0, length);
        task.TrySetResult(result);
    }

    private static IOException Failure(int error) => new(error switch
    {
        2 => "The window or display is no longer available.",
        3 => "Allow screen recording in System Settings → Privacy & Security, then reopen Quishot.",
        7 => "Couldn’t recognize text. Try a smaller area.",
        6 => "No video frame is ready. Try marking again.",
        _ => "macOS could not capture this selection."
    });

    internal static Task<byte[]> Invoke(Action<nint> call)
    {
        var task = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handle = GCHandle.Alloc(task);
        try { call(GCHandle.ToIntPtr(handle)); }
        catch { handle.Free(); throw; }
        return task.Task.WaitAsync(TimeSpan.FromSeconds(45));
    }

    public static async Task<Candidate[]> Windows(nint display, Screen screen, PixelSize size)
    {
        var bytes = await Invoke(ctx => Enumerate((uint)display, size.Width, size.Height, ctx, Callback));
        return JsonSerializer.Deserialize<Candidate[]>(bytes) ?? [];
    }

    public static async Task<Bitmap> Take(nint display, Candidate? window = null)
    {
        if (window == null) return await TakeDisplay(display, false);
        var png = await Invoke(ctx => Capture((uint)display, (uint)window.Id, window.Pid, ctx, Callback));
        return new Bitmap(new MemoryStream(png));
    }
}
#endif
