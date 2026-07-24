using System.Text.Json;

namespace ForrestSteamManager.Ipc;

public sealed class IpcRequest
{
    public string Command { get; set; } = string.Empty;
    public JsonElement Payload { get; set; }

    public static IpcRequest Create<T>(string command, T payload)
    {
        return new IpcRequest
        {
            Command = command,
            Payload = JsonSerializer.SerializeToElement(payload, ForrestSteamManager.Core.JsonDefaults.Options)
        };
    }

    public static IpcRequest Create(string command)
    {
        return Create(command, new { });
    }
}
