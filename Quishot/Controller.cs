using System.Diagnostics;

namespace Quishot;

internal sealed class Controller : IDisposable
{
    private readonly Settings prefs;
    private readonly SessionLog log;
    private readonly CaptureBar bar;
    private readonly ReleaseCheck updates = ReleaseCheck.ForApp(typeof(App).Assembly, Settings.Root, "QuishotSetup.exe");
    private readonly DispatcherTimer updateTimer = new() { Interval = TimeSpan.FromMinutes(15) };
    private readonly Hotkeys hotkeys;
    private readonly Forms.NotifyIcon tray;
    private readonly Drawing.Icon icon;
    private Preferences? settings;
    private Feedback? toast;
    private Editor? editor;
    private QuickMenu? menu;
    private TrayMenu? trayMenu;
    private Capture? last;
    private Screenshot? lastScreenshot;
    private readonly List<PinnedScreenshot> pins = [];
    private bool clipboardOnly;
    private sealed record Screenshot(Target Target, BitmapSource Image, string? File)
    {
        // The last screenshot can be reopened long after the original save.
        // A moved, deleted or externally edited PNG no longer belongs to us.
        public Capture? Saved { get; } = File == null ? null :
            new Capture(File, Target.Scope, Image.PixelWidth, Image.PixelHeight);
        public bool CanUpdate => Saved?.Current == true;
    }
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
        prefs.SaveFailed += () => Notice("Settings couldn’t be saved. Changes apply until you quit.");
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
        updateTimer.Tick += (_, _) => CheckWhenIdle();
        updateTimer.Start();
        CheckWhenIdle();
    }

    private async void CheckWhenIdle()
    {
        if (prefs.AutomaticUpdates && !busy && recording == null && !quitting) await CheckUpdates(false);
    }

    private async Task<ReleaseResult> CheckUpdates(bool manual)
    {
        var result = await updates.Check(manual);
        if (!quitting && (manual || prefs.AutomaticUpdates) && (!result.Failed || result.Tag != null)) bar.ShowUpdate(result);
        return result;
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

    private void Options() => Options(bar.IsVisible);

    private void Options(bool restoreBar)
    {
        if (busy || recording != null || quitting || menu != null) return;
        if (settings != null) { settings.Activate(); return; }
        toast?.Close();
        bar.Hide();
        settings = new Preferences(prefs, hotkeys, () => Quit("settings"), () => region = null, () => CheckUpdates(true));
        settings.Closed += (_, _) =>
        {
            settings = null;
            TrayLabel();
            if (restoreBar && !quitting) Open();
        };
        settings.Present(Here);
    }

    private void Folder()
    {
        try
        {
            Directory.CreateDirectory(prefs.Folder);
            var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            Process.Start(new ProcessStartInfo(explorer) { ArgumentList = { prefs.Folder }, UseShellExecute = false });
        }
        catch (Exception e) { Error(e); }
    }

    private void Notice(string text, bool withActions = false, Screenshot? screenshot = null, Capture? video = null)
    {
        toast?.Close();
        toast = new Feedback(text, withActions ? CopyBrief : null, withActions ? Folder : null,
            screenshot == null ? null : () => CopyScreenshotText(screenshot.Image),
            screenshot == null ? null : () => Reopen(screenshot),
            screenshot == null ? null : () => Pin(screenshot),
            video == null ? null : () =>
            {
                toast?.Close();
                if (!video.OpenVideo()) Notice("Could not open this recording. Check the saved file.");
            });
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

    private void NoFile() => Notice(clipboardOnly
        ? "Clipboard only. Paste the screenshot directly."
        : "Take a screenshot or record a clip first.");

    private async void CopyBrief()
    {
        if (last == null) { NoFile(); return; }
        try
        {
            if (!last.Current) { Notice("This capture was moved, changed or deleted."); return; }
            await Clip.Text(last.Brief());
            Notice("Capture details copied for your agent.");
        }
        catch (Exception e) { Error(e); }
    }

    private async void Export()
    {
        if (last is not { } capture) { NoFile(); return; }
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

    private void Repeat(FrozenDesktop? frozen = null)
    {
        if (!prefs.RememberRegion) { Notice("Enable Remember last region in Settings."); return; }
        if (region is not { } previous) { Notice("Take a region screenshot first."); return; }
        if (previous.Displays != Displays)
        {
            region = null;
            Notice("Displays changed. Select a new region.");
            return;
        }
        Begin(Scope.Region, false, true, repeat: previous.Bounds, frozen: frozen);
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
            case Command.EditLast:
            case Command.PinLast:
                if (lastScreenshot == null) { Notice("Take a screenshot first."); break; }
                if (command == Command.EditLast) Reopen(lastScreenshot);
                else Pin(lastScreenshot);
                break;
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
        // The quick menu temporarily hides the bar before Settings can open.
        bool restoreBar = bar.IsVisible;
        bar.Hide();
        var active = recording != null;
        var actions = QuickMenu.Actions(active, prefs.RememberRegion);
        var quick = new QuickMenu(actions, active || lastChoice == null ? 0 : actions.IndexOf(lastChoice));
        menu = quick;
        FrozenDesktop? frozen = null;
        Window? backdrop = null;
        Choice? choice;
        try
        {
            if (!active)
            {
                foreach (var pin in pins) pin.Hide();
                Native.DwmFlush();
                frozen = new FrozenDesktop();
                backdrop = frozen.Backdrop();
                backdrop.Show();
            }
            choice = quick.Pick();
        }
        catch (Exception e) { Error(e); return; }
        finally
        {
            menu = null;
            backdrop?.Close();
            if (!active && !quitting) foreach (var pin in pins) pin.Show();
        }
        if (choice == null) return;
        // One-off utilities leave the last capture choice selected.
        if (choice == QuickMenu.SettingsItem) { Options(restoreBar); return; }
        if (!active && choice.Action is not (Command.EditLast or Command.PinLast)) lastChoice = choice;
        if (active)
        {
            Native.DwmFlush();
            if (choice.Icon == "mark") Mark();
            else recording?.Stop();
        }
        else if (choice.Action == Command.Repeat) Repeat(frozen);
        else if (choice.Action == Command.Text) Begin(Scope.Region, false, true, textOnly: true, frozen: frozen);
        else if (choice.Action is Command action) Handle(action);
        else if (choice.Scope is Scope scope)
        {
            Begin(scope, choice.Record, true, frozen: !choice.Record && scope is Scope.Region or Scope.Screen ? frozen : null);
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

    private async void Begin(Scope scope, bool video, bool immediateScreen, bool textOnly = false, RectI? repeat = null,
        FrozenDesktop? frozen = null)
    {
        if (busy || recording != null || quitting) return;
        busy = true;
        toast?.Close();
        bar.Hide();
        var pointer = frozen?.Pointer ?? Forms.Cursor.Position;
        try
        {
            // Also hide pins during capture on machines where Windows can't
            // exclude a transparent window from screen grabs.
            foreach (var pin in pins) pin.Hide();
            if (frozen == null)
            {
                await Dispatcher.Yield(DispatcherPriority.Background);
                Native.DwmFlush();
            }
            else frozen.Validate();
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
                var picker = new Picker(scope, textOnly, prefs.HighlightWindows, frozen: frozen);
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
                bitmap ??= target.Handle == 0 ? frozen?.Crop(target.Bounds) ?? Native.Pixels(target.Bounds) : await WindowShot.Take(target);
                frozen = null;
                var displays = scope == Scope.Region && !textOnly ? Displays : null;
                // Before confirmation the unredacted bitmap stays in memory only.
                // OCR uses the same review gate, even when invoked by shortcut.
                if (prefs.Privacy)
                {
                    bitmap = Review(target, bitmap, textOnly, out _, privacy: true, save: prefs.SaveScreenshots);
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
        finally
        {
            busy = false;
            if (quitting) Application.Current.Shutdown();
            else foreach (var pin in pins) pin.Show();
        }
    }

    private BitmapSource? Review(Target target, BitmapSource bitmap, bool textOnly, out bool copiedText, bool privacy, bool save)
    {
        var area = Forms.Screen.FromRectangle(target.Bounds).WorkingArea;
        editor = new Editor(bitmap, area, privacy, textOnly, save, prefs);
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
        // Even if the save folder is unavailable, Edit and Pin must reference
        // the confirmed pixels, never the previous capture.
        var shot = new Screenshot(target, bitmap, null);
        Remember(shot);
        var copy = Clip.Image(bitmap);
        if (prefs.SaveScreenshots)
        {
            var file = Capture.NewPath(prefs.Folder, "png");
            await Task.Run(() => CaptureFile.WriteNew(file, Capture.Png(bitmap)));
            shot = new Screenshot(target, bitmap, file);
            Remember(shot);
        }
        // A busy clipboard must not prevent an enabled disk save.
        await copy;
        if (prefs.Edit && !prefs.Privacy) await Edit(shot);
        else Confirm(shot);
    }

    private void Remember(Screenshot shot)
    {
        lastScreenshot = shot;
        clipboardOnly = shot.File == null;
        last = shot.Saved;
        bar.CanCopy = last != null;
    }

    private void Confirm(Screenshot shot) => Notice("Screenshot copied", shot.File != null, shot);

    private void Pin(Screenshot shot)
    {
        if (busy || quitting || recording != null || settings != null) return;
        toast?.Close();
        bar.Hide();
        var pin = new PinnedScreenshot(shot.Image);
        pin.Closed += (_, _) => pins.Remove(pin);
        pin.Open(Here, pins.Count);
        pins.Add(pin);
    }

    private async void Reopen(Screenshot shot)
    {
        if (busy || quitting || recording != null || settings != null) return;
        busy = true;
        toast?.Close();
        bar.Hide();
        try { await Edit(shot, reopened: true); }
        catch (Exception e) { Error(e); }
        finally { busy = false; }
    }

    private async Task Edit(Screenshot shot, bool reopened = false)
    {
        var file = prefs.SaveScreenshots && shot.CanUpdate ? shot.File : null;
        var edited = Review(shot.Target, shot.Image, false, out var copiedText, privacy: false, save: file != null);
        if (edited == null)
        {
            if (!copiedText && !reopened) Confirm(shot);
            return;
        }
        if (file != null)
        {
            var replacement = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await Task.Run(() => CaptureFile.WriteNew(replacement, Capture.Png(edited)));
                if (shot.CanUpdate) File.Replace(replacement, file, null);
                else file = null;
            }
            finally { File.Delete(replacement); }
        }
        var updated = new Screenshot(shot.Target, edited, file);
        Remember(updated);
        await Clip.Image(edited);
        Confirm(updated);
    }

    private async Task Record(Target target)
    {
        var path = Capture.NewPath(prefs.Folder, "mp4");
        using var session = new Recording(target, path, prefs.Voice, prefs.Mic,
            demoBackground: prefs.DemoBackground, smoothPointer: prefs.SmoothPointer, quality: prefs.Quality);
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
            last = session.Output with { Identity = CaptureFile.Read(path) };
            clipboardOnly = false;
            bar.CanCopy = true;
            last.SaveBrief();
            await Clip.File(path);
            if (!quitting) Notice("Recording copied", true, video: last);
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
        updateTimer.Stop();
        bar.Quitting = true;
        hotkeys.Dispose();
        tray.Visible = false;
        tray.Dispose();
        icon.Dispose();
    }
}
