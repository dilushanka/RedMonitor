using RedMonitor.Core.Services;
using Xunit;

namespace RedMonitor.Core.Tests;

public sealed class UpdateManifestTests
{
    private const string SampleManifest =
        """
        {
          "version": "0.2.0",
          "releaseUrl": "https://github.com/dilushanka/RedMonitor/releases/tag/v0.2.0",
          "installerUrl": "https://github.com/dilushanka/RedMonitor/releases/download/v0.2.0/RedMonitor-Setup-0.2.0-x64.exe",
          "installerSha256": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
          "installerSize": 116802844,
          "deltas": [
            {
              "fromVersion": "0.1.0",
              "url": "https://github.com/dilushanka/RedMonitor/releases/download/v0.2.0/RedMonitor-0.1.0-to-0.2.0-delta.zip",
              "sha256": "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
              "size": 3456789,
              "changedFiles": 4
            }
          ]
        }
        """;

    [Fact]
    public void Parse_ReadsVersionInstallerAndDeltas()
    {
        UpdateManifest manifest = UpdateManifest.Parse(SampleManifest);

        Assert.Equal(new Version(0, 2, 0), manifest.Version);
        Assert.EndsWith("RedMonitor-Setup-0.2.0-x64.exe", manifest.InstallerUrl, StringComparison.Ordinal);
        Assert.Equal(116802844, manifest.InstallerSize);
        Assert.Single(manifest.Deltas);

        UpdateDelta delta = Assert.Single(manifest.Deltas);
        Assert.Equal(new Version(0, 1, 0), delta.FromVersion);
        Assert.Equal(4, delta.ChangedFileCount);
        Assert.Equal(3456789, delta.Size);
    }

    [Fact]
    public void FindDelta_MatchesExactInstalledVersionOnly()
    {
        UpdateManifest manifest = UpdateManifest.Parse(SampleManifest);

        Assert.NotNull(manifest.FindDelta(new Version(0, 1, 0)));
        Assert.Null(manifest.FindDelta(new Version(0, 0, 9)));
        Assert.Null(manifest.FindDelta(new Version(0, 2, 0)));
    }

    [Fact]
    public void Parse_AcceptsUtf8Bom()
    {
        UpdateManifest manifest = UpdateManifest.Parse("\uFEFF" + SampleManifest);

        Assert.Equal(new Version(0, 2, 0), manifest.Version);
    }

    [Fact]
    public void Parse_RejectsMissingVersion()
    {
        const string json =
            """
            {
              "installerUrl": "https://example.test/setup.exe"
            }
            """;

        Assert.Throws<FormatException>(() => UpdateManifest.Parse(json));
    }

    [Fact]
    public void Parse_RejectsMissingInstallerUrl()
    {
        const string json =
            """
            {
              "version": "0.2.0"
            }
            """;

        Assert.Throws<FormatException>(() => UpdateManifest.Parse(json));
    }

    [Fact]
    public void Parse_IgnoresMalformedDeltaEntries()
    {
        const string json =
            """
            {
              "version": "0.2.0",
              "installerUrl": "https://example.test/setup.exe",
              "deltas": [
                { "fromVersion": "not-a-version", "url": "https://example.test/a.zip", "sha256": "aaa" },
                { "fromVersion": "0.1.0", "url": "", "sha256": "bbb" },
                { "fromVersion": "0.1.0", "url": "https://example.test/good.zip", "sha256": "ccc" }
              ]
            }
            """;

        UpdateManifest manifest = UpdateManifest.Parse(json);

        UpdateDelta delta = Assert.Single(manifest.Deltas);
        Assert.Equal("https://example.test/good.zip", delta.Url);
    }
}
