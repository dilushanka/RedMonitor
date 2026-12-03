using System.IO.Compression;
using System.Security.Cryptography;

namespace RedMonitor.Core.Services;

/// <summary>
/// Result of downloading an update payload. <paramref name="IsDelta"/> is true when only
/// changed files were downloaded instead of the full installer.
/// </summary>
public sealed record UpdateDownloadResult(
    bool Success,
    bool IsDelta,
    string? Path,
    string? ErrorMessage);

/// <summary>
/// Downloads incremental update packages or full installers and verifies their SHA-256 checksum.
/// Delta packages are ZIP archives whose entries are paths relative to the install root
/// (for example <c>app/RedMonitor.App.exe</c>).
/// </summary>
public sealed class UpdateDownloader
{
    /// <summary>Handler used to stream a URL to a file. Injected in tests.</summary>
    public delegate Task DownloadFileHandler(
        string url,
        string destinationPath,
        IProgress<double>? progress,
        CancellationToken cancellationToken);

    private readonly DownloadFileHandler _downloadFileAsync;

    public UpdateDownloader(DownloadFileHandler? downloadFileAsync = null)
    {
        _downloadFileAsync = downloadFileAsync ?? DefaultDownloadFileAsync;
    }

    /// <summary>
    /// Downloads the smallest available payload for <paramref name="manifest"/>:
    /// the delta matching <paramref name="currentVersion"/> when present, otherwise the full installer.
    /// </summary>
    public async Task<UpdateDownloadResult> DownloadAsync(
        UpdateManifest manifest,
        Version currentVersion,
        string targetDirectory,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(currentVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetDirectory);

        UpdateDelta? delta = manifest.FindDelta(currentVersion);
        bool isDelta = delta is not null;
        string url = delta?.Url ?? manifest.InstallerUrl;
        string? expectedHash = delta?.Sha256 ?? manifest.InstallerSha256;
        long expectedSize = delta?.Size ?? manifest.InstallerSize;

        string fileName = isDelta
            ? $"RedMonitor-{FormatVersion(manifest.Version)}-delta.zip"
            : $"RedMonitor-Setup-{FormatVersion(manifest.Version)}-x64.exe";

        string destinationPath = Path.Combine(targetDirectory, fileName);
        string temporaryPath = destinationPath + ".partial";

        try
        {
            Directory.CreateDirectory(targetDirectory);
            DeleteIfExists(temporaryPath);

            await _downloadFileAsync(url, temporaryPath, progress, cancellationToken).ConfigureAwait(false);

            FileInfo downloaded = new(temporaryPath);
            if (expectedSize > 0 && downloaded.Length != expectedSize)
            {
                throw new InvalidDataException(
                    $"The downloaded update is {downloaded.Length} bytes but {expectedSize} bytes were expected.");
            }

            if (!string.IsNullOrWhiteSpace(expectedHash) && !VerifySha256(temporaryPath, expectedHash))
            {
                throw new InvalidDataException("The downloaded update failed SHA-256 verification.");
            }

            File.Move(temporaryPath, destinationPath, overwrite: true);
            progress?.Report(1.0);
            return new UpdateDownloadResult(true, isDelta, destinationPath, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or TaskCanceledException or UnauthorizedAccessException)
        {
            DeleteIfExists(temporaryPath);
            return new UpdateDownloadResult(false, isDelta, null, ex.Message);
        }
    }

    /// <summary>
    /// Extracts a delta ZIP package into <paramref name="destinationDirectory"/>, rejecting
    /// entries that would escape the destination (Zip Slip).
    /// </summary>
    public static void ExtractDeltaPackage(string archivePath, string destinationDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationDirectory);

        Directory.CreateDirectory(destinationDirectory);
        string root = Path.GetFullPath(destinationDirectory);
        if (!root.EndsWith(Path.DirectorySeparatorChar))
        {
            root += Path.DirectorySeparatorChar;
        }

        using ZipArchive archive = ZipFile.OpenRead(archivePath);
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name))
            {
                continue;
            }

            string targetPath = Path.GetFullPath(Path.Combine(destinationDirectory, entry.FullName));
            if (!targetPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"The update package contains an unsafe path: {entry.FullName}");
            }

            string? parent = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(parent))
            {
                Directory.CreateDirectory(parent);
            }

            entry.ExtractToFile(targetPath, overwrite: true);
        }
    }

    public static bool VerifySha256(string filePath, string expectedHex)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedHex);

        using FileStream stream = File.OpenRead(filePath);
        string actual = Convert.ToHexString(SHA256.HashData(stream));
        return string.Equals(actual, expectedHex.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static string FormatVersion(Version version) =>
        $"{Math.Max(0, version.Major)}.{Math.Max(0, version.Minor)}.{Math.Max(0, version.Build)}";

    private static void DeleteIfExists(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // A stale temporary file is harmless; the next download overwrites it.
        }
    }

    private static async Task DefaultDownloadFileAsync(
        string url,
        string destinationPath,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        using HttpClient client = new() { Timeout = TimeSpan.FromMinutes(15) };
        using HttpResponseMessage response = await client
            .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        long? contentLength = response.Content.Headers.ContentLength;
        await using Stream source = await response.Content
            .ReadAsStreamAsync(cancellationToken)
            .ConfigureAwait(false);
        await using FileStream file = new(
            destinationPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 81920,
            useAsync: true);

        byte[] buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            total += read;
            if (contentLength is > 0)
            {
                progress?.Report(Math.Clamp((double)total / contentLength.Value, 0.0, 1.0));
            }
        }
    }
}
