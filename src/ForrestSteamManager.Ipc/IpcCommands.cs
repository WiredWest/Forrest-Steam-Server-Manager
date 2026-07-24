namespace ForrestSteamManager.Ipc;

public static class IpcCommands
{
    public const string Ping = "ping";
    public const string GetProfiles = "getProfiles";
    public const string RefreshSteamCatalog = "refreshSteamCatalog";
    public const string StartSteamCatalogRefresh = "startSteamCatalogRefresh";
    public const string GetSteamCatalogRefresh = "getSteamCatalogRefresh";
    public const string ListServers = "listServers";
    public const string DiscoverExistingServers = "discoverExistingServers";
    public const string AddOrUpdateServer = "addOrUpdateServer";
    public const string InstallServerPackage = "installServerPackage";
    public const string StartServerInstallJob = "startServerInstallJob";
    public const string GetServerInstallJob = "getServerInstallJob";
    public const string DeleteServer = "deleteServer";
    public const string StartServer = "startServer";
    public const string StopServer = "stopServer";
}

public sealed class ServerIdRequest
{
    public Guid Id { get; set; }
}
