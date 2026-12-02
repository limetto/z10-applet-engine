using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace Z10.Core.Updates;

/// <summary>Neueste Version auf GitHub.</summary>
public sealed record ReleaseInfo(Version Version, string Tag, string Name, string PageUrl, string? DownloadUrl, DateTimeOffset? Published);

/// <summary>
/// Fragt die GitHub-API nach dem neuesten Release (ohne Vorabversionen). Übertragen wird nur die normale Anfrage an
/// api.github.com mit der Programmversion im User-Agent – keine Daten über den PC oder die Nutzung.
/// </summary>
public sealed class UpdateChecker : IDisposable
{
    public const string Repository = "limetto/z10-applet-engine";
    public static string ApiUrl => $"https://api.github.com/repos/{Repository}/releases/latest";
    public static string ReleasesPage => $"https://github.com/{Repository}/releases";

    private readonly HttpClient _http;
    public Version Current { get; }

    public UpdateChecker(Version current)
    {
        Current = Normalize(current);
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"Z10AppletEngine/{Current.ToString(3)} (+https://github.com/{Repository})");
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    /// <summary>Neueres Release oder null, wenn die laufende Version aktuell ist.</summary>
    public async Task<ReleaseInfo?> CheckAsync(CancellationToken ct = default)
    {
        using var resp = await _http.GetAsync(ApiUrl, ct);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) return null;   // noch kein Release
        resp.EnsureSuccessStatusCode();
        var release = Parse(await resp.Content.ReadAsStringAsync(ct));
        return release is not null && IsNewer(release.Version, Current) ? release : null;
    }

    public static ReleaseInfo? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        if (Bool(r, "draft") || Bool(r, "prerelease")) return null;
        var tag = Str(r, "tag_name");
        if (ParseVersion(tag) is not Version v) return null;
        string? download = null;
        if (r.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            foreach (var a in assets.EnumerateArray())
            {
                var name = Str(a, "name");
                if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    download = Str(a, "browser_download_url");
                    if (name.Contains("win-x64", StringComparison.OrdinalIgnoreCase)) break;
                }
            }
        var page = Str(r, "html_url");
        return new ReleaseInfo(v, tag, string.IsNullOrWhiteSpace(Str(r, "name")) ? tag : Str(r, "name"),
            string.IsNullOrWhiteSpace(page) ? ReleasesPage : page, string.IsNullOrWhiteSpace(download) ? null : download,
            DateTimeOffset.TryParse(Str(r, "published_at"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var p) ? p : null);
    }

    /// <summary>„v1.2.3“, „1.2“, „Version 1.2.3-beta“ → 1.2.3 (Rest wird ignoriert).</summary>
    public static Version? ParseVersion(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        var s = tag.Trim();
        int start = 0;
        while (start < s.Length && !char.IsDigit(s[start])) start++;
        int end = start;
        while (end < s.Length && (char.IsDigit(s[end]) || s[end] == '.')) end++;
        var core = s[start..end].Trim('.');
        return Version.TryParse(core.Contains('.') ? core : core + ".0", out var v) ? Normalize(v) : null;
    }

    public static bool IsNewer(Version candidate, Version current) => Normalize(candidate) > Normalize(current);

    private static Version Normalize(Version v) => new(v.Major, Math.Max(0, v.Minor), Math.Max(0, v.Build));

    private static string Str(JsonElement e, string n) =>
        e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static bool Bool(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;

    public void Dispose() => _http.Dispose();
}
