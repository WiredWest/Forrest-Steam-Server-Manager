using ForrestSteamManager.Core;
using ForrestSteamManager.Core.Models;
using ForrestSteamManager.Profiles;
using ForrestSteamManager.Profiles.Models;
using ForrestSteamManager.SteamCmd;
using ForrestSteamManager.Storage;

namespace ForrestSteamManager.Service;

public sealed class ServerInstallationManager
{
    private readonly ServerRepository _servers;
    private readonly ProfileRepository _profiles;
    private readonly ServerProcessManager _processes;
    private readonly SteamCmdRunner _steamCmdRunner;
    private readonly SteamCmdBootstrapper _bootstrapper;
    private readonly ServerMetadataDetector _metadata;
    private readonly ILogger<ServerInstallationManager> _logger;
    private readonly SemaphoreSlim _installLock = new(1, 1);

    public ServerInstallationManager(
        ServerRepository servers,
        ProfileRepository profiles,
        ServerProcessManager processes,
        SteamCmdRunner steamCmdRunner,
        SteamCmdBootstrapper bootstrapper,
        ServerMetadataDetector metadata,
        ILogger<ServerInstallationManager> logger)
    {
        _servers = servers;
        _profiles = profiles;
        _processes = processes;
        _steamCmdRunner = steamCmdRunner;
        _bootstrapper = bootstrapper;
        _metadata = metadata;
        _logger = logger;
    }

    public async Task<ServerInstallResult> InstallAsync(
        ServerInstallRequest request,
        Action<ServerInstallProgress>? onProgress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Server);
        ArgumentNullException.ThrowIfNull(request.Options);

        var server = request.Server;
        var profile = await _profiles.GetByIdAsync(server.GameProfileId, cancellationToken)
            ?? throw new KeyNotFoundException("The selected game package is no longer available.");

        ReportProgress(2, true, "Preparing", "Validating the server package and installation settings.");
        ValidateRequest(server, profile);
        await ValidateNoRegistrationConflictsAsync(server, cancellationToken);
        Directory.CreateDirectory(server.InstallDirectory);

        await _installLock.WaitAsync(cancellationToken);
        try
        {
            var logPath = Path.Combine(
                AppPaths.InstallLogsDirectory,
                $"install-{server.Id:N}-{DateTimeOffset.Now:yyyyMMdd-HHmmss}.log");
            var logSync = new object();

            void Log(string message)
            {
                var stamped = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} {message}";
                lock (logSync)
                {
                    File.AppendAllText(logPath, stamped + Environment.NewLine);
                }
                onProgress?.Invoke(new ServerInstallProgress
                {
                    Percent = 0,
                    IsEstimated = true,
                    Phase = string.Empty,
                    Message = string.Empty,
                    OutputLine = stamped
                });
            }

            void Report(
                double percent,
                bool estimated,
                string phase,
                string message,
                string? outputLine = null)
            {
                onProgress?.Invoke(new ServerInstallProgress
                {
                    Percent = percent,
                    IsEstimated = estimated,
                    Phase = phase,
                    Message = message,
                    OutputLine = outputLine
                });
            }

            Log($"Installing {profile.Name} (App ID {ResolveAppId(server, profile)})");
            Log($"Target directory: {server.InstallDirectory}");

            Report(5, true, "Preparing SteamCMD", "Checking the local SteamCMD engine.");
            var steamCmdExecutable = await _bootstrapper.EnsureWindowsSteamCmdAsync(
                AppPaths.SteamCmdDirectory,
                message =>
                {
                    Log(message);
                    if (message.Contains("Downloading", StringComparison.OrdinalIgnoreCase))
                    {
                        Report(7, true, "Downloading SteamCMD", message);
                    }
                    else if (message.Contains("Extracting", StringComparison.OrdinalIgnoreCase))
                    {
                        Report(10, true, "Preparing SteamCMD", message);
                    }
                },
                cancellationToken);

            var arguments = SteamCmdCommandBuilder.BuildInstallOrUpdateArguments(
                server,
                profile,
                request.Options);

            Log($"Starting SteamCMD: {SanitizeArgumentsForLog(arguments, request.Options)}");
            Report(12, true, "Connecting to Steam", "SteamCMD is connecting and preparing the package manifest.");
            var steamStartedAt = DateTimeOffset.UtcNow;

            var highestSteamPercent = 0d;
            var outputLineCount = 0;
            var progressSync = new object();
            var lastDiskCheck = DateTimeOffset.MinValue;
            var lastHeartbeatLog = DateTimeOffset.MinValue;
            var latestDirectoryBytes = GetDirectorySizeSafe(server.InstallDirectory);
            var lastDirectoryBytes = latestDirectoryBytes;
            var lastDirectoryGrowth = DateTimeOffset.UtcNow;

            var exitCode = await _steamCmdRunner.RunAsync(
                steamCmdExecutable,
                arguments,
                line =>
                {
                    lock (progressSync)
                    {
                        Log(line);
                        outputLineCount++;

                        if (SteamCmdProgressParser.TryParsePercentage(line, out var steamPercent))
                        {
                            highestSteamPercent = Math.Max(highestSteamPercent, steamPercent);
                            var overall = 12 + (highestSteamPercent * 0.80);
                            Report(
                                overall,
                                false,
                                "Downloading server files",
                                $"SteamCMD reports {highestSteamPercent:0.0}% of the server package processed.");
                        }
                        else if (line.Contains("Success!", StringComparison.OrdinalIgnoreCase))
                        {
                            Report(92, false, "Verifying download", line);
                        }
                        else if (line.Contains("downloading", StringComparison.OrdinalIgnoreCase)
                            || line.Contains("update state", StringComparison.OrdinalIgnoreCase)
                            || line.Contains("verifying", StringComparison.OrdinalIgnoreCase)
                            || line.Contains("committing", StringComparison.OrdinalIgnoreCase))
                        {
                            var estimatedOverall = highestSteamPercent > 0
                                ? 12 + (highestSteamPercent * 0.80)
                                : Math.Max(13, CalculateEstimatedInstallPercent(DateTimeOffset.UtcNow - steamStartedAt));
                            Report(
                                estimatedOverall,
                                highestSteamPercent <= 0,
                                "Downloading server files",
                                line);
                        }
                        else if (highestSteamPercent <= 0 && outputLineCount % 6 == 0)
                        {
                            Report(
                                Math.Max(13, CalculateEstimatedInstallPercent(DateTimeOffset.UtcNow - steamStartedAt)),
                                true,
                                "Installing server package",
                                "SteamCMD is processing the package. Forrest is reading both newline and carriage-return progress output so the display will update as soon as Steam reports activity.");
                        }
                    }
                },
                new SteamCmdRunOptions
                {
                    HeartbeatInterval = TimeSpan.FromSeconds(2),
                    StallTimeout = TimeSpan.FromMinutes(8),
                    OnHeartbeat = heartbeat =>
                    {
                        lock (progressSync)
                        {
                            var now = DateTimeOffset.UtcNow;
                            if (now - lastDiskCheck >= TimeSpan.FromSeconds(8))
                            {
                                latestDirectoryBytes = GetDirectorySizeSafe(server.InstallDirectory);
                                if (latestDirectoryBytes > lastDirectoryBytes)
                                {
                                    lastDirectoryGrowth = now;
                                    lastDirectoryBytes = latestDirectoryBytes;
                                }
                                lastDiskCheck = now;
                            }

                            var percent = highestSteamPercent > 0
                                ? 12 + (highestSteamPercent * 0.80)
                                : CalculateEstimatedInstallPercent(heartbeat.Elapsed);
                            var quietText = heartbeat.IdleFor >= TimeSpan.FromSeconds(20)
                                ? $" SteamCMD has been quiet for {FormatDuration(heartbeat.IdleFor)}, but the process is still running."
                                : string.Empty;
                            var growthText = latestDirectoryBytes > 0
                                ? $" Files currently occupy {FormatBytes(latestDirectoryBytes)}; last size increase {FormatDuration(now - lastDirectoryGrowth)} ago."
                                : " Waiting for the first package files to appear.";

                            Report(
                                percent,
                                highestSteamPercent <= 0,
                                heartbeat.IdleFor >= TimeSpan.FromSeconds(20)
                                    ? "SteamCMD active — waiting for Steam"
                                    : "Downloading server files",
                                $"SteamCMD is still running. Elapsed {FormatDuration(heartbeat.Elapsed)}; last console activity {FormatDuration(heartbeat.IdleFor)} ago.{growthText}{quietText}");

                            if (now - lastHeartbeatLog >= TimeSpan.FromSeconds(15))
                            {
                                Log($"HEARTBEAT: SteamCMD PID {heartbeat.ProcessId} active for {FormatDuration(heartbeat.Elapsed)}; console idle {FormatDuration(heartbeat.IdleFor)}; install folder {FormatBytes(latestDirectoryBytes)}.");
                                lastHeartbeatLog = now;
                            }
                        }
                    }
                },
                cancellationToken);

            if (exitCode != 0)
            {
                throw new InvalidOperationException(
                    $"SteamCMD exited with code {exitCode}. Review the install log at {logPath}.");
            }

            Report(94, true, "Detecting server files", "Locating the executable, configuration files, maps, and save folders.");
            _metadata.EnrichServer(server, profile);
            if (!string.IsNullOrWhiteSpace(server.ExecutablePath))
            {
                Log($"Detected server executable: {server.ExecutablePath}");
            }
            else
            {
                Log("SteamCMD completed, but a server executable was not detected automatically.");
            }
            Log($"Detected {server.ConfigurationFiles.Count} configuration files, {server.MapDirectories.Count} map folders, and {server.SaveDirectories.Count} save folders.");

            Report(97, true, "Registering server", "Saving the detected server information in the manager.");
            await _servers.UpsertAsync(server, cancellationToken);

            var started = false;
            if (request.Options.StartAfterInstall && HasExecutable(server))
            {
                Report(99, true, "Starting server", "Launching the newly installed server.");
                await _processes.StartAsync(server, cancellationToken);
                started = true;
                Log("Server started after installation.");
            }

            Log("Installation completed successfully.");
            Report(100, false, "Complete", "Installation completed successfully.");
            _logger.LogInformation(
                "Installed {ProfileName} for server {ServerName}",
                profile.Name,
                server.DisplayName);

            return new ServerInstallResult
            {
                Server = server,
                InstallLogPath = logPath,
                ExecutableDetected = HasExecutable(server),
                Started = started
            };
        }
        finally
        {
            _installLock.Release();
        }

        void ReportProgress(
            double percent,
            bool estimated,
            string phase,
            string message)
        {
            onProgress?.Invoke(new ServerInstallProgress
            {
                Percent = percent,
                IsEstimated = estimated,
                Phase = phase,
                Message = message
            });
        }
    }


    private async Task ValidateNoRegistrationConflictsAsync(
        ServerInstance server,
        CancellationToken cancellationToken)
    {
        var registeredServers = await _servers.GetAllAsync(cancellationToken);
        var normalizedInstallDirectory = NormalizePath(server.InstallDirectory);

        foreach (var existing in registeredServers.Where(existing => existing.Id != server.Id))
        {
            if (string.Equals(
                    NormalizePath(existing.InstallDirectory),
                    normalizedInstallDirectory,
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"The installation folder is already assigned to '{existing.DisplayName}'. Choose a separate folder for this server instance.");
            }

        }
    }

    private static string NormalizePath(string path)
    {
        return Path.GetFullPath(path)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    private static void ValidateRequest(ServerInstance server, GameProfile profile)
    {
        if (server.Id == Guid.Empty)
        {
            server.Id = Guid.NewGuid();
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(server.DisplayName);
        ArgumentException.ThrowIfNullOrWhiteSpace(server.GameProfileId);
        ArgumentException.ThrowIfNullOrWhiteSpace(server.InstallDirectory);

        if (ResolveAppId(server, profile) <= 0)
        {
            throw new InvalidOperationException("A valid Steam App ID is required.");
        }
    }

    private static int ResolveAppId(ServerInstance server, GameProfile profile)
    {
        return server.SteamAppIdOverride.GetValueOrDefault(profile.SteamAppId);
    }

    private static string? DetectExecutable(ServerInstance server, GameProfile profile)
    {
        if (!string.IsNullOrWhiteSpace(server.ExecutablePath))
        {
            var requested = ResolveExecutable(server);
            if (File.Exists(requested))
            {
                return Path.IsPathRooted(server.ExecutablePath)
                    ? requested
                    : server.ExecutablePath;
            }
        }

        if (profile.Executables.TryGetValue("windows", out var profileExecutable)
            && !string.IsNullOrWhiteSpace(profileExecutable))
        {
            var fullProfileExecutable = Path.Combine(server.InstallDirectory, profileExecutable);
            if (File.Exists(fullProfileExecutable))
            {
                return profileExecutable;
            }
        }

        var patterns = profile.ExecutableSearchPatterns
            .Where(pattern => !string.IsNullOrWhiteSpace(pattern))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (!string.IsNullOrWhiteSpace(profileExecutable))
        {
            patterns.Insert(0, Path.GetFileName(profileExecutable));
        }

        if (patterns.Count == 0)
        {
            patterns.AddRange(["*server*.exe", "*dedicated*.exe", "*.bat", "*.cmd"]);
        }

        foreach (var pattern in patterns)
        {
            var match = Directory
                .EnumerateFiles(server.InstallDirectory, pattern, SearchOption.AllDirectories)
                .Where(path => !IsSteamRuntimeFile(path))
                .OrderBy(path => path.Count(character => character == Path.DirectorySeparatorChar))
                .ThenBy(path => path.Length)
                .FirstOrDefault();

            if (!string.IsNullOrWhiteSpace(match))
            {
                return Path.GetRelativePath(server.InstallDirectory, match);
            }
        }

        return null;
    }

    private static bool IsSteamRuntimeFile(string path)
    {
        var fileName = Path.GetFileName(path);
        return fileName.Equals("steamcmd.exe", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("steamerrorreporter.exe", StringComparison.OrdinalIgnoreCase)
            || path.Contains($"{Path.DirectorySeparatorChar}steamapps{Path.DirectorySeparatorChar}downloading{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasExecutable(ServerInstance server)
    {
        return !string.IsNullOrWhiteSpace(server.ExecutablePath)
            && File.Exists(ResolveExecutable(server));
    }

    private static string ResolveExecutable(ServerInstance server)
    {
        return Path.IsPathRooted(server.ExecutablePath)
            ? server.ExecutablePath
            : Path.Combine(server.InstallDirectory, server.ExecutablePath);
    }

    private static double CalculateEstimatedInstallPercent(TimeSpan elapsed)
    {
        // SteamCMD does not always expose a total download size. This deliberately
        // conservative curve is labeled estimated and never exceeds 88% before
        // Steam reports completion or an actual percentage.
        var minutes = Math.Max(0, elapsed.TotalMinutes);
        var estimate = 12d + (76d * (1d - Math.Exp(-minutes / 12d)));
        return Math.Clamp(estimate, 12d, 88d);
    }

    private static long GetDirectorySizeSafe(string path)
    {
        try
        {
            if (!Directory.Exists(path))
            {
                return 0;
            }

            long total = 0;
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                try
                {
                    total += new FileInfo(file).Length;
                }
                catch
                {
                    // A file may be replaced by SteamCMD while it is being measured.
                }
            }
            return total;
        }
        catch
        {
            return 0;
        }
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes <= 0)
        {
            return "0 B";
        }

        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var value = (double)bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return $"{value:0.##} {units[unit]}";
    }

    private static string FormatDuration(TimeSpan value)
    {
        if (value.TotalMinutes >= 1)
        {
            return $"{(int)value.TotalMinutes}m {value.Seconds}s";
        }

        return $"{Math.Max(0, (int)value.TotalSeconds)}s";
    }

    private static string SanitizeArgumentsForLog(
        string arguments,
        SteamCmdInstallOptions options)
    {
        var sanitized = arguments;
        if (!string.IsNullOrWhiteSpace(options.Password))
        {
            sanitized = sanitized.Replace(options.Password, "********", StringComparison.Ordinal);
        }
        if (!string.IsNullOrWhiteSpace(options.BetaPassword))
        {
            sanitized = sanitized.Replace(options.BetaPassword, "********", StringComparison.Ordinal);
        }
        return sanitized;
    }
}
