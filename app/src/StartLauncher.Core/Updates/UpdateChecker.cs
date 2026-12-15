using System.Net.Http.Headers;
using System.Text.Json;

namespace StartLauncher.Core.Updates;

/// <summary>A newer release than the running version.</summary>
public sealed record AvailableUpdate(string Version, string Url);

/// <summary>
/// Startup update check (§10.6): one HTTPS request to the GitHub "latest release" API. Sends nothing
/// but a User-Agent; any failure (offline, rate limit, odd JSON) simply means "no update".
/// The API's "latest" never returns drafts or pre-releases.
/// </summary>
public sealed class UpdateChecker
{
    public const string LatestReleaseApi = "https://api.github.com/repos/matthiaslischka/startlauncher/releases/latest";

    private readonly HttpClient _http;

    public UpdateChecker(HttpClient http) => _http = http;

    public async Task<AvailableUpdate?> CheckAsync(string currentVersion, CancellationToken cancellationToken = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApi);
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("STARTLAUNCHER", Sanitize(currentVersion)));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return FromJson(json, currentVersion);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>Reads <c>tag_name</c> and <c>html_url</c>; returns an update only if it is newer.</summary>
    public static AvailableUpdate? FromJson(string json, string currentVersion)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (root.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) return null;
            if (root.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True) return null;
            if (!root.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String) return null;
            if (!root.TryGetProperty("html_url", out var url) || url.ValueKind != JsonValueKind.String) return null;

            var version = tag.GetString()!.Trim().TrimStart('v', 'V');
            var link = url.GetString()!;
            if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return null;
            return IsNewer(version, currentVersion) ? new AvailableUpdate(version, link) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Compares x.y.z cores numerically. With equal cores, a release beats a pre-release of the
    /// running version (2.1.0 is newer than 2.1.0-ci.7). Unparseable versions are never newer.
    /// </summary>
    public static bool IsNewer(string candidate, string current)
    {
        if (!TryParse(candidate, out var c, out var cPre) || !TryParse(current, out var r, out var rPre)) return false;
        var cmp = c.CompareTo(r);
        return cmp > 0 || (cmp == 0 && rPre && !cPre);
    }

    private static bool TryParse(string value, out Version version, out bool prerelease)
    {
        var v = (value ?? "").Trim().TrimStart('v', 'V');
        var plus = v.IndexOf('+');
        if (plus >= 0) v = v[..plus];
        var dash = v.IndexOf('-');
        prerelease = dash >= 0;
        var core = dash >= 0 ? v[..dash] : v;
        var parts = core.Split('.');
        if (parts.Length is < 2 or > 4 || !Version.TryParse(core, out var parsed))
        {
            version = new Version(0, 0);
            return false;
        }
        // Normalize missing parts to 0 so 2.1 == 2.1.0.
        version = new Version(parsed.Major, parsed.Minor, Math.Max(parsed.Build, 0), Math.Max(parsed.Revision, 0));
        return true;
    }

    private static string Sanitize(string version)
    {
        var s = new string((version ?? "").Where(ch => char.IsLetterOrDigit(ch) || ch is '.' or '-').ToArray());
        return s.Length == 0 ? "0" : s;
    }
}
