using ForrestSteamManager.Core;

namespace ForrestSteamManager.Core.Models;

public sealed class UpdateManifest
{
    public string Product { get; set; } = AppPaths.ProductName;
    public string Channel { get; set; } = "stable";
    public string Version { get; set; } = "0.0.0";
    public string MinimumUpdaterVersion { get; set; } = "1.0.0";
    public DateTimeOffset Published { get; set; }
    public string PackageUrl { get; set; } = string.Empty;
    public string Sha256 { get; set; } = string.Empty;
    public List<string> ReleaseNotes { get; set; } = [];
}
