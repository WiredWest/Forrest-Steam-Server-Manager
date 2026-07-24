namespace ForrestSteamManager.Core.Models;

public sealed class ServerOverview
{
    public required ServerInstance Instance { get; init; }
    public ServerState State { get; init; }
    public int? ProcessId { get; init; }
    public DateTimeOffset? StartedAt { get; init; }
    public string? Detail { get; init; }
}
