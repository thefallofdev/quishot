namespace Quishot;

public partial class App : Application
{
    private EventWaitHandle? activate;
    private RegisteredWaitHandle? waiter;
    private Controller? controller;
    private SessionLog? log;
    internal bool TestMode { get; set; }

    public App() => Forms.Application.SetHighDpiMode(Forms.HighDpiMode.PerMonitorV2);

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (TestMode) return;
        bool background = e.Args.Contains("--tray", StringComparer.OrdinalIgnoreCase);
        activate = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Quishot.Show", out bool first);
        if (!first) { if (!background) activate.Set(); Shutdown(); return; }
        // A second launch only reopens the bar. It must not replace the
        // running instance's log or report a misleading clean exit.
        log = new SessionLog(Settings.Root, background);
        DispatcherUnhandledException += (_, args) => log.Fault(args.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception error) log.Fault(error);
        };
        SessionEnding += (_, args) => log.Write($"windows-session-ending {args.ReasonSessionEnding}");
        controller = new Controller(Settings.Load(), log);
        waiter = ThreadPool.RegisterWaitForSingleObject(activate, (_, _) => Dispatcher.InvokeAsync(controller.Open), null, -1, false);
        if (!background) controller.Open();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        waiter?.Unregister(null);
        controller?.Dispose();
        base.OnExit(e);
        log?.Write($"exit-complete code={e.ApplicationExitCode}");
        activate?.Dispose();
    }
}
