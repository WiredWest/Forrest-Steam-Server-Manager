using System.Text.Json;

namespace ForrestSteamManager.Ipc;

public sealed class IpcResponse
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public JsonElement Payload { get; set; }

    public static IpcResponse Ok<T>(T payload, string message = "OK")
    {
        return new IpcResponse
        {
            Success = true,
            Message = message,
            Payload = JsonSerializer.SerializeToElement(payload, ForrestSteamManager.Core.JsonDefaults.Options)
        };
    }

    public static IpcResponse Fail(string message)
    {
        return new IpcResponse
        {
            Success = false,
            Message = message,
            Payload = JsonSerializer.SerializeToElement(new { }, ForrestSteamManager.Core.JsonDefaults.Options)
        };
    }
}
