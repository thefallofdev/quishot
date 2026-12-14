using System.Diagnostics;

namespace Quishot;

// Keep just two launches. Never write exception messages, paths, window titles,
// input, capture details or clipboard data. No timer or background process.
internal sealed class SessionLog
{
    private readonly string path;
    private readonly Lock gate = new();
    private bool enabled;

    public SessionLog(string root, bool tray)
    {
        path = Path.Combine(root, "session.log");
        try
        {
            Directory.CreateDirectory(root);
            string previous = Path.Combine(root, "session.previous.log");
            bool incomplete = false;
            if (File.Exists(path))
            {
                File.Move(path, previous, true);
                incomplete = !File.ReadLines(previous).Any(line => line.Contains(" exit-complete "));
            }
            enabled = true;
            Write($"start {typeof(App).Assembly.GetName().Version} {(tray ? "tray" : "bar")}");
            if (incomplete) Write("previous session has no completed exit");
        }
        catch (Exception) { enabled = false; } // Diagnostics must never block startup.
    }

    public void Write(string entry)
    {
        lock (gate)
        {
            if (!enabled) return;
            try
            {
                File.AppendAllText(path, $"{DateTimeOffset.Now:O} pid={Environment.ProcessId} {entry}{Environment.NewLine}");
            }
            catch (Exception) { enabled = false; }
        }
    }

    public void Fault(Exception error)
    {
        try
        {
            var methods = new StackTrace(error, false).GetFrames().Select(frame => frame.GetMethod())
                .Where(m => m?.DeclaringType?.Assembly == typeof(App).Assembly).Take(8)
                .Select(m => $"{m!.DeclaringType!.Name}.{m.Name}");
            Write($"unhandled {error.GetType().Name} 0x{error.HResult:X8} {string.Join(" -> ", methods)}");
        }
        catch (Exception) { Write("unhandled exception"); }
    }
}
