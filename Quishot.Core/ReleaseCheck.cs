using System.Diagnostics;
using System.Reflection;
using System.Text.Json;

namespace Quishot;

// Only release metadata goes over the network. Never accept a destination
// from the response or cache, and never fetch or execute an installer.
internal sealed record ReleaseResult(string? Tag, bool Failed = false)
{
    internal string Message => Failed ? "Couldn’t check for updates" :
        Tag == null ? "You’re up to date" : $"Update available · {Tag}";

    // Both network and cached tags are untrusted. Never use a supplied URL.
    internal string? ReleasePage => ReleaseCheck.Parse(Tag) == null ? null :
        "https://github.com/thefallofdev/quishot/releases/tag/" + Tag;

    internal bool OpenPage()
    {
        if (ReleasePage is not { } page) return false;
        try
        {
            Process.Start(new ProcessStartInfo(page)
                { UseShellExecute = true });
            return true;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }
}

internal sealed class ReleaseCheck
{
    private const string Feed = "https://api.github.com/repos/thefallofdev/quishot/releases?per_page=30";
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false, CheckCertificateRevocationList = true
    })
    {
        DefaultRequestHeaders = { { "User-Agent", "Quishot" }, { "Accept", "application/vnd.github+json" } },
        Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 2 * 1024 * 1024
    };

    private sealed record Asset(string name, string state, long size);
    private sealed record Release(string tag_name, bool? draft, bool? prerelease, Asset[] assets);
    private sealed record Cache(DateTimeOffset Attempt, string? Tag, string Asset);
    private readonly string file, asset;
    private readonly Version current;
    private readonly Func<Task<string>> fetch;
    private readonly TimeProvider time;
    private Task<ReleaseResult>? pending;

    internal static string AppVersion(Assembly app) =>
        app.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    internal static ReleaseCheck ForApp(Assembly app, string folder, string package) =>
        new(folder, package, AppVersion(app));

    internal ReleaseCheck(string folder, string package, string version, Func<Task<string>>? download = null, TimeProvider? clock = null)
    {
        file = Path.Combine(folder, "updates.json");
        asset = package;
        current = Parse("v" + version) ?? throw new ArgumentException("Expected a Quishot version.", nameof(version));
        fetch = download ?? (() => Client.GetStringAsync(Feed));
        time = clock ?? TimeProvider.System;
    }

    // Quishot publishes vX.Y.Z and vX.Y.Z-preview.N. A final build sorts
    // after all previews of the same version, including preview.10.
    internal static Version? Parse(string? tag)
    {
        if (tag is not { Length: > 1 and <= 64 } || tag[0] != 'v') return null;
        var parts = tag[1..].Split("-preview.");
        if (!Version.TryParse(parts[0], out var version) || version.Build < 0 ||
            version.Revision >= 0 || version.ToString() != parts[0]) return null;
        int sequence = int.MaxValue;
        if (parts.Length > 2 || (parts.Length == 2 && (!int.TryParse(parts[1], out sequence) ||
            sequence is <= 0 or int.MaxValue || sequence.ToString() != parts[1]))) return null;
        return new Version(version.Major, version.Minor, version.Build, sequence);
    }

    private bool Eligible(Version? candidate) => candidate > current &&
        (current.Revision != int.MaxValue || candidate.Revision == int.MaxValue);

    private string? Find(string json)
    {
        var releases = JsonSerializer.Deserialize<Release[]>(json) ?? throw new JsonException();
        string? best = null;
        var highest = current;
        foreach (var release in releases)
        {
            if (release is not { draft: false, assets: not null }) continue;
            var candidate = Parse(release.tag_name);
            if (candidate == null || !Eligible(candidate) || candidate <= highest ||
                release.prerelease != (candidate.Revision != int.MaxValue)) continue;
            if (!release.assets.Any(a => a is { state: "uploaded", size: > 0 } && a.name == asset)) continue;
            highest = candidate;
            best = release.tag_name;
        }
        return best;
    }

    // Both UIs call from their dispatcher. A click during a background
    // request joins that request instead of sending a duplicate.
    internal Task<ReleaseResult> Check(bool manual = false)
    {
        if (pending is not { IsCompleted: false }) pending = Task.Run(() => Run(manual));
        return pending;
    }

    private async Task<ReleaseResult> Run(bool manual)
    {
        string? last = null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using var gate = new FileStream(file + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            var now = time.GetUtcNow();
            if (File.Exists(file))
            {
                try
                {
                    using var input = File.OpenRead(file);
                    var cache = input.Length <= 2048 ? JsonSerializer.Deserialize<Cache>(input) : null;
                    if (cache?.Asset == asset)
                    {
                        if (Eligible(Parse(cache.Tag))) last = cache.Tag;
                        if (!manual && cache.Attempt <= now && now - cache.Attempt < TimeSpan.FromDays(1))
                            return new(last);
                    }
                }
                catch (JsonException) { /* Replace a damaged cache. */ }
            }
            void Save(string? tag) => CaptureFile.WriteAtomic(file, s => JsonSerializer.Serialize(s, new Cache(now, tag, asset)));
            // Count failed attempts too, even if the app closes mid-request.
            Save(last);
            var latest = Find(await fetch());
            if (last != latest) Save(latest);
            return new(latest);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or HttpRequestException
                                  or OperationCanceledException or JsonException)
        {
            return new(last, true);
        }
    }
}
