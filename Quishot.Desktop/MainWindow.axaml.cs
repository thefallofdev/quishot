using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;

namespace Quishot.Desktop;

internal sealed partial class MainWindow : Window
{
    private static readonly Scope[] Modes = [Scope.Region, Scope.Window, Scope.App, Scope.Screen];
    private string folder = PreviewPreferences.DefaultFolder;
    private Scope mode, photoScope;
    private Bitmap? last;
    private Capture? saved;
    private bool busy;

    public MainWindow()
    {
        InitializeComponent();
        InitializeRecorder();
        foreach (var scope in Modes)
        {
            var button = new Button
            {
                Content = new StackPanel
                {
                    Spacing = 5,
                    Children = { new ScopeIcon(scope), new TextBlock { Text = scope.ToString(), HorizontalAlignment = HorizontalAlignment.Center } }
                }
            };
            AutomationProperties.SetName(button, scope.ToString());
            button.Classes.Add("choice");
            button.Click += (_, _) => Select(scope);
            Grid.SetColumn(button, Scopes.Children.Count);
            Scopes.Children.Add(button);
        }
        Select(Scope.Region);
        KeyDown += (_, e) =>
        {
            if (busy || movie != null) return;
            if (e.Key == Key.Escape) HidePanel();
            if (e.Key == Key.OemComma && e.KeyModifiers == (OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control))
            {
                ShowPreferences();
                e.Handled = true;
            }
            if (Welcome.IsVisible) return;
            if (e.Key is Key.Left or Key.Right)
            {
                int index = Array.IndexOf(Modes, mode) + (e.Key == Key.Right ? 1 : Modes.Length - 1);
                Select(Modes[index % Modes.Length]);
                e.Handled = true;
            }
        };
        Closing += (_, e) =>
        {
            if (quitting || e.CloseReason == WindowCloseReason.OSShutdown) return;
            if (busy || movie != null) { e.Cancel = true; return; }
            if (hasMenu && e.CloseReason == WindowCloseReason.WindowClosing)
            {
                e.Cancel = true;
                Hide();
            }
        };
        Closed += (_, _) => { last?.Dispose(); recordThumbnail?.Dispose(); };
    }

    private void Select(Scope scope)
    {
        mode = scope;
        if (!video) photoScope = scope;
        SyncTools();
        if (video && shell != null && prefs.RecordScope != scope)
        {
            prefs.RecordScope = scope;
            Persist();
        }
        for (int i = 0; i < Modes.Length; i++)
        {
            bool selected = Modes[i] == mode;
            var button = (Button)Scopes.Children[i];
            button.Classes.Set("selected", selected);
            ToolTip.SetTip(button, Modes[i] == Scope.App
                ? (prefs.Highlight ? "Click a window or press Tab for the app list" : "Choose from the app list")
                : (video ? "Record " : "Capture ") + Modes[i].ToString().ToLowerInvariant());
            var picture = (ScopeIcon)((StackPanel)button.Content!).Children[0];
            picture.Selected = selected;
            picture.InvalidateVisual();
        }
    }

    private void DragPanel(object? sender, PointerPressedEventArgs e)
    {
        if (!e.Handled && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e);
    }

    private void CloseBar(object? sender, RoutedEventArgs e) => HidePanel();

    private void OpenFolder(object? sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var app = OperatingSystem.IsMacOS() ? "/usr/bin/open" :
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            Process.Start(new ProcessStartInfo(app) { UseShellExecute = false, ArgumentList = { folder } });
        }
        catch { Warn("Could not open the captures folder."); }
    }

    private void Warn(string message)
    {
        Notice.Text = message;
        Notice.IsVisible = true;
    }

    private async Task Run(Func<Task> operation)
    {
        if (busy) return;
        busy = true;
        Notice.IsVisible = false;
        IsEnabled = false;
        RefreshMenu();
        try { await operation(); }
        catch (TimeoutException) { Warn("Capture timed out. Check your permissions and try again."); }
        catch (IOException ex) { Warn(ex.Message); }
        catch (UnauthorizedAccessException) { Warn("Allow access to your Pictures folder and try again."); }
        catch (Exception) { Warn("Unable to finish. Check capture and clipboard access, then try again."); }
        finally
        {
            busy = false;
            IsEnabled = true;
            RefreshMenu();
            if (Notice.IsVisible && !IsVisible) ShowPanel();
            var followUp = afterCapture;
            afterCapture = null;
            followUp?.Invoke();
        }
    }

    private async void BeginCapture(object? sender, RoutedEventArgs e)
    {
        UpdateOnboarding();
        if (!Welcome.IsVisible) await Run(CaptureSelection);
    }

    private Task CaptureSelection() => CaptureSelection(null, false);

    private async Task CaptureSelection(PixelPoint? pointer, bool repeat, bool textOnly = false, DesktopPick? frozen = null)
    {
        if (movie != null) return;
        var screen = (pointer is { } point ? Screens.ScreenFromPoint(point) : Screens.ScreenFromWindow(this))
            ?? throw new IOException("Select a connected display.");
        var showAgain = IsVisible && pointer == null;
        toast?.Close();
        foreach (var pin in pins) pin.Hide();
        Hide();
        try
        {
            // ScreenCaptureKit excludes Quishot at capture time, including the closing quick menu.
            if (!OperatingSystem.IsMacOS()) await Task.Delay(170);
            using var desktop = frozen ?? new DesktopPick();
            var direct = mode == Scope.Screen && (pointer != null || Screens.All.Count == 1);
            var screens = direct || checkingPattern ? new[] { screen } : Screens.All.ToArray();
            DisplayMap[] maps;
#if !WINDOWS
            if (video && mode == Scope.Region && !repeat && !checkingPattern)
            {
                if (!await desktop.PickRegion(screens, textOnly)) return;
                maps = desktop.Maps;
            }
            else
#endif
            {
                // Load before Pick activates the overlay. Reuse the exact desktop
                // shown under the quick menu, including popups that have since closed.
                if (frozen == null) await desktop.Load(screens, mode is Scope.Window or Scope.App, checkingPattern);
                else desktop.ValidateScreens(Screens.All);
                maps = desktop.Maps;
                if (repeat && (region == null || !maps.SequenceEqual(region.Value.Screens)))
                    throw new IOException("Capture a region first on the current displays.");
                var preset = repeat ? region!.Value.Plan : direct ? FramePlan.Map(screen.Bounds, maps) : null;
                if (!await desktop.Pick(mode, prefs.Highlight, textOnly, preset)) return;
            }
            var window = desktop.Window;
            var plan = desktop.Plan;
            if (video)
            {
                await Task.Delay(120);
                var bounds = window?.Bounds ?? (plan!.Tiles.Length == 1 ? plan.Tiles[0].Source : new PixelRect(plan.Size));
                await StartMovie(new MovieTarget(mode, desktop.Display, bounds, window, prefs.InputId,
                    plan?.Tiles, prefs.Demo && window != null, prefs.Smooth, prefs.Quality));
            }
            else
            {
                var image = window != null ? await PlatformCapture.Take(desktop.Display, window) : desktop.Compose();
                desktop.Dispose(); // Release the full display frames before showing an editor.
                if (await ReviewNew(image, mode, textOnly) && mode == Scope.Region && prefs.RememberRegion && !textOnly)
                    region = (plan!, maps);
            }
        }
        finally
        {
            foreach (var pin in pins) pin.Show();
            if (showAgain || movie != null || checkingPattern)
            {
                Show();
                Activate();
            }
        }
    }

    private Scope lastMode;
    private async Task Accept(Bitmap image, Scope scope, Action? onCopied)
    {
        if (checkingPattern && !HasPattern(image))
        {
            image.Dispose();
            throw new IOException("The test pattern was obscured. No image written.");
        }
        var previous = last;
        last = image;
        lastMode = scope;
        lastFile = saved = null;
        recordThumbnail?.Dispose();
        recordThumbnail = null;
        IncludeVideo.IsVisible = MovieIcon.IsVisible = false;
        CopyLast.IsVisible = true;
        Thumbnail.Source = image;
        previous?.Dispose();
        Dimensions.Text = $"{image.PixelSize.Width} × {image.PixelSize.Height} px";
        Result.Text = "Captured";
        Brief.IsEnabled = false;
        Export.Content = "Save PNG";
        Recent.IsVisible = true;
        // Publish the approved image immediately. A clipboard error must not
        // prevent a requested file save, and a slow save must not block paste.
        var copied = false;
        try
        {
            await Copy();
            copied = true;
        }
        finally
        {
            var save = prefs.SaveImages ? SavePng() : null;
            if (copied) onCopied?.Invoke();
            if (save != null)
            {
                try
                {
                    await save;
                    if (copied) Result.Text = "Saved and copied";
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    if (copied && onCopied != null && toast?.IsVisible == true)
                        Notify("Screenshot copied", true);
                    Warn("Could not save to Pictures. Use Save PNG to retry.");
                }
            }
        }
    }

    private async Task SavePng()
    {
        if (last == null) return;
        var image = last;
        var directory = folder;
        var scope = lastMode;
        // Give the encoder its own pixels. The pasteboard can request the
        // original image at any time, including while compression is running.
        using var pixels = Raster.Read(image);
        lastFile = saved = await Task.Run(() =>
        {
            var path = Capture.NewPath(directory, "png");
            using var view = pixels.PeekPixels();
            using var encoded = view.Encode(new SkiaSharp.SKPngEncoderOptions(SkiaSharp.SKPngEncoderFilterFlags.Sub, 1))
                ?? throw new IOException("Could not encode screenshot.");
            CaptureFile.WriteNew(path, encoded.ToArray());
            return new Capture(path, scope, pixels.Width, pixels.Height);
        });
        Result.Text = "Saved";
        Brief.IsEnabled = true;
        Export.Content = "Export for agent";
    }

    private IClipboard SystemClipboard => Clipboard ?? throw new IOException("Clipboard unavailable.");

    private async Task Copy()
    {
        if (last == null) return;
        await SystemClipboard.SetBitmapAsync(last);
        Result.Text = saved == null ? "Copied" : "Saved and copied";
    }

    private async void CopyImage(object? sender, RoutedEventArgs e) => await Run(Copy);

    private async void CopyBrief(object? sender, RoutedEventArgs e) => await Run(CopyDetails);
    private async Task CopyDetails()
    {
        if (saved?.Current != true) throw new IOException("This capture was moved, changed or deleted.");
        await SystemClipboard.SetTextAsync(saved.Brief());
        Result.Text = "Details copied";
    }

    private async void SaveOrExport(object? sender, RoutedEventArgs e) => await Run(ExportLast);

    private async Task ExportLast()
    {
        if (saved == null) { await SavePng(); return; }
        var include = saved.Marks is not { Count: > 0 } || IncludeVideo.IsChecked == true;
        var zip = await Task.Run(() => AgentExport.Create(saved, folder, include));
        Result.Text = "ZIP saved";
        using var file = await StorageProvider.TryGetFileFromPathAsync(zip);
        if (file == null) throw new IOException("Open captures to find the ZIP.");
        await SystemClipboard.SetFileAsync(file);
        Result.Text = "ZIP copied";
    }
}
