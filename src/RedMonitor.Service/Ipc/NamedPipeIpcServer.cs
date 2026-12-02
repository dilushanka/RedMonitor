using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RedMonitor.Core.Abstractions;
using RedMonitor.Core.Ipc;
using RedMonitor.Core.Models;
using RedMonitor.Core.Services;
using RedMonitor.Windows.Firewall;
using RedMonitor.Windows.IpHelper;
using RedMonitor.Windows.Processes;

namespace RedMonitor.Service.Ipc;

/// <summary>
/// Named Pipe IPC server with Windows ACL enforcement and strict command allowlisting.
/// </summary>
public sealed partial class NamedPipeIpcServer : BackgroundService
{
    private readonly string _pipeName;
    private readonly MonitoringState _state;
    private readonly ITrafficStore _store;
    private readonly IFirewallManager _firewall;
    private readonly ProcessResolver _processResolver;
    private readonly DnsResolverCache _dnsCache;
    private readonly ILogger<NamedPipeIpcServer> _logger;

    public NamedPipeIpcServer(
        MonitoringState state,
        ITrafficStore store,
        ILogger<NamedPipeIpcServer> logger,
        string pipeName = IpcConstants.DefaultPipeName,
        ProcessResolver? processResolver = null,
        DnsResolverCache? dnsCache = null,
        IFirewallManager? firewall = null)
    {
        _state = state;
        _store = store;
        _logger = logger;
        _pipeName = pipeName;
        _processResolver = processResolver ?? new ProcessResolver();
        _dnsCache = dnsCache ?? new DnsResolverCache();
        _firewall = firewall ?? new WfpFirewallManager();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        LogServerStarted(_logger, _pipeName);

        while (!stoppingToken.IsCancellationRequested)
        {
            NamedPipeServerStream server = CreateSecurePipeServer();
            try
            {
                await server.WaitForConnectionAsync(stoppingToken).ConfigureAwait(false);
                _ = HandleClientAsync(server, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                await server.DisposeAsync().ConfigureAwait(false);
                break;
            }
            catch (Exception ex)
            {
                await server.DisposeAsync().ConfigureAwait(false);
                LogAcceptError(_logger, ex);
                await Task.Delay(TimeSpan.FromMilliseconds(250), stoppingToken).ConfigureAwait(false);
            }
        }
    }

    private NamedPipeServerStream CreateSecurePipeServer()
    {
        PipeSecurity security = new();

        SecurityIdentifier systemSid = new(WellKnownSidType.LocalSystemSid, null);
        SecurityIdentifier adminsSid = new(WellKnownSidType.BuiltinAdministratorsSid, null);
        SecurityIdentifier authUsersSid = new(WellKnownSidType.AuthenticatedUserSid, null);
        SecurityIdentifier? currentUserSid = WindowsIdentity.GetCurrent().User;

        security.AddAccessRule(new PipeAccessRule(systemSid, PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(adminsSid, PipeAccessRights.FullControl, AccessControlType.Allow));
        if (currentUserSid is not null)
        {
            security.AddAccessRule(new PipeAccessRule(currentUserSid, PipeAccessRights.FullControl, AccessControlType.Allow));
        }

        security.AddAccessRule(new PipeAccessRule(authUsersSid, PipeAccessRights.ReadWrite, AccessControlType.Allow));

        return NamedPipeServerStreamAcl.Create(
            _pipeName,
            PipeDirection.InOut,
            NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            inBufferSize: 64 * 1024,
            outBufferSize: 64 * 1024,
            security);
    }

    private async Task HandleClientAsync(NamedPipeServerStream server, CancellationToken cancellationToken)
    {
        await using (server)
        {
            try
            {
                IpcRequest? request = await IpcFraming.ReadMessageAsync<IpcRequest>(server, cancellationToken).ConfigureAwait(false);
                if (request is null)
                {
                    return;
                }

                if (!Enum.IsDefined(request.Command))
                {
                    await IpcFraming.WriteMessageAsync(
                        server,
                        new IpcResponse<object>(false, "Unsupported IPC command.", null),
                        cancellationToken).ConfigureAwait(false);
                    return;
                }

                await DispatchAsync(server, request, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Shutdown in progress.
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                LogClientProtocolError(_logger, ex);
            }
        }
    }

    private async Task DispatchAsync(Stream stream, IpcRequest request, CancellationToken cancellationToken)
    {
        switch (request.Command)
        {
            case IpcCommand.Ping:
                await IpcFraming.WriteMessageAsync(stream, new IpcResponse<string>(true, null, "pong"), cancellationToken).ConfigureAwait(false);
                break;

            case IpcCommand.GetStatus:
                await IpcFraming.WriteMessageAsync(stream, new IpcResponse<ServiceStatusDto>(true, null, _state.GetStatus()), cancellationToken).ConfigureAwait(false);
                break;

            case IpcCommand.GetLiveSnapshot:
                await IpcFraming.WriteMessageAsync(stream, new IpcResponse<LiveSnapshotDto>(true, null, _state.GetLiveSnapshot()), cancellationToken).ConfigureAwait(false);
                break;

            case IpcCommand.GetAdapters:
                await IpcFraming.WriteMessageAsync(stream, new IpcResponse<IReadOnlyList<NetworkAdapterInfo>>(true, null, _state.GetAdapters()), cancellationToken).ConfigureAwait(false);
                break;

            case IpcCommand.GetActiveConnections:
                await IpcFraming.WriteMessageAsync(stream, new IpcResponse<IReadOnlyList<ActiveConnection>>(true, null, _state.GetConnections()), cancellationToken).ConfigureAwait(false);
                break;

            case IpcCommand.GetApplications:
                IReadOnlyList<StoredApplicationRecord> apps = await _store.GetApplicationsAsync(cancellationToken).ConfigureAwait(false);
                await IpcFraming.WriteMessageAsync(stream, new IpcResponse<IReadOnlyList<StoredApplicationRecord>>(true, null, apps), cancellationToken).ConfigureAwait(false);
                break;

            case IpcCommand.GetUsageTotals:
                UsageTotals totals = await _store.GetUsageTotalsAsync(DateTimeOffset.UtcNow, request.BillingStartDay, cancellationToken).ConfigureAwait(false);
                await IpcFraming.WriteMessageAsync(stream, new IpcResponse<UsageTotals>(true, null, totals), cancellationToken).ConfigureAwait(false);
                break;

            case IpcCommand.GetHistoryBuckets:
                DateTimeOffset to = request.ToUtc ?? DateTimeOffset.UtcNow;
                DateTimeOffset from = request.FromUtc ?? to.AddHours(-24);
                if (from > to)
                {
                    await IpcFraming.WriteMessageAsync(stream, new IpcResponse<IReadOnlyList<AdapterTrafficBucket>>(false, "Invalid time range: FromUtc > ToUtc.", null), cancellationToken).ConfigureAwait(false);
                    return;
                }

                IReadOnlyList<AdapterTrafficBucket> buckets = await _store.GetAdapterBucketsAsync(from, to, request.InterfaceLuid, cancellationToken).ConfigureAwait(false);
                await IpcFraming.WriteMessageAsync(stream, new IpcResponse<IReadOnlyList<AdapterTrafficBucket>>(true, null, buckets), cancellationToken).ConfigureAwait(false);
                break;

            case IpcCommand.GetAppHistoryBuckets:
                DateTimeOffset appTo = request.ToUtc ?? DateTimeOffset.UtcNow;
                DateTimeOffset appFrom = request.FromUtc ?? appTo.AddHours(-24);
                if (appFrom > appTo)
                {
                    await IpcFraming.WriteMessageAsync(stream, new IpcResponse<IReadOnlyList<AppTrafficBucket>>(false, "Invalid time range: FromUtc > ToUtc.", null), cancellationToken).ConfigureAwait(false);
                    return;
                }

                IReadOnlyList<AppTrafficBucket> appBuckets = await _store.GetAppBucketsAsync(appFrom, appTo, request.SearchFilter, cancellationToken).ConfigureAwait(false);
                await IpcFraming.WriteMessageAsync(stream, new IpcResponse<IReadOnlyList<AppTrafficBucket>>(true, null, appBuckets), cancellationToken).ConfigureAwait(false);
                break;

            case IpcCommand.GetConnectionViews:
                IReadOnlyList<ActiveConnection> rawConnections = _state.GetConnections();
                DateTimeOffset now = DateTimeOffset.UtcNow;
                List<ConnectionViewDto> views = new(rawConnections.Count);
                foreach (ActiveConnection conn in rawConnections)
                {
                    ApplicationIdentity id = _processResolver.Resolve(conn.ProcessId);
                    string? hostname = _dnsCache.GetOrScheduleResolve(conn.RemoteAddress, now);
                    views.Add(new ConnectionViewDto(
                        conn.ProcessId,
                        id.ProcessName,
                        conn.Protocol,
                        conn.LocalAddress.ToString(),
                        conn.LocalPort,
                        conn.RemoteAddress.ToString(),
                        conn.RemotePort,
                        hostname,
                        conn.State,
                        conn.ObservedAtUtc));
                }

                await IpcFraming.WriteMessageAsync(stream, new IpcResponse<IReadOnlyList<ConnectionViewDto>>(true, null, views), cancellationToken).ConfigureAwait(false);
                break;

            case IpcCommand.GetUsageSettings:
                DataUsageSettings usageSettings = await _store.GetUsageSettingsAsync(cancellationToken).ConfigureAwait(false);
                await IpcFraming.WriteMessageAsync(stream, new IpcResponse<DataUsageSettings>(true, null, usageSettings), cancellationToken).ConfigureAwait(false);
                break;

            case IpcCommand.SaveUsageSettings:
                if (request.UsageSettings is null)
                {
                    await IpcFraming.WriteMessageAsync(stream, new IpcResponse<bool>(false, "UsageSettings payload is required.", false), cancellationToken).ConfigureAwait(false);
                    return;
                }

                await _store.SaveUsageSettingsAsync(request.UsageSettings, cancellationToken).ConfigureAwait(false);
                await IpcFraming.WriteMessageAsync(stream, new IpcResponse<bool>(true, null, true), cancellationToken).ConfigureAwait(false);
                break;

            case IpcCommand.GetAlerts:
                IReadOnlyList<AlertRecord> alerts = await _store.GetAlertsAsync(200, cancellationToken).ConfigureAwait(false);
                await IpcFraming.WriteMessageAsync(stream, new IpcResponse<IReadOnlyList<AlertRecord>>(true, null, alerts), cancellationToken).ConfigureAwait(false);
                break;

            case IpcCommand.AcknowledgeAllAlerts:
                await _store.AcknowledgeAllAlertsAsync(cancellationToken).ConfigureAwait(false);
                await IpcFraming.WriteMessageAsync(stream, new IpcResponse<bool>(true, null, true), cancellationToken).ConfigureAwait(false);
                break;

            case IpcCommand.GetFirewallRules:
                IReadOnlyList<FirewallRuleRecord> rules = await _store.GetFirewallRulesAsync(cancellationToken).ConfigureAwait(false);
                await IpcFraming.WriteMessageAsync(stream, new IpcResponse<IReadOnlyList<FirewallRuleRecord>>(true, null, rules), cancellationToken).ConfigureAwait(false);
                break;

            case IpcCommand.UpsertFirewallRule:
                if (request.FirewallRule is null || string.IsNullOrWhiteSpace(request.FirewallRule.ExecutablePath))
                {
                    await IpcFraming.WriteMessageAsync(stream, new IpcResponse<bool>(false, "Valid FirewallRule with ExecutablePath is required.", false), cancellationToken).ConfigureAwait(false);
                    return;
                }

                try
                {
                    await _firewall.ApplyRuleAsync(request.FirewallRule, cancellationToken).ConfigureAwait(false);
                    await _store.UpsertFirewallRuleAsync(request.FirewallRule, cancellationToken).ConfigureAwait(false);
                    AlertType fwAlertType = request.FirewallRule.Action == FirewallAction.Block
                        ? AlertType.ApplicationBlocked
                        : AlertType.ApplicationAllowed;
                    await _store.AddAlertsAsync([
                        new AlertRecord(
                            0,
                            DateTimeOffset.UtcNow,
                            fwAlertType,
                            $"Firewall Rule Updated ({Path.GetFileName(request.FirewallRule.ExecutablePath)})",
                            $"Rule {request.FirewallRule.Action} ({request.FirewallRule.Direction}, Enabled={request.FirewallRule.Enabled}).",
                            false)
                    ], cancellationToken).ConfigureAwait(false);
                    await IpcFraming.WriteMessageAsync(stream, new IpcResponse<bool>(true, null, true), cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or UnauthorizedAccessException)
                {
                    await IpcFraming.WriteMessageAsync(stream, new IpcResponse<bool>(false, $"WFP error: {ex.Message}", false), cancellationToken).ConfigureAwait(false);
                }
                break;

            case IpcCommand.DeleteFirewallRule:
                if (request.FirewallRuleId is null)
                {
                    await IpcFraming.WriteMessageAsync(stream, new IpcResponse<bool>(false, "FirewallRuleId is required.", false), cancellationToken).ConfigureAwait(false);
                    return;
                }

                try
                {
                    await _firewall.RemoveRuleAsync(request.FirewallRuleId.Value, cancellationToken).ConfigureAwait(false);
                    await _store.DeleteFirewallRuleAsync(request.FirewallRuleId.Value, cancellationToken).ConfigureAwait(false);
                    await IpcFraming.WriteMessageAsync(stream, new IpcResponse<bool>(true, null, true), cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or UnauthorizedAccessException)
                {
                    await IpcFraming.WriteMessageAsync(stream, new IpcResponse<bool>(false, $"WFP error: {ex.Message}", false), cancellationToken).ConfigureAwait(false);
                }
                break;

            case IpcCommand.RecoverFirewallRules:
                try
                {
                    int removed = await _firewall.RemoveAllRedMonitorRulesAsync(cancellationToken).ConfigureAwait(false);
                    await IpcFraming.WriteMessageAsync(stream, new IpcResponse<int>(true, null, removed), cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or UnauthorizedAccessException)
                {
                    await IpcFraming.WriteMessageAsync(stream, new IpcResponse<int>(false, $"WFP recovery error: {ex.Message}", 0), cancellationToken).ConfigureAwait(false);
                }
                break;

            case IpcCommand.GetLanDevices:
                IReadOnlyList<LanDeviceDto> devices = ArpDeviceScanner.GetNeighborDevices()
                    .Select(d => new LanDeviceDto(d.IpAddress, d.MacAddress, d.State, d.InterfaceIndex))
                    .ToList();
                await IpcFraming.WriteMessageAsync(stream, new IpcResponse<IReadOnlyList<LanDeviceDto>>(true, null, devices), cancellationToken).ConfigureAwait(false);
                break;

            case IpcCommand.BackupDatabase:
                string backupDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    "RedMonitor",
                    "Backups");
                string backupPath = Path.Combine(backupDir, $"redmonitor_backup_{DateTime.UtcNow:yyyyMMdd_HHmmss}.db");
                await _store.BackupDatabaseAsync(backupPath, cancellationToken).ConfigureAwait(false);
                await IpcFraming.WriteMessageAsync(stream, new IpcResponse<string>(true, null, backupPath), cancellationToken).ConfigureAwait(false);
                break;

            default:
                await IpcFraming.WriteMessageAsync(stream, new IpcResponse<object>(false, "Unsupported IPC command.", null), cancellationToken).ConfigureAwait(false);
                break;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Named Pipe IPC server listening on pipe '{PipeName}'.")]
    private static partial void LogServerStarted(ILogger logger, string pipeName);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Error accepting IPC client connection.")]
    private static partial void LogAcceptError(ILogger logger, Exception ex);

    [LoggerMessage(Level = LogLevel.Debug, Message = "IPC client protocol/IO error.")]
    private static partial void LogClientProtocolError(ILogger logger, Exception ex);
}
