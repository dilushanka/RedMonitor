using System.Net;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Parsers.Kernel;
using Microsoft.Diagnostics.Tracing.Session;
using Microsoft.Extensions.Logging;
using RedMonitor.Core.Abstractions;
using RedMonitor.Core.Models;

namespace RedMonitor.Windows.Etw;

/// <summary>
/// Collects real-time TCP and UDP (IPv4 and IPv6) network telemetry using Windows Kernel ETW.
/// Uses the event payload's process ID field rather than the generic ETW event header.
/// </summary>
public sealed partial class EtwNetworkTelemetryProvider : INetworkTelemetryProvider
{
    private readonly ILogger<EtwNetworkTelemetryProvider>? _logger;
    private TraceEventSession? _session;
    private Task? _processingTask;

    public EtwNetworkTelemetryProvider(ILogger<EtwNetworkTelemetryProvider>? logger = null)
    {
        _logger = logger;
    }

    /// <summary>
    /// Returns true if the current process has sufficient privileges to start a Kernel ETW session.
    /// </summary>
    public static bool IsElevated() => TraceEventSession.IsElevated() == true;

    /// <inheritdoc />
    public long LostEventCount => _session?.Source.EventsLost ?? 0;

    /// <inheritdoc />
    public Task StartAsync(Action<TrafficSample> onSample, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(onSample);

        if (!IsElevated())
        {
            throw new UnauthorizedAccessException(
                "Kernel ETW network telemetry requires Administrator privileges (or LocalSystem service context).");
        }

        _session = new TraceEventSession(KernelTraceEventParser.KernelSessionName)
        {
            StopOnDispose = true
        };

        _session.EnableKernelProvider(KernelTraceEventParser.Keywords.NetworkTCPIP);

        KernelTraceEventParser kernel = _session.Source.Kernel;

        kernel.TcpIpSend += data => EmitSample(onSample, data.TimeStamp, data.ProcessID, TransportProtocol.Tcp, TrafficDirection.Outbound, data.saddr, data.sport, data.daddr, data.dport, data.size);
        kernel.TcpIpRecv += data => EmitSample(onSample, data.TimeStamp, data.ProcessID, TransportProtocol.Tcp, TrafficDirection.Inbound, data.daddr, data.dport, data.saddr, data.sport, data.size);

        kernel.TcpIpSendIPV6 += data => EmitSample(onSample, data.TimeStamp, data.ProcessID, TransportProtocol.Tcp, TrafficDirection.Outbound, data.saddr, data.sport, data.daddr, data.dport, data.size);
        kernel.TcpIpRecvIPV6 += data => EmitSample(onSample, data.TimeStamp, data.ProcessID, TransportProtocol.Tcp, TrafficDirection.Inbound, data.daddr, data.dport, data.saddr, data.sport, data.size);

        kernel.UdpIpSend += data => EmitSample(onSample, data.TimeStamp, data.ProcessID, TransportProtocol.Udp, TrafficDirection.Outbound, data.saddr, data.sport, data.daddr, data.dport, data.size);
        kernel.UdpIpRecv += data => EmitSample(onSample, data.TimeStamp, data.ProcessID, TransportProtocol.Udp, TrafficDirection.Inbound, data.daddr, data.dport, data.saddr, data.sport, data.size);

        kernel.UdpIpSendIPV6 += data => EmitSample(onSample, data.TimeStamp, data.ProcessID, TransportProtocol.Udp, TrafficDirection.Outbound, data.saddr, data.sport, data.daddr, data.dport, data.size);
        kernel.UdpIpRecvIPV6 += data => EmitSample(onSample, data.TimeStamp, data.ProcessID, TransportProtocol.Udp, TrafficDirection.Inbound, data.daddr, data.dport, data.saddr, data.sport, data.size);

        CancellationTokenRegistration ctr = cancellationToken.Register(() =>
        {
            try
            {
                _session?.Stop(noThrow: true);
            }
            catch (ObjectDisposedException)
            {
                // Session already disposed during shutdown.
            }
        });

        _processingTask = Task.Run(() =>
        {
            try
            {
                _session.Source.Process();
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                if (_logger is not null)
                {
                    LogProcessingError(_logger, ex);
                }

                throw;
            }
            finally
            {
                ctr.Dispose();
            }
        }, CancellationToken.None);

        return _processingTask;
    }

    private static void EmitSample(
        Action<TrafficSample> onSample,
        DateTime timestamp,
        int payloadProcessId,
        TransportProtocol protocol,
        TrafficDirection direction,
        IPAddress localAddress,
        int localPort,
        IPAddress remoteAddress,
        int remotePort,
        int size)
    {
        if (size <= 0)
        {
            return;
        }

        int? pid = payloadProcessId > 0 ? payloadProcessId : null;
        onSample(new TrafficSample(
            TimestampUtc: new DateTimeOffset(timestamp.ToUniversalTime(), TimeSpan.Zero),
            ProcessId: pid,
            Protocol: protocol,
            Direction: direction,
            LocalAddress: localAddress,
            LocalPort: localPort,
            RemoteAddress: remoteAddress,
            RemotePort: remotePort,
            ByteCount: (ulong)size,
            IsEstimated: false));
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_session is not null)
        {
            _session.Stop(noThrow: true);
            _session.Dispose();
            _session = null;
        }

        if (_processingTask is not null)
        {
            try
            {
                await _processingTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected on shutdown.
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "ETW network telemetry processing terminated unexpectedly.")]
    private static partial void LogProcessingError(ILogger logger, Exception ex);
}
