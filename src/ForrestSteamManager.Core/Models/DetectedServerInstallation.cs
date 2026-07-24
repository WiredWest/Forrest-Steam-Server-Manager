namespace ForrestSteamManager.Core.Models;

public sealed class DetectedServerInstallation
{
    public Guid DetectionId { get; set; } = Guid.NewGuid();
    public string DisplayName { get; set; } = string.Empty;
    public string GameProfileId { get; set; } = "generic-steamcmd";
    public int? SteamAppId { get; set; }
    public string InstallDirectory { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;
    public string LaunchArguments { get; set; } = string.Empty;
    public string StopCommand { get; set; } = "quit";
    public Dictionary<string, int> Ports { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> ConfigurationFiles { get; set; } = [];
    public List<string> MapDirectories { get; set; } = [];
    public List<string> SaveDirectories { get; set; } = [];
    public string DetectionSource { get; set; } = string.Empty;
    public int ConfidencePercent { get; set; }
    public bool RequiresReview { get; set; }
    public bool AlreadyRegistered { get; set; }
    public List<string> Notes { get; set; } = [];
}

public sealed class ServerDiscoveryRequest
{
    public List<string> AdditionalRoots { get; set; } = [];
    public bool IncludeCommonLocations { get; set; } = true;
    public bool IncludeSteamLibraries { get; set; } = true;
}
