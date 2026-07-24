namespace ForrestSteamManager.Core.Models;

public sealed class ServerInstallRequest
{
    public ServerInstance Server { get; set; } = new();
    public SteamCmdInstallOptions Options { get; set; } = new();
}

public sealed class ServerInstallResult
{
    public ServerInstance Server { get; set; } = new();
    public string InstallLogPath { get; set; } = string.Empty;
    public bool ExecutableDetected { get; set; }
    public bool Started { get; set; }
}
