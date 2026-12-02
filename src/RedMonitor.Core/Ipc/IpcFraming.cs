using System.Buffers.Binary;
using System.Text.Json;

namespace RedMonitor.Core.Ipc;

/// <summary>
/// Length-prefixed UTF-8 JSON framing for Named Pipe IPC messages.
/// </summary>
public static class IpcFraming
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static async Task WriteMessageAsync<T>(Stream stream, T value, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);

        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(value, JsonOptions);
        if (payload.Length > IpcConstants.MaxMessageBytes)
        {
            throw new InvalidOperationException($"IPC message size {payload.Length} exceeds limit {IpcConstants.MaxMessageBytes}.");
        }

        byte[] lengthPrefix = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(lengthPrefix, payload.Length);

        await stream.WriteAsync(lengthPrefix, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public static async Task<T?> ReadMessageAsync<T>(Stream stream, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);

        byte[] lengthPrefix = new byte[4];
        int headerRead = await ReadExactAsync(stream, lengthPrefix, cancellationToken).ConfigureAwait(false);
        if (headerRead == 0)
        {
            return default;
        }

        int length = BinaryPrimitives.ReadInt32LittleEndian(lengthPrefix);
        if (length <= 0 || length > IpcConstants.MaxMessageBytes)
        {
            throw new InvalidDataException($"Invalid IPC frame length: {length}.");
        }

        byte[] payload = new byte[length];
        int bodyRead = await ReadExactAsync(stream, payload, cancellationToken).ConfigureAwait(false);
        if (bodyRead < length)
        {
            throw new EndOfStreamException("Unexpected end of stream while reading IPC payload.");
        }

        return JsonSerializer.Deserialize<T>(payload, JsonOptions);
    }

    private static async Task<int> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        int totalRead = 0;
        while (totalRead < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(totalRead, buffer.Length - totalRead), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return totalRead;
            }

            totalRead += read;
        }

        return totalRead;
    }
}
