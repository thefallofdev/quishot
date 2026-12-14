#if WINDOWS
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace Quishot.Desktop;

internal static class PlatformCapture
{
    private delegate bool Visit(nint hwnd, nint state);
    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds { internal int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint hwnd, int flags);
    [DllImport("user32.dll")]
    private static extern nint MonitorFromPoint(PixelPoint point, int flags);
    public static nint DisplayAt(PixelPoint point) => MonitorFromPoint(point, 0);
    [DllImport("user32.dll")]
    private static extern bool EnumWindows(Visit visit, nint state);
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out int pid);
    [DllImport("user32.dll", EntryPoint = "GetWindowTextLengthW")]
    private static extern int TitleLength(nint hwnd);
    [DllImport("user32.dll", EntryPoint = "GetWindowTextW", CharSet = CharSet.Unicode)]
    private static extern int ReadTitle(nint hwnd, System.Text.StringBuilder title, int size);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
    private static extern int GetFrame(nint hwnd, int attribute, out Bounds bounds, int size);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
    private static extern int GetCloaked(nint hwnd, int attribute, out int cloaked, int size);

    public static nint Display(Window owner) => MonitorFromWindow(owner.TryGetPlatformHandle()!.Handle, 2);

    public static Task<Candidate[]> Windows(nint display, Screen screen, PixelSize size)
    {
        var windows = new List<Candidate>();
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd) || TitleLength(hwnd) == 0 ||
                GetCloaked(hwnd, 14, out var cloaked, 4) != 0 || cloaked != 0 ||
                GetFrame(hwnd, 9, out var frame, 16) != 0) return true;
            GetWindowThreadProcessId(hwnd, out var pid);
            var name = "Application";
            try { using var process = System.Diagnostics.Process.GetProcessById(pid); name = process.ProcessName; }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
            var title = new System.Text.StringBuilder(512);
            ReadTitle(hwnd, title, title.Capacity);
            var candidate = new Candidate(hwnd, pid, frame.Left - screen.Bounds.X, frame.Top - screen.Bounds.Y,
                frame.Right - frame.Left, frame.Bottom - frame.Top, name, title.ToString());
            if (candidate.Width > 1 && candidate.Height > 1 &&
                candidate.Bounds.Intersects(new PixelRect(size))) windows.Add(candidate);
            return true;
        }, 0);
        return Task.FromResult(windows.ToArray());
    }

    public static async Task<Bitmap> Take(nint display, Candidate? window = null)
    {
        var handle = window == null ? display : (nint)window.Id;
        if (window != null && (GetWindowThreadProcessId(handle, out var pid) == 0 || pid != window.Pid ||
            IsIconic(handle) || !IsWindowVisible(handle))) throw new IOException("The selected window is unavailable.");
        var frame = await WindowsFrame.Take(handle, window == null);
        var pin = GCHandle.Alloc(frame.Pixels, GCHandleType.Pinned);
        try
        {
            return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Opaque, pin.AddrOfPinnedObject(),
                new PixelSize(frame.Width, frame.Height), new Vector(96, 96), frame.Width * 4);
        }
        finally { pin.Free(); }
    }
}
#endif
