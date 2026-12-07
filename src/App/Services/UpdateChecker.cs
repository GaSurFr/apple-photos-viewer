using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace App.Services;

/// <summary>Result of a successful <see cref="UpdateChecker.CheckForUpdateAsync"/> call — only returned when a genuinely newer version exists.</summary>
public readonly record struct AvailableUpdate(string Version, string Url);

/// <summary>
/// Real user request ("l'app propose les mises à jour") — a lightweight check-and-notify, not a full
/// auto-updater: downloading and replacing a running self-contained single-file .exe is a much bigger,
/// riskier undertaking (the app has no installer or update-apply machinery at all) for little benefit on
/// a single-user hobby project, where "download the new zip and replace the exe" by hand is perfectly
/// fine. This just points at the GitHub release the user would grab manually anyway.
/// </summary>
public static class UpdateChecker
{
    private const string ReleasesUrl = "https://api.github.com/repos/GaSurFr/apple-photos-viewer/releases/latest";

    // One static instance for the process's whole lifetime — the usual .NET guidance against creating
    // (and not disposing) a fresh HttpClient per call, which exhausts sockets under load; irrelevant at
    // this app's "once per launch" call volume, but costs nothing to do properly.
    private static readonly HttpClient HttpClient = new() { Timeout = TimeSpan.FromSeconds(10) };

    static UpdateChecker()
    {
        // Required by GitHub's API (a request with no User-Agent is rejected outright) — "ApplePhotosViewer"
        // is enough; GitHub doesn't need a contact address for an unauthenticated, read-only call like this.
        HttpClient.DefaultRequestHeaders.UserAgent.ParseAdd("ApplePhotosViewer");
    }

    /// <summary>
    /// Null on anything short of "there's a genuinely newer version, and here's its release page" — no
    /// internet, GitHub unreachable/rate-limited, a malformed response, or the running build already
    /// being current/newer all collapse to the same "nothing to tell the user" result. Deliberately
    /// never throws: this runs best-effort alongside library loading (see MainViewModel.LoadLibraryAsync),
    /// and a failed update check must never be mistaken for a failed library load.
    /// </summary>
    public static async Task<AvailableUpdate?> CheckForUpdateAsync(string currentVersion, CancellationToken cancellationToken = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, ReleasesUrl);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");

            using var response = await HttpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var payload = await response.Content.ReadFromJsonAsync<GitHubReleasePayload>(cancellationToken).ConfigureAwait(false);
            if (payload?.TagName is not { } tag || payload.HtmlUrl is not { } url || !IsNewerVersion(currentVersion, tag))
            {
                return null;
            }

            return new AvailableUpdate(tag, url);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Pure comparison, split out from the network call above so it's unit-testable without hitting the
    /// real GitHub API. <paramref name="latestTag"/> is GitHub's own release tag (e.g. "v0.28" — this
    /// project's own convention, see tools/publish-windows.sh's release notes), <paramref name="currentVersion"/>
    /// is <see cref="AppVersion.Current"/> (no "v" prefix). An unparseable tag/version never counts as
    /// "newer" — better to silently miss a notification than to misparse one into a false positive.
    /// </summary>
    public static bool IsNewerVersion(string currentVersion, string latestTag)
    {
        var latestVersionText = latestTag.StartsWith('v') || latestTag.StartsWith('V') ? latestTag[1..] : latestTag;
        return Version.TryParse(currentVersion, out var current)
            && Version.TryParse(latestVersionText, out var latest)
            && latest > current;
    }

    private sealed class GitHubReleasePayload
    {
        [JsonPropertyName("tag_name")]
        public string? TagName { get; set; }

        [JsonPropertyName("html_url")]
        public string? HtmlUrl { get; set; }
    }
}
