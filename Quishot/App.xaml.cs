namespace Quishot;

public partial class App : Application
{
    private EventWaitHandle? activate;
    private RegisteredWaitHandle? waiter;
    private Controller? controller;
    internal bool TestMode { get; set; }

    public App() => Forms.Application.SetHighDpiMode(Forms.HighDpiMode.PerMonitorV2);

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (TestMode) return;
        bool background = e.Args.Contains("--tray", StringComparer.OrdinalIgnoreCase);
        activate = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Quishot.Show", out bool first);
        if (!first) { if (!background) activate.Set(); Shutdown(); return; }
        controller = new Controller(Settings.Load());
        waiter = ThreadPool.RegisterWaitForSingleObject(activate, (_, _) => Dispatcher.InvokeAsync(controller.Open), null, -1, false);
        if (!background) controller.Open();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        waiter?.Unregister(null);
        activate?.Dispose();
        controller?.Dispose();
        base.OnExit(e);
    }
}
