namespace ForrestSteamManager.Core.Models;

public sealed class SteamCatalogEntry
{
    public int AppId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string AppType { get; set; } = "Tool";
    public string InstallDirectoryName { get; set; } = string.Empty;
    public string WindowsExecutable { get; set; } = string.Empty;
    public bool SupportsWindows { get; set; } = true;
    public bool SupportsLinux { get; set; }
    public string Source { get; set; } = "steamcmd-package-17906";
}
