using static Quishot.UI;

namespace Quishot;

internal sealed class PinnedScreenshot : PanelWindow
{
    private readonly BitmapSource image;
    private double scale;
    private const int Frame = Shadow * 2 + 2;

    public PinnedScreenshot(BitmapSource image) : base("Pinned screenshot", 100, 70, ThemeTokens.RadiusCompact)
    {
        this.image = image;
        var picture = new Border
        {
            Background = new ImageBrush(image) { Stretch = Stretch.Uniform },
            CornerRadius = new CornerRadius(ThemeTokens.RadiusCompact - 1),
            Cursor = Cursors.SizeAll
        };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        var close = IconButton("close", "Close pin   Esc", Close);
        close.Background = Color(ThemeTokens.PinCloseBg);
        close.BorderBrush = GhostBorder;
        close.Foreground = White;
        close.Resources["ButtonRadius"] = new CornerRadius(ThemeTokens.RadiusRow);
        close.Margin = new Thickness(7);
        close.Width = 28;
        close.Height = 28;
        close.MinHeight = 28;
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.VerticalAlignment = VerticalAlignment.Top;
        close.Opacity = 0;
        Body.Child = new Grid { Children = { picture, close } };
        void UpdateClose() => close.Opacity = IsMouseOver || close.IsKeyboardFocused ? 1 : 0;
        MouseEnter += (_, _) => UpdateClose();
        MouseLeave += (_, _) => UpdateClose();
        close.IsKeyboardFocusedChanged += (_, _) => UpdateClose();

        SourceInitialized += (_, _) => Native.SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, 0x11);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; Close(); }
        };
        PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount != 2 || close.IsMouseOver) return;
            e.Handled = true;
            Resize(null);
        };
        MouseWheel += (_, e) =>
        {
            e.Handled = true;
            Resize(scale * Math.Pow(1.12, e.Delta / 120d));
        };
    }

    public void Open(RectI area, int index)
    {
        // Negotiate DPI on the destination monitor before measuring the image.
        Native.Place(this, area);
        SizeFor(area, null);
        double offset = index % 6 * .055;
        Present(area, .43 + offset, .43 + offset);
        ShowActivated = false; // Restoring after a capture must not steal focus.
    }

    private void SizeFor(RectI area, double? requested)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        double width = area.Width / dpi.DpiScaleX - Frame;
        double height = area.Height / dpi.DpiScaleY - Frame;
        double fit = Math.Min(width / image.PixelWidth, height / image.PixelHeight);
        double initial = Math.Min(1 / dpi.DpiScaleX, fit * .62);
        double minimum = Math.Min(initial, 112d / Math.Max(image.PixelWidth, image.PixelHeight));
        scale = Math.Clamp(requested ?? initial, minimum, Math.Max(minimum, fit));
        Width = Frame + Math.Max(54, Math.Round(image.PixelWidth * scale));
        Height = Frame + Math.Max(48, Math.Round(image.PixelHeight * scale));
    }

    private void Resize(double? requested)
    {
        // Keep the same part of the image under the pointer while zooming.
        var anchor = Mouse.GetPosition(this);
        var cursor = Forms.Cursor.Position;
        var area = Forms.Screen.FromPoint(cursor).WorkingArea;
        var dpi = VisualTreeHelper.GetDpi(this);
        double u = (anchor.X - Frame / 2) / (Width - Frame);
        double v = (anchor.Y - Frame / 2) / (Height - Frame);
        SizeFor(area, requested);
        int w = (int)Math.Round(Width * dpi.DpiScaleX), h = (int)Math.Round(Height * dpi.DpiScaleY);
        int x = cursor.X - (int)Math.Round((u * (Width - Frame) + Frame / 2) * dpi.DpiScaleX);
        int y = cursor.Y - (int)Math.Round((v * (Height - Frame) + Frame / 2) * dpi.DpiScaleY);
        Native.SetWindowPos(new WindowInteropHelper(this).Handle, -1,
            Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - w)),
            Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - h)), w, h, 0x10);
    }
}
