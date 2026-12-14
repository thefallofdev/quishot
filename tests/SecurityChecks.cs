using System;
using System.IO;
using System.Linq;
using System.Windows.Input;
using Quishot;

internal static partial class Checks
{
    private static void SecurityChecks()
    {
        var root = Settings.Root;
        if (Directory.Exists(root) || !Path.GetFileName(root).StartsWith("security-", StringComparison.Ordinal))
            throw new InvalidOperationException("Expected a fresh security test profile.");
        Directory.CreateDirectory(root);
        try
        {
            var config = Path.Combine(root, "settings.json");
            Assert(Settings.Load() is { Privacy: false, SaveScreenshots: true, Voice: false },
                "First launch keeps the normal defaults and leaves the microphone off");
            var preferences = new Settings { Privacy = true, SaveScreenshots = false, Folder = root };
            preferences.Save();
            Assert(Settings.Load().Folder == root && Settings.Load() is { Privacy: true, SaveScreenshots: false },
                "Privacy preferences survive a settings round trip");
            void SafeDefaults(string reason) => Assert(Settings.Load() is { Privacy: true, SaveScreenshots: false, Voice: false },
                reason + " requires review and disables saving screenshots and microphone input");
            bool warned = false;
            preferences.SaveFailed += () => warned = true;
            using (File.Open(config, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                SafeDefaults("An unreadable profile");
                preferences.Privacy = false;
                preferences.Save();
            }
            Assert(warned && Settings.Load().Privacy && !Directory.EnumerateFiles(root, "*.tmp").Any(),
                "A failed settings write warns the user and preserves the original profile");
            foreach (var (invalid, reason) in new[] {
                ("{\"Voice\":true,", "Truncated JSON"), ("{}", "An incomplete profile"),
                (new string(' ', 65537), "An oversized profile") })
            {
                File.WriteAllText(config, invalid);
                SafeDefaults(reason);
            }
            preferences.Keys[Command.Quick] = new Shortcut((ModifierKeys)32, Key.D3);
            preferences.Save();
            SafeDefaults("An invalid hotkey");

            var photo = Path.Combine(root, "shot.png");
            CaptureFile.WriteNew(photo, [1, 2, 3]);
            var shot = new Capture(photo, Scope.Region, 1, 1);
            bool refused = false;
            try { CaptureFile.WriteNew(photo, [4, 5, 6]); }
            catch (IOException) { refused = true; }
            Assert(refused && File.ReadAllBytes(photo)[0] == 1 && shot.Current, "New files cannot overwrite existing captures");

            void ReplaceAndCheck(Capture capture, string path, bool includeVideo, string kind)
            {
                var replacement = path + ".new";
                File.WriteAllBytes(replacement, [7, 8, 9]);
                File.SetLastWriteTimeUtc(replacement, File.GetLastWriteTimeUtc(path));
                File.Move(replacement, path, true);
                Assert(!capture.Current, "A different " + kind + " with matching length and timestamp is detected");
                bool rejected = false;
                try { AgentExport.Create(capture, root, includeVideo); }
                catch (IOException) { rejected = true; }
                Assert(rejected && !Directory.EnumerateFiles(root, "*.zip").Any() && !Directory.EnumerateFiles(root, "*.tmp").Any(),
                    "A replaced " + kind + " cannot enter a ZIP or leave a partial export");
            }
            ReplaceAndCheck(shot, photo, false, "screenshot");
            var clip = Path.Combine(root, "clip.mp4");
            File.WriteAllBytes(clip, [1, 2, 3]);
            var recording = new Capture(clip, Scope.Region, 1, 1, [new Moment(TimeSpan.Zero, photo)]);
            ReplaceAndCheck(recording, clip, true, "video");
            ReplaceAndCheck(new Capture(clip, Scope.Region, 1, 1, recording.Marks), photo, false, "marked frame");
        }
        finally
        {
            foreach (var file in Directory.EnumerateFiles(root)) File.Delete(file);
            Directory.Delete(root);
        }
    }
}
