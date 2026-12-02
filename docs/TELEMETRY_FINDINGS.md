# Phase 1 — Network Telemetry Findings & Limitations

## 1. Providers & APIs Implemented

| Layer | API / Provider | Elevation Required | Role in RedMonitor |
| --- | --- | --- | --- |
| Interface counters | IP Helper `GetIfTable2` (`MIB_IF_ROW2.InOctets`, `OutOctets`) | No | Authoritative per-adapter L2/L3 byte counters & bandwidth |
| Active sockets | IP Helper `GetExtendedTcpTable`, `GetExtendedUdpTable` (IPv4 & IPv6) | No | Active connections, owning PIDs, UDP fallback mapping |
| Process metadata | `OpenProcess` (`PROCESS_QUERY_LIMITED_INFORMATION`), `QueryFullProcessImageNameW`, `FileVersionInfo` | No (except protected PPL processes) | Executable path, publisher, PID-reuse detection via `StartTime` |
| Per-process traffic | Windows Kernel ETW (`KernelTraceEventParser.Keywords.NetworkTCPIP` via `TraceEvent`) | **Yes** (Administrator or `LocalSystem` service) | Per-packet/segment TCP & UDP IPv4/IPv6 byte attribution |

## 2. Key Technical Findings

1. **ETW Payload PID vs Header PID**:
   - `EtwNetworkTelemetryProvider` reads `data.ProcessID` from the TCP/IP ETW event payload rather than assuming the generic ETW event header identifies the originating process.
   - Kernel-owned or deferred packets can still arrive with `ProcessID <= 0`. RedMonitor treats those as unattributed unless matched by `(Protocol, LocalPort)` in the socket table, in which case `TrafficSnapshot` flags them with `IncludesEstimated = true`.
2. **Elevation Boundary**:
   - In a standard (Medium Mandatory Level) user shell, `GetIfTable2` and `GetExtendedTcpTable`/`GetExtendedUdpTable` succeed, while Kernel ETW (`NT Kernel Logger`) requires Administrator privileges or a `LocalSystem` Windows Service (planned for Phase 2).
   - When unprivileged, `RedMonitor.Cli` reports ETW as unavailable and continues adapter-level monitoring without fabricating per-process statistics.
3. **Avoiding Double-Counting**:
   - `IpHelperStatisticsProvider` filters out `MIB_IF_ROW2.InterfaceAndOperStatusFlags.FilterInterface` rows and separates `Loopback` / `Virtual` / `Vpn` adapters from physical NICs when computing total physical bandwidth.
4. **Why ETW Bytes Differ from `GetIfTable2` Octets**:
   - `GetIfTable2` (`InOctets` / `OutOctets`) counts link-layer/network octets including Ethernet/Wi-Fi framing, IP headers, TCP/UDP headers, retransmissions, and non-TCP/UDP protocols (ARP, ICMP, IGMP).
   - ETW `NetworkTCPIP` `size` reflects TCP/UDP payload/segment sizes at the transport boundary. Even with zero lost ETW events, ETW totals are expected to be slightly lower than `GetIfTable2` octets.
   - In the unprivileged CLI transfer test (`https://example.com/`), `HttpClient` received `577` HTTP payload bytes while `Wi-Fi` `GetIfTable2` recorded `In=7.31 KB, Out=1.89 KB` (TLS handshake, certificates, TCP/IP framing, and concurrent OS traffic).

## 3. Known Limitations (Phase 1)

- **Elevated ETW validation**: Because the current development shell runs at Medium Mandatory Level, live Kernel ETW packet capture must be validated in an elevated Administrator shell or once hosted inside `RedMonitor.Service` (`LocalSystem`) in Phase 2.
- **Non-TCP/UDP traffic**: Protocols such as ICMP/ICMPv6 or raw sockets are visible in `GetIfTable2` adapter counters but are not attributed to processes by `NetworkTCPIP` ETW events.
- **UDP receive attribution**: Incoming UDP datagrams can occasionally carry `ProcessID = 0` in kernel ETW payloads; socket-table fallback (`GetExtendedUdpTable`) is best-effort for bound ports and is explicitly marked as estimated.
