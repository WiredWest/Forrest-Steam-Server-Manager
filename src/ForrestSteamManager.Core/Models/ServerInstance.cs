namespace ForrestSteamManager.Core.Models;

public sealed class ServerInstance
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string DisplayName { get; set; } = "New Server";
    public string GameProfileId { get; set; } = "generic-steamcmd";
    public int? SteamAppIdOverride { get; set; }
    public string InstallDirectory { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;
    public string LaunchArguments { get; set; } = string.Empty;
    public string StopCommand { get; set; } = "quit";
    public bool AutoStart { get; set; }
    public bool RestartOnCrash { get; set; } = true;
    public Dictionary<string, int> Ports { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> ConfigurationFiles { get; set; } = [];
    public List<string> MapDirectories { get; set; } = [];
    public List<string> SaveDirectories { get; set; } = [];
    public bool ImportedFromScan { get; set; }
    public string DetectionSource { get; set; } = string.Empty;
    public int DetectionConfidence { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
