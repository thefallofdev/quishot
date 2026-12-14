using System.Text.Json;
using Quishot;

internal static class UpdateChecks
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    public static async Task Run(string root, Action<bool, string> check)
    {
        const string mac = "Quishot-macOS-arm64.zip", win = "Quishot-Preview-win-x64.zip", setup = "QuishotSetup.exe";
        static object Item(string tag, string name, bool preview = false, bool draft = false, long size = 1) =>
            new { tag_name = tag, draft, prerelease = preview, assets = new[] { new { name, state = "uploaded", size } } };
        var feed = JsonSerializer.Serialize(new[]
        {
            Item("v0.7.0-preview.11", win, true), Item("v0.7.0-preview.10", mac, true),
            Item("v0.7.0-preview.3", mac, true), Item("v1.0.0", mac, draft: true),
            Item("v0.8.0-preview.4", setup, true), Item("v0.9.0", setup, true), Item("v0.6.1", setup),
            Item("v1.9.0", mac, size: 0), Item("v2.0.0/redirect", mac), Item("v3.0.0-rc.1", mac)
        });
        int calls = 0;
        var clock = new Clock();
        Task<string> Fetch() { calls++; return Task.FromResult(feed); }
        ReleaseCheck Mac() => new(Path.Combine(root, "mac"), mac, "0.7.0-preview.2", Fetch, clock);
        var app = Mac();
        var first = await app.Check();
        check(first.Tag == "v0.7.0-preview.10" && calls == 1, "Correct platform, numeric preview order, draft and asset filters");
        clock.Now = clock.Now.AddHours(23);
        check((await Mac().Check()).Tag == first.Tag && calls == 1, "Notice survives a restart without polling twice");
        clock.Now = clock.Now.AddHours(1);
        check((await app.Check()).Tag == first.Tag && calls == 2, "Daily check on the 24-hour boundary");
        var windows = new ReleaseCheck(Path.Combine(root, "windows"), win, "0.7.0-preview.1", Fetch);
        check((await windows.Check()).Tag == "v0.7.0-preview.11", "Windows preview ignores Mac assets");
        var stable = new ReleaseCheck(Path.Combine(root, "stable"), setup, "0.6.0", Fetch);
        check((await stable.Check()).Tag == "v0.6.1", "Stable ignores previews and mismatched prerelease flags");
        feed = JsonSerializer.Serialize(new[] { Item("v0.7.0", mac), Item("v0.7.0-preview.2", mac, true) });
        check((await app.Check(true)).Tag == "v0.7.0" && calls == 5, "Manual refresh and final release after a preview");
        feed = "{";
        check(await app.Check(true) == new ReleaseResult("v0.7.0", true), "Invalid response preserves an existing update");
        feed = JsonSerializer.Serialize(new[] { Item("v0.7.0-preview.2", mac, true), Item("v0.6.0", mac) });
        check(await app.Check(true) == new ReleaseResult(null), "Current and older releases do not prompt");
        var offline = new ReleaseCheck(Path.Combine(root, "offline"), mac, "0.7.0-preview.2",
            () => { calls++; throw new HttpRequestException(); }, clock);
        check((await offline.Check()).Failed && (await offline.Check()).Tag == null && calls == 8,
            "Offline failures also respect the daily limit");
        var gate = new TaskCompletionSource<string>();
        var slow = new ReleaseCheck(Path.Combine(root, "slow"), mac, "0.7.0-preview.2", () => gate.Task);
        var pending = slow.Check();
        check(ReferenceEquals(pending, slow.Check(true)), "Manual and automatic checks share a pending request");
        gate.SetResult("[]");
        await pending;
        foreach (var tag in new[] { "v0.8.0/../other", "https://example.invalid", "v1.0.0?redirect=x",
            "v2.3.4#extra", "v1.2.3%2Ffoo", "v1.0.0-preview.1\n", "v1.0.0\0", "v01.2.3" })
            check(new ReleaseResult(tag).ReleasePage == null, "Reject invalid release destination");
        var tampered = Path.Combine(root, "tampered");
        Directory.CreateDirectory(tampered);
        File.WriteAllText(Path.Combine(tampered, "updates.json"), JsonSerializer.Serialize(new {
            Attempt = clock.Now, Tag = "https://example.invalid", Asset = mac, Url = "https://example.invalid"
        }));
        var fixedPage = new ReleaseCheck(tampered, mac, "0.7.0-preview.1", () => Task.FromResult(
            JsonSerializer.Serialize(new[] { new { tag_name = "v0.8.0", draft = false, prerelease = false,
                html_url = "https://example.invalid", assets = new[] { new { name = mac, size = 1,
                    state = "uploaded", browser_download_url = "https://example.invalid" } } } })), clock);
        check((await fixedPage.Check()).ReleasePage == null, "Cache cannot supply a URL");
        check((await fixedPage.Check(true)).ReleasePage == "https://github.com/thefallofdev/quishot/releases/tag/v0.8.0",
            "Ignore metadata URLs and only build the official release page");
        var other = new ReleaseCheck(tampered, win, "0.7.0-preview.1", () => Task.FromResult("[]"), clock);
        check((await other.Check()).Tag == null, "Cached notices are specific to a package");
    }
}
