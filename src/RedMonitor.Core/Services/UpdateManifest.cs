using System.Text.Json;

namespace RedMonitor.Core.Services;

/// <summary>
/// Describes an incremental update package that upgrades a specific installed version.
/// </summary>
public sealed record UpdateDelta(
    Version FromVersion,
    string Url,
    string Sha256,
    long Size,
    int ChangedFileCount);

/// <summary>
/// Release metadata published as <c>update-manifest.json</c> alongside a GitHub release.
/// </summary>
public sealed record UpdateManifest(
    Version Version,
    string ReleaseUrl,
    string InstallerUrl,
    string? InstallerSha256,
    long InstallerSize,
    IReadOnlyList<UpdateDelta> Deltas)
{
    /// <summary>
    /// Finds the incremental package whose source version exactly matches the installed version.
    /// </summary>
    public UpdateDelta? FindDelta(Version currentVersion)
    {
        ArgumentNullException.ThrowIfNull(currentVersion);
        Version normalized = Normalize(currentVersion);
        return Deltas.FirstOrDefault(delta => delta.FromVersion == normalized);
    }

    public static UpdateManifest Parse(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);

        // Tolerate a UTF-8 BOM, which Windows tooling often prepends to JSON files.
        json = json.TrimStart('\uFEFF');

        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;

        if (!root.TryGetProperty("version", out JsonElement versionElement) ||
            !GitHubUpdateChecker.TryParseVersion(versionElement.GetString(), out Version? version))
        {
            throw new FormatException("The update manifest does not contain a valid version.");
        }

        string? installerUrl = GetString(root, "installerUrl");
        if (string.IsNullOrWhiteSpace(installerUrl))
        {
            throw new FormatException("The update manifest does not contain an installer URL.");
        }

        List<UpdateDelta> deltas = [];
        if (root.TryGetProperty("deltas", out JsonElement deltasElement) &&
            deltasElement.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement deltaElement in deltasElement.EnumerateArray())
            {
                string? fromVersionText = GetString(deltaElement, "fromVersion");
                string? url = GetString(deltaElement, "url");
                string? sha256 = GetString(deltaElement, "sha256");

                if (!GitHubUpdateChecker.TryParseVersion(fromVersionText, out Version? fromVersion) ||
                    string.IsNullOrWhiteSpace(url) ||
                    string.IsNullOrWhiteSpace(sha256))
                {
                    continue;
                }

                long changedFiles = GetInt64(deltaElement, "changedFiles");
                deltas.Add(new UpdateDelta(
                    fromVersion,
                    url,
                    sha256,
                    GetInt64(deltaElement, "size"),
                    (int)Math.Min(int.MaxValue, Math.Max(0, changedFiles))));
            }
        }

        return new UpdateManifest(
            version,
            GetString(root, "releaseUrl") ?? $"{GitHubUpdateChecker.RepositoryUrl}/releases",
            installerUrl,
            GetString(root, "installerSha256"),
            GetInt64(root, "installerSize"),
            deltas);
    }

    private static Version Normalize(Version version) =>
        new(Math.Max(0, version.Major), Math.Max(0, version.Minor), Math.Max(0, version.Build));

    private static string? GetString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static long GetInt64(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out JsonElement value) && value.TryGetInt64(out long result)
            ? result
            : 0;
}
