# Changelog

All notable changes to RedMonitor will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.1.0] - 2026-12-02

### Added
- **Phase 0**: Modular .NET 10 solution (`RedMonitor.slnx`), centralized props/packages, core abstractions, xUnit test projects, and open-source documentation.
- **Phase 1**: ETW `NetworkTCPIP` telemetry provider (`TraceEvent`), IP Helper `GetIfTable2` / `GetExtendedTcpTable` / `GetExtendedUdpTable`, `ProcessResolver` with PID-reuse protection, `TrafficAggregator`, and `RedMonitor.Cli`.
- **Phase 2**: `RedMonitor.Service` Windows Service host, `SqliteTrafficStore` with WAL mode & versioned migrations, and ACL-enforced Named Pipe IPC (`NamedPipeIpcServer` / `NamedPipeIpcClient`).
- **Phase 3**: WinUI 3 desktop app (`RedMonitor.App`) with 10-section navigation shell, live vector `TrafficGraphControl`, KPI dashboard, adapter selector, and Light/Dark/System themes.
- **Phase 4**: `ApplicationsPage`, `ConnectionsPage` with non-blocking `DnsResolverCache`, `TrafficMonitorPage`, `HistoryPage`, and CSV/JSON `ReportExporter`.
- **Phase 5**: `DataUsagePage`, `AlertsPage`, `AlertEngine` with cooldown & snooze, and SQLite settings/alerts persistence.
- **Phase 6**: `WfpFirewallManager` using user-mode WFP (`fwpuclnt.dll`) with dedicated RedMonitor provider/sublayer GUIDs, transactional rules, recovery, and `FirewallPage`.
- **Phase 7**: `ArpDeviceScanner` (`GetIpNetTable2`), `IpAddressClassifier`, `StartupRegistration`, minimize-to-tray window behavior, database backup IPC, and retention pruning.
- **Phase 8**: GitHub Actions CI workflow (`.github/workflows/ci.yml`), issue/PR templates, and PowerShell service install/uninstall/publish scripts.
