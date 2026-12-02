# RedMonitor Architecture

## 1. Design Principles

1. **Privacy & Local-First:** All telemetry, connection history, and rules remain on the local machine. No cloud accounts or background telemetry uploads.
2. **Honest Telemetry:** Interface-level counters (`GetIfTable2` / `MIB_IF_ROW2`) and process-level ETW events measure different layers of the Windows networking stack. RedMonitor keeps them distinct, tracks lost ETW events, handles PID reuse/termination, and records unattributed traffic honestly rather than fabricating numbers.
3. **Least-Privilege Separation:** The background `RedMonitor.Service` collects telemetry and manages persistence/WFP; the unprivileged `RedMonitor.App` WinUI 3 client communicates with the service over authenticated Windows Named Pipes.
4. **Clean Module Boundaries:** `RedMonitor.Core` has zero Windows P/Invoke, SQLite, or UI dependencies, keeping all business logic unit-testable.

## 2. Module Dependency Graph

```text
RedMonitor.App (WinUI 3) ──────► RedMonitor.Core
                                        ▲
RedMonitor.Service (Worker) ────────────┼───► RedMonitor.Windows (ETW, IP Helper, WFP)
                                        │
                                        └───► RedMonitor.Storage (SQLite)
```

- **RedMonitor.Core**: Domain models (`TrafficSample`, `NetworkAdapterInfo`, `InterfaceCounters`, `ActiveConnection`, `ApplicationIdentity`), service contracts (`INetworkTelemetryProvider`, `IInterfaceStatisticsProvider`, `IConnectionEnumerator`, `IFirewallManager`, `ITrafficStore`), and pure calculations (`BandwidthCalculator`).
- **RedMonitor.Windows**: Native Windows API wrappers (ETW session/event parsing, IP Helper `GetIfTable2`, `GetExtendedTcpTable`, `GetExtendedUdpTable`, process path/publisher lookup, WFP user-mode management).
- **RedMonitor.Storage**: SQLite schema, migrations, batched event/bucket writes, and historical queries.
- **RedMonitor.Service**: Windows Service host (`BackgroundService`), bounded event queues, aggregation pipeline, and Named Pipe IPC server.
- **RedMonitor.App**: WinUI 3 desktop UI, live charts, system tray integration, and IPC client.

## 3. Security & IPC Boundaries

- Named Pipe IPC will enforce Windows ACLs restricting access appropriately and validate every request DTO.
- No arbitrary command execution is exposed over IPC.
- WFP firewall rules will use a dedicated RedMonitor provider GUID and sublayer GUID, transactional changes, and will never modify or delete unrelated Windows Defender Firewall rules.
