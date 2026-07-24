namespace ForrestSteamManager.Core;

public static class AppPaths
{
    public const string ProductName = "Forrest Steam Server Manager";
    public const string ServiceName = "ForrestSteamServerManager";

    public static string ProgramDataRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        ProductName);

    public static string DatabasePath => Path.Combine(ProgramDataRoot, "manager.db");
    public static string ProfilesDirectory => Path.Combine(ProgramDataRoot, "Profiles");
    public static string LogsDirectory => Path.Combine(ProgramDataRoot, "Logs");
    public static string ServiceLogPath => Path.Combine(LogsDirectory, "service.log");
    public static string InstallLogsDirectory => Path.Combine(LogsDirectory, "Installs");
    public static string UpdatesDirectory => Path.Combine(ProgramDataRoot, "Updates");
    public static string SteamCmdDirectory => Path.Combine(ProgramDataRoot, "SteamCMD");
    public static string SteamCmdExecutablePath => Path.Combine(SteamCmdDirectory, "steamcmd.exe");
    public static string SteamCatalogSteamCmdDirectory => Path.Combine(SteamCmdDirectory, "CatalogEngine");
    public static string SteamCatalogSteamCmdExecutablePath => Path.Combine(SteamCatalogSteamCmdDirectory, "steamcmd.exe");
    public static string SteamCatalogCachePath => Path.Combine(ProgramDataRoot, "steam-dedicated-server-catalog.json");
    public static string DiscoveryRootsPath => Path.Combine(ProgramDataRoot, "discovery-roots.json");

    public static void EnsureDirectories()
    {
        Directory.CreateDirectory(ProgramDataRoot);
        Directory.CreateDirectory(ProfilesDirectory);
        Directory.CreateDirectory(LogsDirectory);
        Directory.CreateDirectory(InstallLogsDirectory);
        Directory.CreateDirectory(UpdatesDirectory);
        Directory.CreateDirectory(SteamCmdDirectory);
        Directory.CreateDirectory(SteamCatalogSteamCmdDirectory);
    }
}
