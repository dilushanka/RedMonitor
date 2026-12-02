using Microsoft.Extensions.Logging.Abstractions;
using RedMonitor.Core.Ipc;
using RedMonitor.Core.Models;
using RedMonitor.Service;
using RedMonitor.Service.Ipc;
using RedMonitor.Storage;
using Xunit;

namespace RedMonitor.IntegrationTests;

public sealed class NamedPipeIpcTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _dbPath;

    public NamedPipeIpcTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"RedMonitorIpcTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "redmonitor.db");
    }

    [Fact]
    public async Task NamedPipeServerAndClient_ExchangeTypedRequestsAndValidateInputs()
    {
        SqliteTrafficStore store = new(new StorageOptions { DatabasePath = _dbPath });
        await store.InitializeAsync(CancellationToken.None);

        MonitoringState state = new();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        state.Update(
            new LiveSnapshotDto(now, 1024, 256, new UsageTotals(10, 5, 10, 5, 10, 5), [], [], 3, 1, false),
            new ServiceStatusDto(false, 0, 0, now.AddMinutes(-1), now, 1, 3),
            [],
            []);

        string pipeName = $"RedMonitor.Test.{Guid.NewGuid():N}";
        using NamedPipeIpcServer server = new(state, store, NullLogger<NamedPipeIpcServer>.Instance, pipeName);
        await server.StartAsync(CancellationToken.None);

        try
        {
            NamedPipeIpcClient client = new(pipeName);

            IpcResponse<string> ping = await client.SendAsync<string>(new IpcRequest(IpcCommand.Ping));
            Assert.True(ping.Success);
            Assert.Equal("pong", ping.Data);

            IpcResponse<LiveSnapshotDto> live = await client.SendAsync<LiveSnapshotDto>(new IpcRequest(IpcCommand.GetLiveSnapshot));
            Assert.True(live.Success);
            Assert.NotNull(live.Data);
            Assert.Equal(1024, live.Data.DownloadBytesPerSecond);
            Assert.Equal(3, live.Data.ActiveConnections);

            IpcResponse<IReadOnlyList<AdapterTrafficBucket>> invalidRange = await client.SendAsync<IReadOnlyList<AdapterTrafficBucket>>(
                new IpcRequest(IpcCommand.GetHistoryBuckets, FromUtc: now, ToUtc: now.AddHours(-1)));
            Assert.False(invalidRange.Success);
            Assert.Contains("Invalid time range", invalidRange.Error, StringComparison.Ordinal);
        }
        finally
        {
            await server.StopAsync(CancellationToken.None);
        }
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch (IOException)
        {
            // Ignore transient SQLite file lock on test cleanup.
        }
    }
}
