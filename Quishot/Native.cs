using System.Runtime.InteropServices;

namespace Quishot;

internal static class Native
{
    internal const int HotKeyMessage = 0x0312;

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool RegisterHotKey(nint handle, int id, uint modifiers, uint key);
    [DllImport("user32.dll")]
    internal static extern bool UnregisterHotKey(nint handle, int id);
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int button);
    // Quishot normally has no keyboard focus during a demo. Read the two mouse
    // buttons directly, including quick taps between pointer samples.
    internal static int MouseButtonDown()
    {
        short left = GetAsyncKeyState(1), right = GetAsyncKeyState(2);
        return left != 0 ? 1 : right != 0 ? 2 : 0;
    }
    [DllImport("user32.dll")]
    internal static extern bool SetWindowDisplayAffinity(nint hwnd, uint affinity);
    [DllImport("user32.dll")]
    internal static extern bool SetWindowPos(nint hwnd, nint insertAfter, int left, int top, int width, int height, uint flags);
    [DllImport("user32.dll")]
    internal static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")]
    internal static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")]
    private static extern bool EnumWindows(WindowCallback callback, nint data);
    private delegate bool WindowCallback(nint hwnd, nint data);
    public static Dictionary<nint, int> WindowOrder()
    {
        var order = new Dictionary<nint, int>();
        EnumWindows((hwnd, _) => { order[hwnd] = order.Count; return true; }, 0);
        return order;
    }
    [DllImport("user32.dll")]
    internal static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")]
    internal static extern bool ShowWindowAsync(nint hwnd, int command);
    [DllImport("user32.dll")]
    internal static extern bool RedrawWindow(nint hwnd, nint rect, nint region, uint flags);
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint hwnd, out Bounds rect);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
    private static extern int GetFrame(nint hwnd, int attribute, out Bounds rect, int size);
    [DllImport("dwmapi.dll")]
    internal static extern int DwmFlush();
    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint handle);
    [DllImport("user32.dll")]
    private static extern nint GetDC(nint window);
    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool BitBlt(nint dst, int x, int y, int w, int h, nint src, int left, int top, uint operation);
    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds { public int Left, Top, Right, Bottom; }

    public static RectI Frame(nint handle)
    {
        if (GetFrame(handle, 9, out var b, 16) != 0 && !GetWindowRect(handle, out b)) return RectI.Empty;
        return RectI.FromLTRB(b.Left, b.Top, b.Right, b.Bottom);
    }

    public static BitmapSource Pixels(RectI bounds)
    {
        using var bmp = new Drawing.Bitmap(bounds.Width, bounds.Height, Drawing.Imaging.PixelFormat.Format32bppRgb);
        using (var graphics = Drawing.Graphics.FromImage(bmp))
        {
            var dst = graphics.GetHdc();
            var src = GetDC(0);
            try
            {
                // SRCCOPY | CAPTUREBLT includes layered windows and translucent menus.
                if (!BitBlt(dst, 0, 0, bounds.Width, bounds.Height, src, bounds.X, bounds.Y, 0x40CC0020))
                    throw new System.ComponentModel.Win32Exception();
            }
            finally { ReleaseDC(0, src); graphics.ReleaseHdc(dst); }
        }
        var handle = bmp.GetHbitmap();
        try
        {
            var source = Imaging.CreateBitmapSourceFromHBitmap(handle, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        finally { DeleteObject(handle); }
    }

    // WPF units are local to each monitor. Place popups in physical pixels after DPI negotiation.
    public static void Place(Window window, RectI area, double vertical = .5, double horizontal = .5)
    {
        var hwnd = new WindowInteropHelper(window).EnsureHandle();
        SetWindowPos(hwnd, 0, area.Left + area.Width / 2, area.Top + area.Height / 2, 0, 0, 0x15);
        var dpi = VisualTreeHelper.GetDpi(window);
        int w = (int)Math.Ceiling(window.Width * dpi.DpiScaleX);
        int h = (int)Math.Ceiling(window.Height * dpi.DpiScaleY);
        SetWindowPos(hwnd, 0, area.Left + (int)((area.Width - w) * horizontal),
            area.Top + (int)((area.Height - h) * vertical), w, h, 0x14);
    }
}

internal enum Scope { Region, Window, App, Screen }

internal record Target(Scope Scope, RectI Bounds, nint Handle = 0)
{
    public static Target Monitor(PointI point) => new(Scope.Screen, Forms.Screen.FromPoint(point).Bounds);
    public RectI Current => Handle == 0 ? Bounds : Native.Frame(Handle);
    public void Check()
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0 ||
            (Handle != 0 && (!Native.IsWindowVisible(Handle) || Native.IsIconic(Handle))))
            throw new InvalidOperationException("Keep the selected window open and restored.");
    }
}
