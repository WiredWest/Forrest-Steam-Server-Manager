using ForrestSteamManager.Core;
using ForrestSteamManager.Ipc;
using ForrestSteamManager.Profiles;
using ForrestSteamManager.Service;
using ForrestSteamManager.SteamCmd;
using ForrestSteamManager.Storage;

AppPaths.EnsureDirectories();

try
{
    AppendServiceLog($"Process starting from {AppContext.BaseDirectory}");

    // ServerRepository initializes SQLite while the service host is being constructed,
    // before the named-pipe worker reports readiness.

    if (args.Any(argument => string.Equals(argument, "--service-info", StringComparison.OrdinalIgnoreCase)))
    {
        Console.WriteLine($"SERVICE_NAME={AppPaths.ServiceName}");
        Console.WriteLine($"DISPLAY_NAME={AppPaths.ProductName}");
        return;
    }

    if (args.Any(argument => string.Equals(argument, "--self-test", StringComparison.OrdinalIgnoreCase)))
    {
        await RunSelfTestAsync();
        return;
    }

    var builder = Host.CreateApplicationBuilder(args);
    builder.Services.AddWindowsService(options =>
    {
        // This must match the internal name passed to New-Service/sc.exe.
        // The display name is a separate human-readable value.
        options.ServiceName = AppPaths.ServiceName;
    });

    builder.Services.AddSingleton(new ServerRepository(AppPaths.DatabasePath));
    builder.Services.AddSingleton(new ProfileRepository(
        AppPaths.SteamCatalogCachePath,
        Path.Combine(AppContext.BaseDirectory, "Profiles"),
        AppPaths.ProfilesDirectory));
    builder.Services.AddSingleton<ServerProcessManager>();
    builder.Services.AddSingleton<SteamCmdRunner>();
    builder.Services.AddSingleton<SteamCmdBootstrapper>();
    builder.Services.AddSingleton<SteamCmdCatalogScanner>();
    builder.Services.AddSingleton<SteamPicsCatalogClient>();
    builder.Services.AddSingleton<SteamCatalogRefreshJobManager>();
    builder.Services.AddSingleton<ServerMetadataDetector>();
    builder.Services.AddSingleton<ExistingServerScanner>();
    builder.Services.AddSingleton<ServerInstallationManager>();
    builder.Services.AddSingleton<ServerInstallJobManager>();
    builder.Services.AddHostedService<PipeServerWorker>();

    var host = builder.Build();
    await host.RunAsync();
    AppendServiceLog("Host stopped normally.");
}
catch (Exception ex)
{
    AppendServiceLog($"FATAL: {ex}");
    throw;
}

static async Task RunSelfTestAsync()
{
    AppendServiceLog("SELF-TEST: Starting SQLite, profile, direct Steam catalog parser, SteamCMD parser, and IPC framing validation.");

    SteamPicsCatalogClient.RunParserSelfTest();
    SteamCmdCatalogScanner.RunParserSelfTest();

    var repository = new ServerRepository(AppPaths.DatabasePath);
    await repository.InitializeAsync();

    var profiles = new ProfileRepository(
        AppPaths.SteamCatalogCachePath,
        Path.Combine(AppContext.BaseDirectory, "Profiles"),
        AppPaths.ProfilesDirectory);
    var loadedProfiles = await profiles.GetAllAsync();
    if (loadedProfiles.Count == 0)
    {
        throw new InvalidOperationException(
            $"No game profiles were loaded from {Path.Combine(AppContext.BaseDirectory, "Profiles")}.");
    }

    await using var protocolStream = new MemoryStream();
    var protocolRequest = IpcRequest.Create(
        IpcCommands.Ping,
        new
        {
            Message = "IPC framing test with embedded newline\ncontent.",
            Values = new[] { 1, 2, 3 }
        });

    await NamedPipeJsonProtocol.WriteAsync(protocolStream, protocolRequest);
    protocolStream.Position = 0;
    var protocolResult = await NamedPipeJsonProtocol.ReadAsync<IpcRequest>(protocolStream);
    if (protocolResult is null ||
        !string.Equals(protocolResult.Command, IpcCommands.Ping, StringComparison.Ordinal))
    {
        throw new InvalidOperationException("The named-pipe IPC framing self-test failed.");
    }

    AppendServiceLog(
        $"SELF-TEST PASSED: SQLite opened, {loadedProfiles.Count} game profiles loaded, direct Steam and SteamCMD catalog parsing passed, and IPC framing passed.");
    Console.WriteLine(
        $"SELF-TEST PASSED: {loadedProfiles.Count} profiles loaded; direct Steam catalog parsing, SteamCMD parsing, and IPC framing passed.");
}

static void AppendServiceLog(string message)
{
    try
    {
        AppPaths.EnsureDirectories();
        File.AppendAllText(
            AppPaths.ServiceLogPath,
            $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
    }
    catch
    {
        // Logging must never hide the original service failure.
    }
}
