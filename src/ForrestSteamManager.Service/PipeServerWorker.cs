using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using ForrestSteamManager.Core;
using ForrestSteamManager.Core.Models;
using ForrestSteamManager.Ipc;
using ForrestSteamManager.Profiles;
using ForrestSteamManager.Profiles.Models;
using ForrestSteamManager.Storage;
using ForrestSteamManager.SteamCmd;

namespace ForrestSteamManager.Service;

public sealed class PipeServerWorker : BackgroundService
{
    private readonly ServerRepository _servers;
    private readonly ProfileRepository _profiles;
    private readonly ServerProcessManager _processes;
    private readonly ServerInstallationManager _installer;
    private readonly ServerInstallJobManager _installJobs;
    private readonly SteamCatalogRefreshJobManager _catalogRefreshJobs;
    private readonly ExistingServerScanner _scanner;
    private readonly ServerMetadataDetector _metadata;
    private readonly ILogger<PipeServerWorker> _logger;

    public PipeServerWorker(
        ServerRepository servers,
        ProfileRepository profiles,
        ServerProcessManager processes,
        ServerInstallationManager installer,
        ServerInstallJobManager installJobs,
        SteamCatalogRefreshJobManager catalogRefreshJobs,
        ExistingServerScanner scanner,
        ServerMetadataDetector metadata,
        ILogger<PipeServerWorker> logger)
    {
        _servers = servers;
        _profiles = profiles;
        _processes = processes;
        _installer = installer;
        _installJobs = installJobs;
        _catalogRefreshJobs = catalogRefreshJobs;
        _scanner = scanner;
        _metadata = metadata;
        _logger = logger;
    }

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            AppendServiceLog("Initializing database and game profiles.");
            await _servers.InitializeAsync(cancellationToken);
            await CopyBundledProfilesAsync(cancellationToken);

            var autoStartServers = await _servers.GetAllAsync(cancellationToken);
            foreach (var server in autoStartServers)
            {
                var profile = await _profiles.GetByIdAsync(server.GameProfileId, cancellationToken);
                if (profile is null || !Directory.Exists(server.InstallDirectory))
                {
                    continue;
                }

                _metadata.EnrichServer(server, profile);
                await _servers.UpsertAsync(server, cancellationToken);
            }

            foreach (var server in autoStartServers.Where(item => item.AutoStart))
            {
                try
                {
                    await _processes.StartAsync(server, cancellationToken);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Automatic startup failed for {ServerName}", server.DisplayName);
                    AppendServiceLog($"Automatic startup failed for {server.DisplayName}: {ex}");
                }
            }

            AppendServiceLog($"Initialization complete. {autoStartServers.Count} registered server(s) loaded.");
            await base.StartAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            AppendServiceLog($"STARTUP FAILED: {ex}");
            throw;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Named-pipe control service starting on {PipeName}", PipeNames.Control);
        var readyLogged = false;

        while (!stoppingToken.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = CreateControlPipe();
                if (!readyLogged)
                {
                    readyLogged = true;
                    AppendServiceLog($"READY: Named pipe '{PipeNames.Control}' is accepting connections.");
                }

                await pipe.WaitForConnectionAsync(stoppingToken);
                await HandleClientAsync(pipe, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Named-pipe request failed");
                AppendServiceLog($"NAMED PIPE FAILED: {ex}");
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
            finally
            {
                if (pipe is not null)
                {
                    await pipe.DisposeAsync();
                }
            }
        }

        AppendServiceLog("Named-pipe worker stopped.");
    }

    private static NamedPipeServerStream CreateControlPipe()
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
            PipeAccessRights.ReadWrite,
            AccessControlType.Allow));

        return NamedPipeServerStreamAcl.Create(
            PipeNames.Control,
            PipeDirection.InOut,
            maxNumberOfServerInstances: 5,
            transmissionMode: PipeTransmissionMode.Byte,
            options: PipeOptions.Asynchronous,
            inBufferSize: 4096,
            outBufferSize: 4096,
            pipeSecurity: security);
    }

    private async Task HandleClientAsync(Stream stream, CancellationToken cancellationToken)
    {
        var request = await NamedPipeJsonProtocol.ReadAsync<IpcRequest>(stream, cancellationToken);
        if (request is null)
        {
            await NamedPipeJsonProtocol.WriteAsync(stream, IpcResponse.Fail("Empty request."), cancellationToken);
            return;
        }

        IpcResponse response;
        try
        {
            response = await DispatchAsync(request, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Command {Command} failed", request.Command);
            response = IpcResponse.Fail(ex.Message);
        }

        await NamedPipeJsonProtocol.WriteAsync(stream, response, cancellationToken);
    }

    private async Task<IpcResponse> DispatchAsync(IpcRequest request, CancellationToken cancellationToken)
    {
        switch (request.Command)
        {
            case IpcCommands.Ping:
                return IpcResponse.Ok(new
                {
                    product = AppPaths.ProductName,
                    serviceVersion = typeof(PipeServerWorker).Assembly.GetName().Version?.ToString() ?? "unknown",
                    utc = DateTimeOffset.UtcNow
                });

            case IpcCommands.GetProfiles:
                return IpcResponse.Ok(await _profiles.GetAllAsync(cancellationToken));

            case IpcCommands.RefreshSteamCatalog:
            case IpcCommands.StartSteamCatalogRefresh:
                return IpcResponse.Ok(
                    _catalogRefreshJobs.Start(),
                    "Steam package catalog refresh started in the background.");

            case IpcCommands.GetSteamCatalogRefresh:
            {
                var jobRequest = request.Payload.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null
                    ? new SteamCatalogRefreshJobIdRequest()
                    : DeserializePayload<SteamCatalogRefreshJobIdRequest>(request);
                return IpcResponse.Ok(_catalogRefreshJobs.Get(jobRequest.JobId));
            }

            case IpcCommands.StartServerInstallJob:
            {
                var installRequest = DeserializePayload<ServerInstallRequest>(request);
                var snapshot = _installJobs.Start(installRequest);
                return IpcResponse.Ok(snapshot, "Installation job started.");
            }

            case IpcCommands.GetServerInstallJob:
            {
                var jobRequest = DeserializePayload<ServerInstallJobIdRequest>(request);
                return IpcResponse.Ok(_installJobs.Get(jobRequest.JobId));
            }

            case IpcCommands.ListServers:
            {
                var servers = await _servers.GetAllAsync(cancellationToken);
                var overviews = servers.Select(_processes.GetOverview).ToArray();
                return IpcResponse.Ok(overviews);
            }

            case IpcCommands.DiscoverExistingServers:
            {
                var discoveryRequest = request.Payload.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null
                    ? new ServerDiscoveryRequest()
                    : DeserializePayload<ServerDiscoveryRequest>(request);
                var discoveries = await _scanner.ScanAsync(discoveryRequest, cancellationToken);
                return IpcResponse.Ok(discoveries, $"Found {discoveries.Count} existing server installation candidates.");
            }

            case IpcCommands.AddOrUpdateServer:
            {
                var server = DeserializePayload<ServerInstance>(request);
                ValidateServer(server);
                var profile = await _profiles.GetByIdAsync(server.GameProfileId, cancellationToken);
                if (profile is not null)
                {
                    _metadata.EnrichServer(server, profile);
                }
                await _servers.UpsertAsync(server, cancellationToken);
                return IpcResponse.Ok(_processes.GetOverview(server), "Server saved.");
            }

            case IpcCommands.InstallServerPackage:
            {
                var installRequest = DeserializePayload<ServerInstallRequest>(request);
                var result = await _installer.InstallAsync(installRequest, cancellationToken: cancellationToken);
                var message = result.ExecutableDetected
                    ? "Server package installed and registered."
                    : "Server package installed and registered, but its executable must be selected before it can be started.";
                return IpcResponse.Ok(result, message);
            }

            case IpcCommands.DeleteServer:
            {
                var id = DeserializePayload<ServerIdRequest>(request).Id;
                var server = await RequireServerAsync(id, cancellationToken);
                var overview = _processes.GetOverview(server);
                if (overview.State is ServerState.Running or ServerState.Starting or ServerState.Stopping)
                {
                    throw new InvalidOperationException("Stop the server before removing its registration.");
                }
                await _servers.DeleteAsync(id, cancellationToken);
                return IpcResponse.Ok(new { id }, "Server registration removed. Files were not deleted.");
            }

            case IpcCommands.StartServer:
            {
                var id = DeserializePayload<ServerIdRequest>(request).Id;
                var server = await RequireServerAsync(id, cancellationToken);
                return IpcResponse.Ok(await _processes.StartAsync(server, cancellationToken), "Server started.");
            }

            case IpcCommands.StopServer:
            {
                var id = DeserializePayload<ServerIdRequest>(request).Id;
                var server = await RequireServerAsync(id, cancellationToken);
                return IpcResponse.Ok(await _processes.StopAsync(server, cancellationToken), "Server stopped.");
            }

            default:
                return IpcResponse.Fail($"Unknown command: {request.Command}");
        }
    }

    private async Task<ServerInstance> RequireServerAsync(Guid id, CancellationToken cancellationToken)
    {
        return await _servers.GetByIdAsync(id, cancellationToken)
            ?? throw new KeyNotFoundException("Server registration was not found.");
    }

    private static T DeserializePayload<T>(IpcRequest request)
    {
        return request.Payload.Deserialize<T>(JsonDefaults.Options)
            ?? throw new InvalidDataException("The request payload was invalid.");
    }

    private static void ValidateServer(ServerInstance server)
    {
        if (server.Id == Guid.Empty)
        {
            server.Id = Guid.NewGuid();
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(server.DisplayName);
        ArgumentException.ThrowIfNullOrWhiteSpace(server.GameProfileId);
        ArgumentException.ThrowIfNullOrWhiteSpace(server.InstallDirectory);
    }

    private static async Task CopyBundledProfilesAsync(CancellationToken cancellationToken)
    {
        var bundled = Path.Combine(AppContext.BaseDirectory, "Profiles");
        if (!Directory.Exists(bundled))
        {
            return;
        }

        foreach (var source in Directory.EnumerateFiles(bundled, "*.json"))
        {
            var destination = Path.Combine(AppPaths.ProfilesDirectory, Path.GetFileName(source));
            var shouldCopy = !File.Exists(destination);

            if (!shouldCopy)
            {
                try
                {
                    await using var sourceStream = File.OpenRead(source);
                    await using var destinationStream = File.OpenRead(destination);
                    var sourceProfile = await JsonSerializer.DeserializeAsync<GameProfile>(
                        sourceStream, JsonDefaults.Options, cancellationToken);
                    var destinationProfile = await JsonSerializer.DeserializeAsync<GameProfile>(
                        destinationStream, JsonDefaults.Options, cancellationToken);
                    shouldCopy = sourceProfile is not null
                        && (destinationProfile is null
                            || sourceProfile.ProfileVersion > destinationProfile.ProfileVersion);
                }
                catch (JsonException)
                {
                    shouldCopy = true;
                }
                catch (IOException)
                {
                    shouldCopy = false;
                }
            }

            if (!shouldCopy)
            {
                continue;
            }

            await using var input = File.OpenRead(source);
            await using var output = File.Create(destination);
            await input.CopyToAsync(output, cancellationToken);
        }
    }

    private static void AppendServiceLog(string message)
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
            // Diagnostics must not hide the original service failure.
        }
    }

}
