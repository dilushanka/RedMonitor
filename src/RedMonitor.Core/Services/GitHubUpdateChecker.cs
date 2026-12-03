using System.Diagnostics.CodeAnalysis;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace RedMonitor.Core.Services;

public sealed record UpdateCheckResult(
    bool UpdateAvailable,
    string CurrentVersion,
    string? LatestVersion,
    string? ReleaseUrl,
    string? InstallerDownloadUrl,
    string? ErrorMessage,
    string? TagName = null);

/// <summary>
/// Checks GitHub Releases for newer versions of RedMonitor.
/// </summary>
public sealed class GitHubUpdateChecker
{
    public const string DefaultRepositoryOwner = "dilushanka";
    public const string DefaultRepositoryName = "RedMonitor";
    public const string RepositoryUrl = "https://github.com/dilushanka/RedMonitor";

    private readonly Func<string, CancellationToken, Task<string>> _fetchJsonAsync;

    public GitHubUpdateChecker(Func<string, CancellationToken, Task<string>>? fetchJsonAsync = null)
    {
        _fetchJsonAsync = fetchJsonAsync ?? DefaultFetchJsonAsync;
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(
        Version currentVersion,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(currentVersion);
        string apiUrl = $"https://api.github.com/repos/{DefaultRepositoryOwner}/{DefaultRepositoryName}/releases/latest";

        try
        {
            string json = await _fetchJsonAsync(apiUrl, cancellationToken).ConfigureAwait(false);
            return ParseReleaseJson(json, currentVersion);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return new UpdateCheckResult(
                UpdateAvailable: false,
                CurrentVersion: FormatVersion(currentVersion),
                LatestVersion: null,
                ReleaseUrl: $"{RepositoryUrl}/releases",
                InstallerDownloadUrl: null,
                ErrorMessage: ex.Message,
                TagName: null);
        }
    }

    public static UpdateCheckResult ParseReleaseJson(string json, Version currentVersion)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        string? tagName = root.TryGetProperty("tag_name", out JsonElement tagEl) ? tagEl.GetString() : null;
        string? htmlUrl = root.TryGetProperty("html_url", out JsonElement urlEl) ? urlEl.GetString() : $"{RepositoryUrl}/releases";

        string? installerUrl = null;
        if (root.TryGetProperty("assets", out JsonElement assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement asset in assetsEl.EnumerateArray())
            {
                string? name = asset.TryGetProperty("name", out JsonElement nameEl) ? nameEl.GetString() : null;
                string? dl = asset.TryGetProperty("browser_download_url", out JsonElement dlEl) ? dlEl.GetString() : null;
                if (!string.IsNullOrWhiteSpace(name) &&
                    name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(dl))
                {
                    installerUrl = dl;
                    break;
                }
            }
        }

        if (!TryParseVersion(tagName, out Version? latestVersion))
        {
            return new UpdateCheckResult(
                UpdateAvailable: false,
                CurrentVersion: FormatVersion(currentVersion),
                LatestVersion: tagName,
                ReleaseUrl: htmlUrl,
                InstallerDownloadUrl: installerUrl,
                ErrorMessage: "Could not parse release version tag.",
                TagName: tagName);
        }

        bool isNewer = latestVersion > NormalizeVersion(currentVersion);
        return new UpdateCheckResult(
            UpdateAvailable: isNewer,
            CurrentVersion: FormatVersion(currentVersion),
            LatestVersion: FormatVersion(latestVersion),
            ReleaseUrl: htmlUrl,
            InstallerDownloadUrl: installerUrl,
            ErrorMessage: null,
            TagName: tagName);
    }

    internal static bool TryParseVersion(string? tag, [NotNullWhen(true)] out Version? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(tag))
        {
            return false;
        }

        string trimmed = tag.Trim().TrimStart('v', 'V');
        int dashIndex = trimmed.IndexOf('-', StringComparison.Ordinal);
        if (dashIndex >= 0)
        {
            trimmed = trimmed[..dashIndex];
        }

        if (Version.TryParse(trimmed, out Version? parsed))
        {
            version = NormalizeVersion(parsed);
            return true;
        }

        return false;
    }

    private static Version NormalizeVersion(Version v) =>
        new(Math.Max(0, v.Major), Math.Max(0, v.Minor), Math.Max(0, v.Build));

    private static string FormatVersion(Version v) =>
        $"{Math.Max(0, v.Major)}.{Math.Max(0, v.Minor)}.{Math.Max(0, v.Build)}";

    private static async Task<string> DefaultFetchJsonAsync(string url, CancellationToken cancellationToken)
    {
        using HttpClient client = new() { Timeout = TimeSpan.FromSeconds(10) };
        string agentVersion = typeof(GitHubUpdateChecker).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("RedMonitor", agentVersion));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

        using HttpResponseMessage response = await client.GetAsync(url, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }
}
