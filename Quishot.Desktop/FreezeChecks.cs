using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Media.Imaging;

namespace Quishot.Desktop;

internal sealed partial class MainWindow
{
    private async Task CheckFreeze(IClassicDesktopStyleApplicationLifetime lifetime, string output, Action<bool, string> check)
    {
        // ScreenCaptureKit excludes other instances of the same bundle as well.
        var helper = Environment.GetEnvironmentVariable("QUISHOT_TEST_POPUP");
        if (!OperatingSystem.IsMacOS() || !File.Exists(helper))
            throw new IOException("Set QUISHOT_TEST_POPUP to the compiled tools/PopupSource.swift fixture.");
        settingsRoot = Path.Combine(output, "settings");
        var profile = new PreviewPreferences { Folder = folder, Privacy = true };
        var mods = KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Shift;
        profile.Keys[BarAction.Quick] = new KeyBinding(mods, Key.F9);
        profile.Keys[BarAction.Region] = new KeyBinding(mods, Key.F10);
        profile.Keys[BarAction.Screen] = new KeyBinding(mods, Key.F11);
        check(profile.Save(settingsRoot), "Isolated shortcuts and privacy review");
        StartSession();
        HidePanel();
        var version = LocalText.Version();
        foreach (var (route, command, fullScreen) in new[]
        {
            ("direct", BarAction.Region, false), ("quick", BarAction.Quick, false),
            ("screen", BarAction.Quick, true), ("direct-screen", BarAction.Screen, true)
        })
        {
            using var source = Process.Start(new ProcessStartInfo(helper)
            {
                UseShellExecute = false, RedirectStandardOutput = true
            }) ?? throw new IOException("Missing popup process");
            try
            {
                var ready = await source.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8));
                check(ready == "ready", $"{route} popup active");
                await Task.Delay(420);
                var screen = Screens.ScreenFromPoint(NativeShell.CursorPosition())!;
                var display = PlatformCapture.DisplayAt(screen.Bounds.Center);
                using var reference = await PlatformCapture.Take(display);
                var windows = await PlatformCapture.Windows(display, screen, reference.PixelSize);
                var box = windows.First(w => w.Pid == source.Id).Bounds;
                var area = new PixelRect(box.X + box.Width / 10, box.Y + box.Height / 12, box.Width * 8 / 10, box.Height * 10 / 12);
                using var before = Selection.Crop(reference, area);
                check(IsPopup(before) && !source.HasExited, $"{route} source is visible before shortcut ({area}, {reference.PixelSize})");
                check(shell!.InvokeKey(keys!.Registration(command)), $"{route} native hotkey handler");
                if (command == BarAction.Quick)
                {
                    await WaitForPalette();
                    await source.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                    await Task.Delay(320);
                    check(palette?.IsActive == true, "Menu retains keyboard focus after popup closes");
                    using var visible = await PlatformCapture.Take(display);
                    using var behindMenu = Selection.Crop(visible, area);
                    check(IsPopup(behindMenu), "Frozen popup remains visible behind the menu");
                    if (fullScreen) for (int i = 0; i < 3; i++) palette!.Step(1);
                    palette!.AcceptCurrent();
                }
                if (!fullScreen)
                {
                    var picker = await Visible<Selection>();
                    await source.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                    check(picker.FrameReady, $"{route} selection starts with frozen pixels ({picker.Bounds}, {picker.Position})");
                    Point Local(int x, int y) => new(x * picker.Bounds.Width / reference.PixelSize.Width,
                        y * picker.Bounds.Height / reference.PixelSize.Height);
                    picker.Press(Local(area.Right, area.Bottom));
                    picker.Release(Local(area.X, area.Y));
                }
                var review = await Visible<ReviewWindow>();
                await Task.Delay(200);
                using var result = review.Ink.Flatten();
                using var crop = fullScreen ? Selection.Crop(result, area) : null;
                var image = crop ?? result;
                await source.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                check(source.HasExited && source.ExitCode == 0, $"{route} source exited after deactivation ({source.ExitCode})");
                using var expected = Raster.Read(before);
                using var actual = Raster.Read(image);
                check(IsPopup(image) && image.PixelSize == area.Size && expected.Bytes.AsSpan().SequenceEqual(actual.Bytes),
                    $"{route} preserves every pixel of the dismissed popup at native size ({image.PixelSize})");
                // Only the interior of the verified synthetic window may leave memory.
                image.Save(Path.Combine(output, route + "-popup.png"), PngBitmapEncoderOptions.Default);
                review.Close();
                for (int i = 0; busy && i < 100; i++) await Task.Delay(10);
                check(!busy && !Directory.Exists(folder) && LocalText.Version() == version,
                    $"{route} cancel leaves capture folder and clipboard untouched");
            }
            finally { if (!source.HasExited) source.Kill(); }
        }

        static bool IsPopup(Bitmap image)
        {
            // Reject an overlapping system prompt even if the two center samples still match.
            using var pixels = Raster.Read(image);
            int white = 0;
            for (int y = 0; y < pixels.Height; y += 4)
            for (int x = 0; x < pixels.Width; x += 4)
            {
                var c = pixels.GetPixel(x, y);
                if (y < pixels.Height / 4 && c.Red > 220 && c.Green > 220 && c.Blue > 220) white++;
                if (y < pixels.Height / 4 || Math.Abs(x - pixels.Width / 2) <= 2) continue;
                if (x < pixels.Width / 2 ? c.Red < 200 || c.Blue > 60 : c.Blue < 200 || c.Red > 60) return false;
            }
            return white > 30;
        }

        async Task<T> Visible<T>() where T : Window
        {
            for (int i = 0; i < 200; i++)
            {
                await Task.Delay(40);
                if (lifetime.Windows.OfType<T>().FirstOrDefault(w => w.IsVisible) is { } window) return window;
            }
            throw new IOException($"Missing {typeof(T).Name}. " + Notice.Text);
        }
    }
}
