using System.IO.Pipes;

namespace RedMonitor.Core.Ipc;

/// <summary>
/// Client for communicating with <c>RedMonitor.Service</c> over Windows Named Pipes.
/// </summary>
public sealed class NamedPipeIpcClient
{
    private readonly string _pipeName;

    public NamedPipeIpcClient(string pipeName = IpcConstants.DefaultPipeName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);
        _pipeName = pipeName;
    }

    public async Task<IpcResponse<T>> SendAsync<T>(
        IpcRequest request,
        TimeSpan? connectTimeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        int timeoutMs = (int)(connectTimeout ?? TimeSpan.FromSeconds(3)).TotalMilliseconds;

        await using NamedPipeClientStream client = new(
            ".",
            _pipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous);

        await client.ConnectAsync(timeoutMs, cancellationToken).ConfigureAwait(false);
        await IpcFraming.WriteMessageAsync(client, request, cancellationToken).ConfigureAwait(false);

        IpcResponse<T>? response = await IpcFraming.ReadMessageAsync<IpcResponse<T>>(client, cancellationToken).ConfigureAwait(false);
        return response ?? new IpcResponse<T>(false, "Empty IPC response from service.", default);
    }
}
