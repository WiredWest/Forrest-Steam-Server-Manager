using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using ForrestSteamManager.Core;
using ForrestSteamManager.Ipc;

namespace ForrestSteamManager.Desktop.Services;

public sealed class ManagerPipeClient
{
    public async Task<IpcResponse> SendAsync(
        IpcRequest request,
        int timeoutMilliseconds = 2500,
        CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(timeoutMilliseconds);

        await using var pipe = new NamedPipeClientStream(
            serverName: ".",
            pipeName: PipeNames.Control,
            direction: PipeDirection.InOut,
            options: PipeOptions.Asynchronous);

        await pipe.ConnectAsync(timeout.Token);
        await NamedPipeJsonProtocol.WriteAsync(pipe, request, timeout.Token);

        return await NamedPipeJsonProtocol.ReadAsync<IpcResponse>(pipe, timeout.Token)
            ?? IpcResponse.Fail("The service returned no response.");
    }

    public async Task<T> SendForPayloadAsync<T>(
        IpcRequest request,
        int timeoutMilliseconds = 2500,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(request, timeoutMilliseconds, cancellationToken);
        if (!response.Success)
        {
            throw new InvalidOperationException(response.Message);
        }

        return response.Payload.Deserialize<T>(JsonDefaults.Options)
            ?? throw new InvalidDataException("The service response could not be read.");
    }
}
