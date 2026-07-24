using System.Buffers.Binary;
using System.Text.Json;

namespace ForrestSteamManager.Ipc;

public static class NamedPipeJsonProtocol
{
    private const int HeaderLength = sizeof(int);
    private const int MaximumPayloadLength = 64 * 1024 * 1024;

    public static async Task WriteAsync<T>(
        Stream stream,
        T value,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);

        var payload = JsonSerializer.SerializeToUtf8Bytes(
            value,
            ForrestSteamManager.Core.JsonDefaults.Options);

        if (payload.Length <= 0 || payload.Length > MaximumPayloadLength)
        {
            throw new InvalidDataException(
                $"IPC payload length {payload.Length:N0} is outside the supported range.");
        }

        var header = new byte[HeaderLength];
        BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);

        await stream.WriteAsync(header.AsMemory(), cancellationToken);
        await stream.WriteAsync(payload.AsMemory(), cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    public static async Task<T?> ReadAsync<T>(
        Stream stream,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);

        var header = new byte[HeaderLength];
        var firstRead = await stream.ReadAsync(header.AsMemory(), cancellationToken);
        if (firstRead == 0)
        {
            return default;
        }

        await ReadRemainingAsync(
            stream,
            header,
            firstRead,
            HeaderLength,
            cancellationToken);

        var payloadLength = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (payloadLength <= 0 || payloadLength > MaximumPayloadLength)
        {
            throw new InvalidDataException(
                $"IPC payload header declared an invalid length of {payloadLength:N0} bytes.");
        }

        var payload = new byte[payloadLength];
        await ReadRemainingAsync(
            stream,
            payload,
            0,
            payloadLength,
            cancellationToken);

        return JsonSerializer.Deserialize<T>(
            payload,
            ForrestSteamManager.Core.JsonDefaults.Options);
    }

    private static async Task ReadRemainingAsync(
        Stream stream,
        byte[] buffer,
        int bytesAlreadyRead,
        int totalBytesRequired,
        CancellationToken cancellationToken)
    {
        var offset = bytesAlreadyRead;
        while (offset < totalBytesRequired)
        {
            var bytesRead = await stream.ReadAsync(
                buffer.AsMemory(offset, totalBytesRequired - offset),
                cancellationToken);

            if (bytesRead == 0)
            {
                throw new EndOfStreamException(
                    $"The IPC connection closed after {offset:N0} of {totalBytesRequired:N0} required bytes were received.");
            }

            offset += bytesRead;
        }
    }
}
