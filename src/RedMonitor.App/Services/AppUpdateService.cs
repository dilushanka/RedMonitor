using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using RedMonitor.Core.Services;

namespace RedMonitor.App.Services;

public enum AppUpdateState
{
    Idle,
    Checking,
    UpToDate,
    Available,
    Downloading,
    Ready,
    Failed
}

/// <summary>
/// Checks GitHub Releases for a newer RedMonitor build, then downloads an incremental
/// delta package when one exists for the installed version (falling back to the full installer).
/// Delta packages contain only changed files and are applied by an elevated helper script.
/// </summary>
public sealed class AppUpdateService : IDisposable
{
    private const string ManifestAssetName = "update-manifest.json";
    private const string ServiceName = "RedMonitorService";

    private static readonly string UpdatesDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RedMonitor",
        "Updates");

    private readonly GitHubUpdateChecker _checker = new();
    private readonly UpdateDownloader _downloader = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private UpdateManifest? _manifest;
    private string? _installerUrl;
    private string? _tagName;
    private string? _downloadedPath;
    private bool _isDelta;
    private double _lastReportedProgress;

    public AppUpdateService()
        : this(ResolveCurrentVersion())
    {
    }

    public AppUpdateService(Version currentVersion)
    {
        ArgumentNullException.ThrowIfNull(currentVersion);
        CurrentVersion = new Version(
            Math.Max(0, currentVersion.Major),
            Math.Max(0, currentVersion.Minor),
            Math.Max(0, currentVersion.Build));
    }

    public Version CurrentVersion { get; }

    public AppUpdateState State { get; private set; } = AppUpdateState.Idle;

    public string? LatestVersion { get; private set; }

    public string? ReleaseUrl { get; private set; }

    public string? Message { get; private set; }

    public double Progress { get; private set; }

    public bool IsDeltaAvailable => IsInstalledLayout() && _manifest?.FindDelta(CurrentVersion) is not null;

    public event EventHandler? StateChanged;

    /// <summary>
    /// Checks for updates and, when a newer release exists, records the delta or installer payload.
    /// </summary>
    public async Task CheckAsync(CancellationToken cancellationToken = default)
    {
        if (!await _gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            if (State is AppUpdateState.Downloading or AppUpdateState.Ready)
            {
                return;
            }

            SetState(AppUpdateState.Checking, "Checking GitHub Releases…");

            UpdateCheckResult result = await _checker.CheckForUpdatesAsync(CurrentVersion, cancellationToken).ConfigureAwait(false);
            ReleaseUrl = result.ReleaseUrl;

            if (!string.IsNullOrWhiteSpace(result.ErrorMessage))
            {
                SetState(AppUpdateState.Failed, result.ErrorMessage);
                return;
            }

            LatestVersion = result.LatestVersion;
            if (!result.UpdateAvailable)
            {
                SetState(AppUpdateState.UpToDate, $"RedMonitor v{FormatVersion(CurrentVersion)} is up to date.");
                return;
            }

            _installerUrl = result.InstallerDownloadUrl;
            _tagName = result.TagName;
            _manifest = await TryGetManifestAsync(cancellationToken).ConfigureAwait(false);

            SetState(AppUpdateState.Available, BuildAvailableMessage());
        }
        catch (OperationCanceledException)
        {
            SetState(AppUpdateState.Idle, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            SetState(AppUpdateState.Failed, ex.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Convenience method used by the auto-download setting and startup check.
    /// </summary>
    public async Task CheckAndAutoDownloadAsync(CancellationToken cancellationToken = default)
    {
        await CheckAsync(cancellationToken).ConfigureAwait(false);
        if (State == AppUpdateState.Available)
        {
            await DownloadAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Downloads the deltas for the installed version when available; otherwise the full installer.
    /// </summary>
    public async Task DownloadAsync(CancellationToken cancellationToken = default)
    {
        if (!await _gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            if (State is not (AppUpdateState.Available or AppUpdateState.Failed))
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(LatestVersion))
            {
                SetState(AppUpdateState.Failed, "No update has been checked yet.");
                return;
            }

            UpdateManifest? manifest = _manifest;
            if (manifest is null || (!IsInstalledLayout() && manifest.FindDelta(CurrentVersion) is not null))
            {
                manifest = BuildInstallerOnlyManifest() ?? manifest;
            }

            if (manifest is null)
            {
                SetState(AppUpdateState.Failed, "The release does not include a downloadable installer.");
                return;
            }

            string targetDirectory = Path.Combine(UpdatesDirectory, $"v{LatestVersion}");
            SetState(AppUpdateState.Downloading, IsDeltaAvailable
                ? $"Downloading delta update v{LatestVersion}…"
                : $"Downloading update v{LatestVersion}…");
            _lastReportedProgress = 0;

            Progress<double> progress = new(SetProgress);
            UpdateDownloadResult result = await _downloader
                .DownloadAsync(manifest, CurrentVersion, targetDirectory, progress, cancellationToken)
                .ConfigureAwait(false);

            if (!result.Success || string.IsNullOrWhiteSpace(result.Path))
            {
                SetState(AppUpdateState.Failed, result.ErrorMessage ?? "The update could not be downloaded.");
                return;
            }

            _downloadedPath = result.Path;
            _isDelta = result.IsDelta;
            SetState(AppUpdateState.Ready, result.IsDelta
                ? $"Delta update v{LatestVersion} downloaded and verified. Restart to install."
                : $"Update v{LatestVersion} downloaded and verified. Restart to install.");
        }
        catch (OperationCanceledException)
        {
            SetState(AppUpdateState.Idle, null);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            SetState(AppUpdateState.Failed, ex.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Applies a downloaded delta package or launches the downloaded installer.
    /// The caller should shut the app down after this returns <see langword="true"/>.
    /// </summary>
    public Task<bool> ApplyAsync()
    {
        if (string.IsNullOrWhiteSpace(_downloadedPath) || !File.Exists(_downloadedPath))
        {
            SetState(AppUpdateState.Failed, "The downloaded update file is missing.");
            return Task.FromResult(false);
        }

        try
        {
            string installRoot = GetInstallRoot();
            if (_isDelta)
            {
                StartDeltaApply(_downloadedPath, installRoot);
            }
            else
            {
                StartInstaller(_downloadedPath);
            }

            return Task.FromResult(true);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            SetState(AppUpdateState.Failed, ex.Message);
            return Task.FromResult(false);
        }
    }

    public void Reset()
    {
        _manifest = null;
        _installerUrl = null;
        _downloadedPath = null;
        _isDelta = false;
        LatestVersion = null;
        SetState(AppUpdateState.Idle, null);
    }

    public void Dispose()
    {
        _gate.Dispose();
    }

    private async Task<UpdateManifest?> TryGetManifestAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(LatestVersion))
        {
            return null;
        }

        string tag = string.IsNullOrWhiteSpace(_tagName) ? $"v{LatestVersion}" : _tagName;
        string url = $"{GitHubUpdateChecker.RepositoryUrl}/releases/download/{tag}/{ManifestAssetName}";

        try
        {
            using HttpClient client = new() { Timeout = TimeSpan.FromSeconds(15) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("RedMonitor-UpdateChecker/1.0");
            using HttpResponseMessage response = await client
                .GetAsync(url, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            UpdateManifest manifest = UpdateManifest.Parse(json);

            return Version.TryParse(LatestVersion, out Version? latest) && manifest.Version == latest
                ? manifest
                : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or FormatException or JsonException or TaskCanceledException)
        {
            // Releases without an update manifest simply fall back to the full installer.
            return null;
        }
    }

    private UpdateManifest? BuildInstallerOnlyManifest()
    {
        if (string.IsNullOrWhiteSpace(_installerUrl) ||
            string.IsNullOrWhiteSpace(LatestVersion) ||
            !Version.TryParse(LatestVersion, out Version? version))
        {
            return null;
        }

        return new UpdateManifest(
            version,
            ReleaseUrl ?? $"{GitHubUpdateChecker.RepositoryUrl}/releases",
            _installerUrl,
            null,
            0,
            []);
    }

    private static void StartDeltaApply(string deltaPath, string installRoot)
    {
        string directory = Path.GetDirectoryName(deltaPath) ?? UpdatesDirectory;
        string stagingDirectory = Path.Combine(directory, "staging");
        if (Directory.Exists(stagingDirectory))
        {
            Directory.Delete(stagingDirectory, recursive: true);
        }

        UpdateDownloader.ExtractDeltaPackage(deltaPath, stagingDirectory);
        string scriptPath = Path.Combine(directory, "apply-update.ps1");
        File.WriteAllText(scriptPath, BuildApplyScript(stagingDirectory, installRoot), Encoding.UTF8);

        ProcessStartInfo startInfo = new("powershell.exe")
        {
            UseShellExecute = true,
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
            WindowStyle = ProcessWindowStyle.Hidden
        };

        if (RequiresElevation(installRoot))
        {
            startInfo.Verb = "runas";
        }

        if (Process.Start(startInfo) is null)
        {
            throw new InvalidOperationException("The update helper could not be started.");
        }
    }

    private static void StartInstaller(string installerPath)
    {
        ProcessStartInfo startInfo = new(installerPath, "/SILENT /CLOSEAPPLICATIONS /RESTARTAPPLICATIONS /NORESTART")
        {
            UseShellExecute = true
        };

        if (Process.Start(startInfo) is null)
        {
            throw new InvalidOperationException("The installer could not be started.");
        }
    }

    private static string BuildApplyScript(string stagingDirectory, string installRoot)
    {
        string source = EscapePowerShell(stagingDirectory);
        string target = EscapePowerShell(installRoot);

        StringBuilder script = new();
        script.AppendLine("$ErrorActionPreference = 'Stop'");
        script.AppendLine("Start-Sleep -Milliseconds 1500");
        script.Append("$source = '").Append(source).AppendLine("'");
        script.Append("$target = '").Append(target).AppendLine("'");
        script.Append("$service = '").Append(ServiceName).AppendLine("'");
        script.AppendLine("try { & sc.exe stop $service | Out-Null } catch { }");
        script.AppendLine("Start-Sleep -Milliseconds 800");
        script.AppendLine("$removedList = Join-Path $source 'removed-files.txt'");
        script.AppendLine("if (Test-Path $removedList) {");
        script.AppendLine("  Get-Content $removedList | ForEach-Object {");
        script.AppendLine("    if ([string]::IsNullOrWhiteSpace($_) -or $_.StartsWith('#')) { return }");
        script.AppendLine("    $removedPath = Join-Path $target $_");
        script.AppendLine("    if (Test-Path $removedPath) { Remove-Item -LiteralPath $removedPath -Force }");
        script.AppendLine("  }");
        script.AppendLine("}");
        script.AppendLine("Copy-Item -Path (Join-Path $source '*') -Destination $target -Recurse -Force");
        script.AppendLine("$removedListCopy = Join-Path $target 'removed-files.txt'");
        script.AppendLine("if (Test-Path $removedListCopy) { Remove-Item -LiteralPath $removedListCopy -Force }");
        script.AppendLine("try { & sc.exe start $service | Out-Null } catch { }");
        script.AppendLine("Start-Process -FilePath (Join-Path $target 'app\\RedMonitor.App.exe')");
        script.AppendLine("Remove-Item -LiteralPath $source -Recurse -Force -ErrorAction SilentlyContinue");
        return script.ToString();
    }

    private static string EscapePowerShell(string value) => value.Replace("'", "''", StringComparison.Ordinal);

    private static string GetInstallRoot()
    {
        DirectoryInfo? appDirectory = new(AppContext.BaseDirectory);
        return appDirectory.Parent?.FullName ?? AppContext.BaseDirectory;
    }

    private static bool IsInstalledLayout()
    {
        DirectoryInfo? appDirectory = new(AppContext.BaseDirectory);
        DirectoryInfo? installRoot = appDirectory.Parent;
        return installRoot is not null &&
            Directory.Exists(Path.Combine(installRoot.FullName, "service")) &&
            Directory.Exists(Path.Combine(installRoot.FullName, "cli"));
    }

    private static bool RequiresElevation(string installRoot)
    {
        string[] protectedRoots =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
        ];

        foreach (string root in protectedRoots)
        {
            if (!string.IsNullOrWhiteSpace(root) &&
                installRoot.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static Version ResolveCurrentVersion()
    {
        Version? version = Assembly.GetEntryAssembly()?.GetName().Version;
        return version is null
            ? new Version(0, 1, 0)
            : new Version(Math.Max(0, version.Major), Math.Max(0, version.Minor), Math.Max(0, version.Build));
    }

    private static string FormatVersion(Version version) =>
        $"{Math.Max(0, version.Major)}.{Math.Max(0, version.Minor)}.{Math.Max(0, version.Build)}";

    private string BuildAvailableMessage()
    {
        UpdateDelta? delta = _manifest?.FindDelta(CurrentVersion);
        return delta is not null && IsInstalledLayout()
            ? $"Delta update v{LatestVersion} available — {delta.ChangedFileCount} changed file(s), about {ByteFormatter.FormatBytes((ulong)Math.Max(0, delta.Size))}."
            : $"Update v{LatestVersion} available from GitHub Releases.";
    }

    private void SetProgress(double value)
    {
        double clamped = Math.Clamp(value, 0.0, 1.0);
        Progress = clamped;
        if (clamped - _lastReportedProgress < 0.01 && clamped < 1.0)
        {
            return;
        }

        _lastReportedProgress = clamped;
        RaiseStateChanged();
    }

    private void SetState(AppUpdateState state, string? message)
    {
        State = state;
        Message = message;
        RaiseStateChanged();
    }

    private void RaiseStateChanged() => StateChanged?.Invoke(this, EventArgs.Empty);
}
