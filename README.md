<p align="center">
  <img src="assets/RedMonitor-logo.png" alt="RedMonitor Logo" width="120" />
</p>

<h1 align="center">RedMonitor</h1>

<p align="center">
  An independent, privacy-first, open-source Windows network monitoring, data usage tracking, and application firewall desktop application built with <strong>.NET 10</strong>, <strong>WinUI 3</strong>, <strong>ETW</strong>, <strong>IP Helper</strong>, <strong>SQLite</strong>, and <strong>Windows Filtering Platform (WFP)</strong>.
</p>

<p align="center">
  <a href="https://github.com/dilushanka/RedMonitor/actions/workflows/ci.yml"><img src="https://github.com/dilushanka/RedMonitor/actions/workflows/ci.yml/badge.svg" alt="RedMonitor CI" /></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-crimson.svg" alt="MIT License" /></a>
</p>

---

## Features

- **Real-Time Network Dashboard**:
  - Live download & upload speeds, peak rates, today/monthly/total consumption, active connections, and active NIC count.
  - **3-Mode Traffic Monitor**: Switch between **Graph** (`60s`, `5m`, `1h`, `3h`, `24h`, `7d`, `30d` with Pause/Resume/Clear), **4-Column Breakdown** (Apps, Hosts, Traffic Type, Countries + WAN/LAN counts), and **World Map**.
  - **Multi-Adapter Support**: Monitor Ethernet, Wi-Fi, VPN, and virtual adapters individually or aggregated across physical NICs without double-counting.
- **System Tray & Taskbar Speed Widget**:
  - Native Windows notification-area icon with live speed tooltip, click-to-restore, and quick context menu.
  - Compact always-on-top **Taskbar Speed Widget** anchored near the bottom-right taskbar corner.
- **Applications & Active Connections**:
  - Per-application usage history, search, sorting, executable path & publisher resolution, and PID-reuse protection.
  - Active IPv4/IPv6 TCP & UDP connections with non-blocking cached reverse-DNS resolution and passive LAN device discovery (`GetIpNetTable2`).
- **Data Usage Limits & Alert Engine**:
  - Daily and monthly data limits, custom billing-cycle start day, configurable threshold alerts (`50%`, `75%`, `90%`, `100%`), cooldown deduplication, and snooze.
- **Application-Level Firewall (WFP)**:
  - Transactional user-mode Windows Filtering Platform rules (outbound/inbound block or allow) scoped strictly to RedMonitor's dedicated provider/sublayer GUIDs, with one-click rule recovery.
- **Local-First & Privacy-Focused**:
  - Background `RedMonitorService` (`LocalSystem`) collects telemetry even when the UI is closed and persists time-bucketed data to local SQLite (WAL mode) with CSV/JSON export and online backup.
  - Zero cloud accounts, zero remote telemetry, and optional GeoIP disabled by default (never querying private/LAN/loopback IPs).
- **Built-In GitHub Update Checker**:
  - Check for newer releases directly from **About RedMonitor**, or enable background auto-download in **Settings**.
  - Delta packages download only changed files when a release publishes them, falling back to the full installer otherwise. All downloads are SHA-256 verified.
- **Privacy Controls**:
  - Hide live network speed numbers everywhere (dashboard, tray tooltip, floating widget) and preview them for 10 seconds on demand.

---

## Solution Structure

```text
src/
  RedMonitor.App/       WinUI 3 desktop client, tray icon, and taskbar speed widget
  RedMonitor.Service/   Background Windows Service, ETW/IP Helper pipeline, & Named Pipe IPC
  RedMonitor.Core/      Platform-agnostic domain models, calculations, alerts, & IPC contracts
  RedMonitor.Windows/   ETW, IP Helper (GetIfTable2, TCP/UDP, ARP), process resolver, & WFP
  RedMonitor.Storage/   SQLite database, versioned migrations, & batched persistence
  RedMonitor.Cli/       Phase 1 command-line telemetry & transfer-test prototype
tests/
  RedMonitor.Core.Tests/        xUnit unit tests
  RedMonitor.IntegrationTests/  xUnit integration tests (IP Helper, SQLite, Named Pipes, WFP)
installer/
  RedMonitor.iss        Inno Setup 6 Windows installer script
scripts/
  publish-release.ps1   Self-contained win-x64 release publisher
  build-installer.ps1   Publishes Release binaries and compiles Setup .exe
  build-update-package.ps1 Creates a delta ZIP + update-manifest.json for GitHub Releases
  install-service.ps1   Registers & starts RedMonitorService (LocalSystem)
  uninstall-service.ps1 Stops & removes RedMonitorService
docs/
  ARCHITECTURE.md       System architecture, IPC boundaries, & security design
  TELEMETRY_FINDINGS.md ETW vs IP Helper accuracy & elevation findings
```

---

## Prerequisites

- **OS**: Windows 10 (1809 / build 17763 or later) or Windows 11 (x64)
- **SDK**: [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (pinned via `global.json`)
- **Installer (optional)**: [Inno Setup 6](https://jrsoftware.org/isinfo.php) (to compile `RedMonitor-Setup-0.2.1-x64.exe`)

---

## Building & Testing

```powershell
dotnet restore RedMonitor.slnx
dotnet build RedMonitor.slnx --no-restore -c Release
dotnet test RedMonitor.slnx --no-build -c Release
```

### Running Locally for Development

1. **Terminal 1** (run PowerShell as **Administrator** for Kernel ETW & WFP firewall rules):
   ```powershell
   dotnet run --project src/RedMonitor.Service/RedMonitor.Service.csproj
   ```
2. **Terminal 2** (standard user):
   ```powershell
   dotnet run --project src/RedMonitor.App/RedMonitor.App.csproj
   ```

### Building the Windows Installer (`.exe`)

```powershell
.\scripts\build-installer.ps1
```
Output: `artifacts\installer\RedMonitor-Setup-0.2.1-x64.exe`

### Building an Incremental Update Package

The app prefers a `update-manifest.json` asset published with a GitHub release. When the manifest
contains a delta matching the installed version, only changed files are downloaded.

```powershell
# Publish the new build, then compare it with the previously released folder.
.\scripts\publish-release.ps1

.\scripts\build-update-package.ps1 `
  -FromVersion 0.2.0 `
  -PreviousReleaseRoot C:\path\to\previous\release
```

Outputs:

- `artifacts\updates\RedMonitor-0.2.0-to-0.2.1-delta.zip`
- `artifacts\updates\update-manifest.json`

Upload both files (plus the full installer) to the matching GitHub release. Re-running the script
for additional source versions merges their deltas into the same manifest.

---

## Documentation & Policies

- [Architecture](docs/ARCHITECTURE.md)
- [Telemetry Findings & Limitations](docs/TELEMETRY_FINDINGS.md)
- [Changelog](CHANGELOG.md)
- [Privacy Policy](PRIVACY.md)
- [Security Policy](SECURITY.md)
- [Contributing](CONTRIBUTING.md)
- [Code of Conduct](CODE_OF_CONDUCT.md)
- [Third-Party Notices](THIRD-PARTY-NOTICES.md)

## License

Licensed under the [MIT License](LICENSE).
