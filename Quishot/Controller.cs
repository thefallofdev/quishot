using System.Diagnostics;

namespace Quishot;

internal sealed class Controller : IDisposable
{
    private readonly Settings prefs;
    private readonly SessionLog log;
    private readonly CaptureBar bar;
    private readonly Hotkeys hotkeys;
    private readonly Forms.NotifyIcon tray;
    private readonly Drawing.Icon icon;
    private Preferences? settings;
    private Feedback? toast;
    private Editor? editor;
    private QuickMenu? menu;
    private TrayMenu? trayMenu;
    private Capture? last;
    private Recording? recording;
    private RecordingBar? controls;
    private bool busy, quitting, exporting;
    private Choice? lastChoice;
    private (RectI Bounds, string Displays)? region;
    private static string Displays => string.Join("|", Forms.Screen.AllScreens
        .OrderBy(s => s.DeviceName).Select(s => $"{s.DeviceName} {s.Bounds}"));

    public Controller(Settings prefs, SessionLog log)
    {
        this.prefs = prefs;
        this.log = log;
        bar = new CaptureBar(prefs);
        hotkeys = new Hotkeys(bar, prefs);
        hotkeys.Invoked += Handle;
        bar.Requested += (scope, video) => Begin(scope, video, false);
        bar.OpenFolder += Folder;
        bar.OpenSettings += Options;
        bar.CopyBrief += CopyBrief;
        icon = Branding.TrayIcon();
        tray = new Forms.NotifyIcon { Icon = icon, Visible = true };
        tray.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) Open();
            if (e.Button == Forms.MouseButtons.Right) ShowTrayMenu();
        };
        TrayLabel();
    }

    private void ShowTrayMenu()
    {
        if (quitting || menu != null) return;
        trayMenu?.Close();
        trayMenu = new TrayMenu(prefs, recording != null, last != null);
        trayMenu.Closed += (_, _) => trayMenu = null;
        trayMenu.Selected += action =>
        {
            switch (action)
            {
                case TrayAction.Bar: Open(); break;
                case TrayAction.Quick: Handle(Command.Quick); break;
                case TrayAction.Stop: recording?.Stop(); break;
                case TrayAction.Brief: CopyBrief(); break;
                case TrayAction.Files: Folder(); break;
                case TrayAction.Settings: Options(); break;
                case TrayAction.Quit: Quit("tray"); break;
            }
        };
        trayMenu.ShowAt(Forms.Cursor.Position);
    }

    private void TrayLabel() => tray.Text = recording == null ? "Quishot   ·   " + prefs.Keys[Command.Quick] : "Quishot   ·   Recording";
    private static RectI Here => Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;

    public void Open()
    {
        if (recording != null) { controls?.Activate(); return; }
        if (settings != null) { settings.Activate(); return; }
        if (busy || quitting || menu != null) return;
        bar.Refresh();
        bar.Present(Here, .58);
        if (hotkeys.Failed.Count > 0) Notice("Shortcut unavailable. Change it in Settings.");
    }

    private void Options()
    {
        if (busy || recording != null || quitting || menu != null) return;
        if (settings != null) { settings.Activate(); return; }
        bar.Hide();
        settings = new Preferences(prefs, hotkeys, () => Quit("settings"), () => region = null);
        settings.Closed += (_, _) => { settings = null; TrayLabel(); if (!quitting) Open(); };
        settings.Present(Here);
    }

    private void Folder()
    {
        try
        {
            Directory.CreateDirectory(prefs.Folder);
            Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { prefs.Folder }, UseShellExecute = false });
        }
        catch (Exception e) { Error(e); }
    }

    private void Notice(string text, bool withActions = false, BitmapSource? screenshot = null)
    {
        toast?.Close();
        toast = new Feedback(text, withActions ? CopyBrief : null, withActions ? Folder : null,
            screenshot == null ? null : () => CopyScreenshotText(screenshot));
        toast.Closed += (_, _) => toast = null;
        toast.Present(Here, 1, 1);
    }

    private async void CopyScreenshotText(BitmapSource image)
    {
        if (busy || quitting || recording != null) return;
        busy = true;
        toast?.Close();
        try { Notice(await ScreenText.CopyAsync(image)); }
        catch (Exception error) { Error(error); }
        finally { busy = false; }
    }

    private void Error(Exception error)
    {
        if (quitting) return;
        Notice(error is System.Runtime.InteropServices.ExternalException ? "Windows could not complete the capture or clipboard operation." : error.Message);
    }

    private async void CopyBrief()
    {
        if (last == null) { Notice("Take a screenshot or record a clip first."); return; }
        try
        {
            if (!File.Exists(last.Path)) { Notice("This capture was moved or deleted."); return; }
            await Clip.Text(last.Brief());
            Notice("Capture details copied for your agent.");
        }
        catch (Exception e) { Error(e); }
    }

    private async void Export()
    {
        if (last is not { } capture) { Notice("Take a screenshot or record a clip first."); return; }
        busy = exporting = true;
        try
        {
            var before = ScreenText.GetClipboardSequenceNumber();
            Notice("Preparing agent ZIP…");
            var file = await Task.Run(() => AgentExport.Create(capture, prefs.Folder, prefs.IncludeVideo));
            bool copied = await Clip.IfCurrent(() => Clipboard.SetFileDropList(new() { file }),
                () => !quitting && ScreenText.GetClipboardSequenceNumber() == before);
            Notice(copied ? "Agent ZIP copied" : "ZIP saved. A newer copy was kept.");
        }
        catch (FileNotFoundException) { Notice("A capture or marked frame is missing."); }
        catch (Exception e) { Error(e); }
        finally { busy = exporting = false; if (quitting) Application.Current.Shutdown(); }
    }

    private void Repeat()
    {
        if (!prefs.RememberRegion) { Notice("Enable Remember last region in Settings."); return; }
        if (region is not { } previous) { Notice("Take a region screenshot first."); return; }
        if (previous.Displays != Displays)
        {
            region = null;
            Notice("Displays changed. Select a new region.");
            return;
        }
        Begin(Scope.Region, false, true, repeat: previous.Bounds);
    }

    private void Handle(Command command)
    {
        if (quitting) return;
        trayMenu?.Close();
        if (editor != null && command == Command.Text) { editor.CopyText(); return; }
        if (menu != null) { if (command == Command.Quick) menu.Close(); return; }
        if (busy || settings != null) return;
        if (command == Command.Quick) { Quick(); return; }
        if (recording != null)
        {
            if (command == Command.Mark) Mark();
            if (command == Command.Record) recording.Stop();
            return;
        }
        switch (command)
        {
            case Command.Brief: CopyBrief(); break;
            case Command.Repeat: Repeat(); break;
            case Command.Export: Export(); break;
            case Command.Record: Begin(prefs.RecordScope, true, true); break;
            case Command.Region: Begin(Scope.Region, false, true); break;
            case Command.Window: Begin(Scope.Window, false, true); break;
            case Command.Screen: Begin(Scope.Screen, false, true); break;
            case Command.Text: Begin(Scope.Region, false, true, textOnly: true); break;
        }
    }

    private void Quick()
    {
        toast?.Close();
        bar.Hide();
        var active = recording != null;
        var actions = QuickMenu.Actions(active, prefs.RememberRegion);
        var quick = new QuickMenu(actions, active || lastChoice == null ? 0 : actions.IndexOf(lastChoice));
        menu = quick;
        Choice? choice;
        try { choice = quick.Pick(); }
        finally { menu = null; }
        if (choice == null) return;
        if (!active) lastChoice = choice;
        if (active)
        {
            Native.DwmFlush();
            if (choice.Icon == "mark") Mark();
            else recording?.Stop();
        }
        else if (choice.Action is Command action) Handle(action);
        else if (choice.Scope is Scope scope)
        {
            Begin(scope, choice.Record, true);
        }
        else Open();
    }

    private Target? PickApp()
    {
        if (prefs.HighlightWindows)
        {
            var picker = new Picker(Scope.App);
            if (picker.ShowDialog() != true) return null;
            Native.DwmFlush();
            if (!picker.AppListRequested) return picker.Chosen;
        }

        // Enumerate only after the overlay has closed, and only on demand.
        var apps = QuickMenu.Apps();
        if (apps.Count == 0) { Notice("No app windows are available."); return null; }
        menu = new QuickMenu(apps, 0, true);
        try { return menu.Pick()?.Target; }
        finally { menu = null; }
    }

    private async void Begin(Scope scope, bool video, bool immediateScreen, bool textOnly = false, RectI? repeat = null)
    {
        if (busy || recording != null || quitting) return;
        busy = true;
        toast?.Close();
        bar.Hide();
        var pointer = Forms.Cursor.Position;
        try
        {
            await Dispatcher.Yield(DispatcherPriority.Background);
            Native.DwmFlush();
            Target target;
            BitmapSource? bitmap = null;
            if (repeat is RectI bounds) target = new Target(Scope.Region, bounds);
            else if (scope == Scope.App)
            {
                var selected = PickApp();
                if (selected == null) return;
                if (Native.IsIconic(selected.Handle))
                {
                    Native.ShowWindowAsync(selected.Handle, 9);
                    await Task.Delay(280);
                }
                target = selected with { Bounds = selected.Current };
            }
            else if (scope == Scope.Screen && (immediateScreen || Forms.Screen.AllScreens.Length == 1))
                target = Target.Monitor(pointer);
            else
            {
                var picker = new Picker(scope, textOnly, prefs.HighlightWindows);
                if (picker.ShowDialog() != true || picker.Chosen == null) return;
                target = picker.Chosen;
                if (!video && target.Handle == 0) bitmap = picker.Crop(target.Bounds);
                Native.DwmFlush();
            }
            target.Check();
            if (video)
            {
                if (target.Handle != 0) Native.SetForegroundWindow(target.Handle);
                await Record(target);
            }
            else
            {
                bitmap ??= target.Handle == 0 ? Native.Pixels(target.Bounds) : await WindowShot.Take(target);
                var displays = scope == Scope.Region && !textOnly ? Displays : null;
                // Before confirmation the unredacted bitmap stays in memory only.
                // OCR uses the same review gate, even when invoked by shortcut.
                if (prefs.Privacy)
                {
                    bitmap = Review(target, bitmap, textOnly, out _);
                    if (bitmap == null) return;
                }
                if (textOnly) Notice(await ScreenText.CopyAsync(bitmap));
                else
                {
                    await Snapshot(target, bitmap);
                    if (prefs.RememberRegion && displays != null) region = (target.Bounds, displays);
                }
            }
        }
        catch (Exception e) { Error(e); }
        finally { busy = false; if (quitting) Application.Current.Shutdown(); }
    }

    private BitmapSource? Review(Target target, BitmapSource bitmap, bool textOnly, out bool copiedText)
    {
        var area = Forms.Screen.FromRectangle(target.Bounds).WorkingArea;
        editor = new Editor(bitmap, area, prefs.Privacy, textOnly);
        try
        {
            Native.Place(editor, area);
            bool confirmed = editor.ShowDialog() == true;
            copiedText = editor.TextCopied;
            return confirmed ? editor.Canvas.Flatten() : null;
        }
        finally { editor = null; }
    }

    private async Task Snapshot(Target target, BitmapSource bitmap)
    {
        var clip = Clip.Image(bitmap);
        var file = Capture.NewPath(prefs.Folder, "png");
        var save = Task.Run(() => File.WriteAllBytes(file, Capture.Png(bitmap)));
        await save;
        last = new Capture(file, target.Scope, bitmap.PixelWidth, bitmap.PixelHeight);
        bar.CanCopy = true;
        await clip;
        if (prefs.Edit && !prefs.Privacy)
        {
            var edited = Review(target, bitmap, false, out var copiedText);
            if (edited != null)
            {
                bitmap = edited;
                var replacement = file + ".tmp";
                await Task.Run(() => File.WriteAllBytes(replacement, Capture.Png(bitmap)));
                File.Move(replacement, file, true);
                await Clip.Image(bitmap);
            }
            else if (copiedText) return;
        }
        Notice("Screenshot copied", true, bitmap);
    }

    private async Task Record(Target target)
    {
        var path = Capture.NewPath(prefs.Folder, "mp4");
        using var session = new Recording(target, path, prefs.Voice, prefs.Mic,
            demoBackground: prefs.DemoBackground, smoothPointer: prefs.SmoothPointer);
        recording = session;
        TrayLabel();
        try
        {
            await session.Start();
            controls = new RecordingBar(session, prefs, Mark, session.Stop);
            controls.Present(Forms.Screen.FromRectangle(target.Bounds).WorkingArea, .02);
            busy = false;
            await session.Finished;
            busy = true;
            if (!File.Exists(path) || new FileInfo(path).Length == 0) throw new IOException("Windows did not save any video frames.");
            last = session.Output;
            bar.CanCopy = true;
            last.SaveBrief();
            await Clip.File(path);
            if (!quitting) Notice("Recording copied", true);
        }
        finally
        {
            menu?.Close();
            controls?.Close();
            recording = null;
            controls = null;
            TrayLabel();
        }
    }

    private async void Mark()
    {
        try
        {
            if (recording is not { } session) return;
            await session.MarkAsync();
            if (session == recording) controls?.Marked(session.Output.Marks!.Count);
        }
        catch (Exception e) { Error(e); }
    }

    private void Quit(string source)
    {
        log.Write($"quit-requested {source}");
        quitting = true;
        bar.Quitting = true;
        if (recording != null) recording.Stop();
        else if (!exporting) Application.Current.Shutdown();
    }

    public void Dispose()
    {
        bar.Quitting = true;
        hotkeys.Dispose();
        tray.Visible = false;
        tray.Dispose();
        icon.Dispose();
    }
}
