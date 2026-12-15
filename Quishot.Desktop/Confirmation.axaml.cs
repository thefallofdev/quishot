using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
namespace Quishot.Desktop;

internal sealed partial class Confirmation : Window
{
    internal Confirmation(string message, bool shot, bool saved, Action<BarAction> run, Action? play = null)
    {
        InitializeComponent();
        Message.Text = message;
        Check.IsVisible = shot || saved;
        if (shot || saved)
        {
            Message.FontSize = 14;
            Message.FontWeight = Avalonia.Media.FontWeight.Normal;
            Message.Margin = new Thickness(6, 0, 4, 4);
        }
        Message.MaxWidth = saved ? 173 : shot ? 150 : 270;
        Edit.IsVisible = Pin.IsVisible = Text.IsVisible = shot;
        Details.IsVisible = Files.IsVisible = saved;
        void Bind(Button button, BarAction action) => button.Click += (_, _) => { Close(); run(action); };
        Bind(Edit, BarAction.Edit);
        Bind(Pin, BarAction.Pin);
        Bind(Text, BarAction.Text);
        Bind(Details, BarAction.Brief);
        Play.IsVisible = play != null;
        Play.Click += (_, _) => { Close(); play?.Invoke(); };
        Bind(Files, BarAction.Files);
        Dismiss.Click += (_, _) => Close();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        timer.Tick += (_, _) => Close();
        Opened += (_, _) => timer.Start();
        PointerEntered += (_, _) => timer.Stop();
        PointerExited += (_, _) => { if (IsVisible) timer.Start(); };
        Closed += (_, _) => timer.Stop();
    }
    internal void Present()
    {
        var screen = Screens.ScreenFromPoint(NativeShell.CursorPosition()) ?? Screens.Primary!;
        var area = screen.WorkingArea;
        double scale = OperatingSystem.IsMacOS() ? 1 : screen.Scaling;
        Width = Edit.IsVisible ? (Details.IsVisible ? 478 : 370) : Play.IsVisible ? 387 : Details.IsVisible ? 354 : 372;
        Position = new PixelPoint(area.X + (area.Width - (int)(Width * scale)) / 2,
            area.Bottom - (int)((60 + 36) * scale));
        Show();
    }
}
