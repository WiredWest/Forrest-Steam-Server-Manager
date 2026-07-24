namespace ForrestSteamManager.Core.Models;

public sealed class SteamCmdInstallOptions
{
    public string LoginMode { get; set; } = "anonymous";
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string Branch { get; set; } = "public";
    public string? BetaPassword { get; set; }
    public bool ValidateFiles { get; set; } = true;
    public bool StartAfterInstall { get; set; }
}
