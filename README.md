# RedMonitor

An independent, open-source Windows network monitoring, data usage tracking, and application-level firewall desktop application built with .NET 10, WinUI 3, ETW, IP Helper, SQLite, and Windows Filtering Platform (WFP).

> **Status:** v0.1.0 — Phases 0–8 Implemented (Ready for Review & Release)

## Goals

- Real-time upload and download speeds across multiple network adapters (Ethernet, Wi-Fi, VPN, virtual).
- Application-level traffic attribution via Windows ETW, correlated with IP Helper (`GetIfTable2`, `GetExtendedTcpTable`, `GetExtendedUdpTable`).
- Continuous background monitoring via a least-privilege Windows Service when the desktop UI is closed.
- Local-first SQLite history, usage limits, alerts, and CSV/JSON exports with zero mandatory cloud accounts or telemetry.
- Application-level firewall controls via dedicated Windows Filtering Platform (WFP) provider/sublayer rules.

## Solution Structure

```text
src/
  RedMonitor.App/       WinUI 3 desktop client
  RedMonitor.Service/   Background Windows Service & IPC host
  RedMonitor.Core/      Domain models, abstractions, traffic/usage/alert logic
  RedMonitor.Windows/   ETW, IP Helper, TCP/UDP table, and WFP integrations
  RedMonitor.Storage/   SQLite persistence and migrations
tests/
  RedMonitor.Core.Tests/        Unit tests for Core logic
  RedMonitor.IntegrationTests/  Integration tests for Windows, Storage, and IPC
docs/
  ARCHITECTURE.md       System architecture, boundaries, and telemetry design
```

## Prerequisites

- Windows 10 (1809 / build 17763 or later) or Windows 11 (x64)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (pinned via `global.json`)

## Building & Testing

```powershell
dotnet restore RedMonitor.slnx
dotnet build RedMonitor.slnx --no-restore -c Release
dotnet test RedMonitor.slnx --no-build -c Release
```

## Roadmap

- **Phase 0:** Project foundation, solution structure, API boundaries, initial docs & tests
- **Phase 1:** Network monitoring engine (ETW + IP Helper CLI prototype & accuracy validation)
- **Phase 2:** Background Windows Service, SQLite storage, and Named Pipe IPC
- **Phase 3:** WinUI 3 desktop application and live dashboard
- **Phase 4:** Applications, connections, and network history
- **Phase 5:** Data usage limits and alerts
- **Phase 6:** Windows Filtering Platform (WFP) firewall module
- **Phase 7:** Network device scanner, optional GeoIP, tray controls, advanced settings
- **Phase 8:** Full testing, security audit, installer, CI/CD, and public release

## License

Licensed under the [MIT License](LICENSE).
