namespace ForrestSteamManager.Core.Models;

public enum ServerState
{
    Unknown,
    Stopped,
    Starting,
    Running,
    Stopping,
    Updating,
    Installing,
    Crashed,
    Error
}
