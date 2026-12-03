using System.IO.Compression;
using System.Security.Cryptography;
using RedMonitor.Core.Services;
using Xunit;

namespace RedMonitor.Core.Tests;

public sealed class UpdateDownloaderTests
{
    [Fact]
    public async Task DownloadAsync_PrefersDeltaWhenInstalledVersionMatches()
    {
        using TemporaryDirectory temp = new();
        byte[] payload = "delta-bytes"u8.ToArray();
        string? requestedUrl = null;

        UpdateDownloader downloader = new((url, destination, _, _) =>
        {
            requestedUrl = url;
            File.WriteAllBytes(destination, payload);
            return Task.CompletedTask;
        });

        UpdateManifest manifest = CreateManifest(Sha256(payload), payload.Length);

        UpdateDownloadResult result = await downloader.DownloadAsync(
            manifest,
            new Version(0, 1, 0),
            temp.Path);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.True(result.IsDelta);
        Assert.Equal("https://example.test/delta.zip", requestedUrl);
        Assert.True(File.Exists(result.Path));
        Assert.EndsWith("-delta.zip", result.Path!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DownloadAsync_UsesInstallerWhenNoDeltaMatches()
    {
        using TemporaryDirectory temp = new();
        byte[] payload = "installer-bytes"u8.ToArray();
        string? requestedUrl = null;

        UpdateDownloader downloader = new((url, destination, _, _) =>
        {
            requestedUrl = url;
            File.WriteAllBytes(destination, payload);
            return Task.CompletedTask;
        });

        UpdateManifest manifest = CreateManifest(Sha256(payload), payload.Length);

        UpdateDownloadResult result = await downloader.DownloadAsync(
            manifest,
            new Version(0, 0, 9),
            temp.Path);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.False(result.IsDelta);
        Assert.Equal("https://example.test/setup.exe", requestedUrl);
        Assert.True(File.Exists(result.Path));
        Assert.EndsWith("RedMonitor-Setup-0.2.0-x64.exe", result.Path!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DownloadAsync_FailsWhenChecksumDoesNotMatch()
    {
        using TemporaryDirectory temp = new();
        byte[] payload = "corrupted"u8.ToArray();

        UpdateDownloader downloader = new((_, destination, _, _) =>
        {
            File.WriteAllBytes(destination, payload);
            return Task.CompletedTask;
        });

        UpdateManifest manifest = CreateManifest(new string('0', 64), payload.Length);

        UpdateDownloadResult result = await downloader.DownloadAsync(
            manifest,
            new Version(0, 1, 0),
            temp.Path);

        Assert.False(result.Success);
        Assert.Contains("SHA-256", result.ErrorMessage!, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(temp.Path));
    }

    [Fact]
    public void ExtractDeltaPackage_ExtractsNestedFiles()
    {
        using TemporaryDirectory temp = new();
        string archivePath = Path.Combine(temp.Path, "delta.zip");
        using (ZipArchive archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
        {
            WriteEntry(archive, "app/RedMonitor.App.exe", "binary");
            WriteEntry(archive, "service/RedMonitor.Service.dll", "library");
        }

        string destination = Path.Combine(temp.Path, "staging");
        UpdateDownloader.ExtractDeltaPackage(archivePath, destination);

        Assert.True(File.Exists(Path.Combine(destination, "app", "RedMonitor.App.exe")));
        Assert.True(File.Exists(Path.Combine(destination, "service", "RedMonitor.Service.dll")));
    }

    [Fact]
    public void ExtractDeltaPackage_RejectsPathTraversal()
    {
        using TemporaryDirectory temp = new();
        string archivePath = Path.Combine(temp.Path, "malicious.zip");
        using (ZipArchive archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
        {
            WriteEntry(archive, "../escape.txt", "bad");
        }

        string destination = Path.Combine(temp.Path, "staging");
        Assert.Throws<InvalidDataException>(
            () => UpdateDownloader.ExtractDeltaPackage(archivePath, destination));
    }

    private static UpdateManifest CreateManifest(string sha256, long size) =>
        new(
            new Version(0, 2, 0),
            "https://example.test/release",
            "https://example.test/setup.exe",
            null,
            0,
            [new UpdateDelta(new Version(0, 1, 0), "https://example.test/delta.zip", sha256, size, 2)]);

    private static void WriteEntry(ZipArchive archive, string name, string content)
    {
        ZipArchiveEntry entry = archive.CreateEntry(name);
        using Stream stream = entry.Open();
        using StreamWriter writer = new(stream);
        writer.Write(content);
    }

    private static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "RedMonitorTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Path))
                {
                    Directory.Delete(Path, recursive: true);
                }
            }
            catch (IOException)
            {
                // Best-effort cleanup.
            }
        }
    }
}
