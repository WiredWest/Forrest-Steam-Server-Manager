namespace ForrestSteamManager.Profiles.Models;

public sealed class GameProfile
{
    public int ProfileVersion { get; set; } = 1;
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = "Other";
    public string Publisher { get; set; } = string.Empty;
    public int SteamAppId { get; set; }
    public string LoginMode { get; set; } = "anonymous";
    public bool Featured { get; set; }
    public bool Curated { get; set; } = true;
    public bool SupportsWindows { get; set; } = true;
    public bool SupportsLinux { get; set; }
    public string InstallFolderName { get; set; } = string.Empty;
    public string InstallNotes { get; set; } = string.Empty;
    public string CatalogSource { get; set; } = "bundled";
    public Dictionary<string, string> Executables { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> ExecutableSearchPatterns { get; set; } = [];
    public List<string> LaunchArguments { get; set; } = [];
    public List<string> SuggestedBranches { get; set; } = ["public"];
    public List<PortDefinition> Ports { get; set; } = [];
    public List<ConfigurationFileDefinition> ConfigurationFiles { get; set; } = [];
    public List<string> SaveDirectories { get; set; } = [];
    public string QueryProtocol { get; set; } = "none";
    public string RconProtocol { get; set; } = "none";
    public string StopCommand { get; set; } = "quit";
}

public sealed class PortDefinition
{
    public string Key { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Protocol { get; set; } = "UDP";
    public int DefaultValue { get; set; }
}

public sealed class ConfigurationFileDefinition
{
    public string Path { get; set; } = string.Empty;
    public string Format { get; set; } = "text";
}
