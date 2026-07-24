using System.Text.RegularExpressions;
using ForrestSteamManager.Core;
using ForrestSteamManager.Core.Models;
using ForrestSteamManager.Profiles;
using ForrestSteamManager.Profiles.Models;
using ForrestSteamManager.Storage;
using Microsoft.Win32;

namespace ForrestSteamManager.Service;

public sealed class ExistingServerScanner
{
    private static readonly Regex SteamLibraryPathPattern = new(@"""path""\s+""([^""]+)""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private readonly ProfileRepository _profiles;
    private readonly ServerRepository _servers;
    private readonly ServerMetadataDetector _metadata;
    private readonly ILogger<ExistingServerScanner> _logger;

    public ExistingServerScanner(
        ProfileRepository profiles,
        ServerRepository servers,
        ServerMetadataDetector metadata,
        ILogger<ExistingServerScanner> logger)
    {
        _profiles = profiles;
        _servers = servers;
        _metadata = metadata;
        _logger = logger;
    }

    public async Task<IReadOnlyList<DetectedServerInstallation>> ScanAsync(
        ServerDiscoveryRequest? request,
        CancellationToken cancellationToken = default)
    {
        request ??= new ServerDiscoveryRequest();
        var profiles = await _profiles.GetAllAsync(cancellationToken);
        var registered = await _servers.GetAllAsync(cancellationToken);
        var genericProfile = profiles.FirstOrDefault(profile =>
            string.Equals(profile.Id, "generic-steamcmd", StringComparison.OrdinalIgnoreCase));

        var registeredDirectories = registered
            .Where(server => !string.IsNullOrWhiteSpace(server.InstallDirectory))
            .Select(server => NormalizePath(server.InstallDirectory))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var discoveries = new Dictionary<string, DetectedServerInstallation>(StringComparer.OrdinalIgnoreCase);
        var steamLibraries = request.IncludeSteamLibraries
            ? DiscoverSteamLibraryRoots()
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var libraryRoot in steamLibraries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ScanSteamManifests(
                libraryRoot,
                profiles,
                genericProfile,
                registeredDirectories,
                discoveries,
                cancellationToken);
        }

        var candidateRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in steamLibraries)
        {
            candidateRoots.Add(root);
        }

        if (request.IncludeCommonLocations)
        {
            foreach (var root in DiscoverCommonRoots())
            {
                candidateRoots.Add(root);
            }
            foreach (var root in DiscoverLikelyTopLevelRoots(profiles))
            {
                candidateRoots.Add(root);
            }
        }

        foreach (var root in request.AdditionalRoots.Where(path => !string.IsNullOrWhiteSpace(path)))
        {
            TryAddExistingDirectory(candidateRoots, root);
        }

        foreach (var root in candidateRoots)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ScanKnownExecutables(
                root,
                profiles,
                genericProfile,
                registeredDirectories,
                discoveries,
                cancellationToken);
        }

        var results = discoveries.Values
            .OrderBy(item => item.AlreadyRegistered)
            .ThenByDescending(item => item.ConfidencePercent)
            .ThenBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        _logger.LogInformation(
            "Existing-server scan examined {RootCount} roots and found {ServerCount} candidate installations",
            candidateRoots.Count,
            results.Length);

        return results;
    }

    private void ScanSteamManifests(
        string libraryRoot,
        IReadOnlyList<GameProfile> profiles,
        GameProfile? genericProfile,
        IReadOnlySet<string> registeredDirectories,
        IDictionary<string, DetectedServerInstallation> discoveries,
        CancellationToken cancellationToken)
    {
        var steamAppsDirectory = Path.Combine(libraryRoot, "steamapps");
        if (!Directory.Exists(steamAppsDirectory))
        {
            return;
        }

        IEnumerable<string> manifests;
        try
        {
            manifests = Directory.EnumerateFiles(steamAppsDirectory, "appmanifest_*.acf", SearchOption.TopDirectoryOnly).ToArray();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return;
        }

        foreach (var manifestPath in manifests)
        {
            cancellationToken.ThrowIfCancellationRequested();

            SteamManifest? manifest;
            try
            {
                manifest = ParseManifest(manifestPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            if (manifest is null || string.IsNullOrWhiteSpace(manifest.InstallDirectoryName))
            {
                continue;
            }

            var profile = profiles.FirstOrDefault(item => item.SteamAppId == manifest.AppId);
            if (profile is null && !LooksLikeDedicatedServer(manifest.Name))
            {
                continue;
            }

            profile ??= genericProfile;
            if (profile is null)
            {
                continue;
            }

            var installDirectory = Path.Combine(
                steamAppsDirectory,
                "common",
                manifest.InstallDirectoryName);
            if (!Directory.Exists(installDirectory))
            {
                continue;
            }

            var confidence = profile.SteamAppId == manifest.AppId ? 92 : 68;
            var detection = BuildDetection(
                installDirectory,
                profile,
                manifest.AppId,
                string.IsNullOrWhiteSpace(manifest.Name) ? profile.Name : manifest.Name,
                $"Steam library manifest: {manifestPath}",
                confidence,
                registeredDirectories);

            AddOrMerge(discoveries, detection);
        }
    }

    private void ScanKnownExecutables(
        string root,
        IReadOnlyList<GameProfile> profiles,
        GameProfile? genericProfile,
        IReadOnlySet<string> registeredDirectories,
        IDictionary<string, DetectedServerInstallation> discoveries,
        CancellationToken cancellationToken)
    {
        if (!Directory.Exists(root))
        {
            return;
        }

        var exactExecutableNames = profiles
            .SelectMany(profile => profile.ExecutableSearchPatterns
                .Concat(profile.Executables.Values))
            .Where(pattern => !string.IsNullOrWhiteSpace(pattern))
            .Select(Path.GetFileName)
            .Where(name => !string.IsNullOrWhiteSpace(name)
                && !name.Contains('*')
                && !name.Contains('?'))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (exactExecutableNames.Count == 0)
        {
            return;
        }

        var filesExamined = 0;
        foreach (var directory in EnumerateRootAndChildren(root, maximumDepth: 7))
        {
            cancellationToken.ThrowIfCancellationRequested();

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly).ToArray();
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                continue;
            }

            foreach (var file in files)
            {
                if (++filesExamined > 250000)
                {
                    return;
                }

                var fileName = Path.GetFileName(file);
                if (exactExecutableNames.Contains(fileName))
                {
                    var match = FindBestProfileForExecutable(file, profiles);
                    if (match.Profile is null || match.Score < 45)
                    {
                        continue;
                    }

                    var installDirectory = DetermineInstallRoot(file, match.Profile);
                    var detection = BuildDetection(
                        installDirectory,
                        match.Profile,
                        match.Profile.SteamAppId > 0 ? match.Profile.SteamAppId : null,
                        match.Profile.Name,
                        $"Executable scan: {file}",
                        Math.Clamp(match.Score, 45, 90),
                        registeredDirectories);
                    AddOrMerge(discoveries, detection);
                    continue;
                }

                if (genericProfile is not null && LooksLikeGenericServerExecutable(fileName))
                {
                    var installDirectory = Path.GetDirectoryName(file) ?? root;
                    var detection = BuildDetection(
                        installDirectory,
                        genericProfile,
                        null,
                        Path.GetFileName(installDirectory),
                        $"Possible dedicated-server executable: {file}",
                        46,
                        registeredDirectories);
                    detection.ExecutablePath = Path.GetRelativePath(installDirectory, file);
                    detection.RequiresReview = true;
                    detection.Notes.Add("The server game and Steam App ID require confirmation.");
                    AddOrMerge(discoveries, detection);
                }
            }
        }
    }

    private (GameProfile? Profile, int Score) FindBestProfileForExecutable(
        string executablePath,
        IReadOnlyList<GameProfile> profiles)
    {
        GameProfile? best = null;
        var bestScore = 0;

        foreach (var profile in profiles.Where(profile => profile.Curated))
        {
            var fileName = Path.GetFileName(executablePath);
            var executableNameMatch = profile.ExecutableSearchPatterns
                .Concat(profile.Executables.Values)
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Select(Path.GetFileName)
                .Any(value => string.Equals(value, fileName, StringComparison.OrdinalIgnoreCase));
            if (!executableNameMatch)
            {
                continue;
            }

            var candidateRoot = DetermineInstallRoot(executablePath, profile);
            var score = 50;

            foreach (var config in profile.ConfigurationFiles)
            {
                if (File.Exists(Path.Combine(candidateRoot, NormalizeRelativePath(config.Path))))
                {
                    score += 18;
                }
            }

            foreach (var saveDirectory in profile.SaveDirectories)
            {
                if (Directory.Exists(Path.Combine(candidateRoot, NormalizeRelativePath(saveDirectory))))
                {
                    score += 8;
                }
            }

            var folderText = candidateRoot.Replace('-', ' ').Replace('_', ' ');
            var significantWords = profile.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(word => word.Length >= 4
                    && !word.Equals("Dedicated", StringComparison.OrdinalIgnoreCase)
                    && !word.Equals("Server", StringComparison.OrdinalIgnoreCase));
            if (significantWords.Any(word => folderText.Contains(word, StringComparison.OrdinalIgnoreCase)))
            {
                score += 8;
            }

            if (score > bestScore)
            {
                bestScore = score;
                best = profile;
            }
        }

        return (best, bestScore);
    }

    private DetectedServerInstallation BuildDetection(
        string installDirectory,
        GameProfile profile,
        int? appId,
        string displayName,
        string detectionSource,
        int confidence,
        IReadOnlySet<string> registeredDirectories)
    {
        var server = new ServerInstance
        {
            DisplayName = CleanDisplayName(displayName),
            GameProfileId = profile.Id,
            SteamAppIdOverride = appId.HasValue && appId.Value != profile.SteamAppId
                ? appId
                : null,
            InstallDirectory = Path.GetFullPath(installDirectory),
            ExecutablePath = string.Empty,
            LaunchArguments = ResolveLaunchArguments(profile),
            StopCommand = profile.StopCommand,
            Ports = profile.Ports
                .Where(port => port.DefaultValue > 0)
                .ToDictionary(port => port.Key, port => port.DefaultValue, StringComparer.OrdinalIgnoreCase),
            ImportedFromScan = true,
            DetectionSource = detectionSource,
            DetectionConfidence = confidence
        };

        _metadata.EnrichServer(server, profile);
        if (!string.IsNullOrWhiteSpace(server.ExecutablePath))
        {
            confidence = Math.Min(100, confidence + 8);
        }
        else
        {
            confidence = Math.Max(35, confidence - 20);
        }

        if (server.ConfigurationFiles.Count > 0)
        {
            confidence = Math.Min(100, confidence + 4);
        }

        var notes = new List<string>();
        if (string.IsNullOrWhiteSpace(server.ExecutablePath))
        {
            notes.Add("Startup executable was not identified and must be selected.");
        }
        if (server.ConfigurationFiles.Count == 0)
        {
            notes.Add("No known configuration file was confirmed.");
        }
        if (profile.Id == "generic-steamcmd")
        {
            notes.Add("The game profile could not be identified with certainty.");
        }

        return new DetectedServerInstallation
        {
            DisplayName = server.DisplayName,
            GameProfileId = server.GameProfileId,
            SteamAppId = appId,
            InstallDirectory = server.InstallDirectory,
            ExecutablePath = server.ExecutablePath,
            LaunchArguments = server.LaunchArguments,
            StopCommand = server.StopCommand,
            Ports = server.Ports,
            ConfigurationFiles = server.ConfigurationFiles,
            MapDirectories = server.MapDirectories,
            SaveDirectories = server.SaveDirectories,
            DetectionSource = detectionSource,
            ConfidencePercent = confidence,
            RequiresReview = confidence < 80 || string.IsNullOrWhiteSpace(server.ExecutablePath),
            AlreadyRegistered = registeredDirectories.Contains(NormalizePath(server.InstallDirectory)),
            Notes = notes
        };
    }

    private static string DetermineInstallRoot(string executablePath, GameProfile profile)
    {
        if (profile.Executables.TryGetValue("windows", out var relativeExecutable)
            && !string.IsNullOrWhiteSpace(relativeExecutable))
        {
            var normalizedRelative = NormalizeRelativePath(relativeExecutable);
            var executableFullPath = Path.GetFullPath(executablePath);
            if (executableFullPath.EndsWith(normalizedRelative, StringComparison.OrdinalIgnoreCase))
            {
                var rootLength = executableFullPath.Length - normalizedRelative.Length;
                return executableFullPath[..rootLength]
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
        }

        return Path.GetDirectoryName(executablePath) ?? executablePath;
    }

    private static string ResolveLaunchArguments(GameProfile profile)
    {
        var arguments = string.Join(" ", profile.LaunchArguments);
        foreach (var port in profile.Ports)
        {
            arguments = arguments.Replace(
                $"{{{port.Key}Port}}",
                port.DefaultValue.ToString(),
                StringComparison.OrdinalIgnoreCase);
        }

        return arguments;
    }

    private static void AddOrMerge(
        IDictionary<string, DetectedServerInstallation> discoveries,
        DetectedServerInstallation candidate)
    {
        var key = NormalizePath(candidate.InstallDirectory);
        if (!discoveries.TryGetValue(key, out var existing))
        {
            discoveries[key] = candidate;
            return;
        }

        if (candidate.ConfidencePercent > existing.ConfidencePercent)
        {
            discoveries[key] = candidate;
            return;
        }

        existing.ConfigurationFiles = existing.ConfigurationFiles
            .Concat(candidate.ConfigurationFiles)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();
        existing.MapDirectories = existing.MapDirectories
            .Concat(candidate.MapDirectories)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();
        existing.SaveDirectories = existing.SaveDirectories
            .Concat(candidate.SaveDirectories)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static HashSet<string> DiscoverSteamLibraryRoots()
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var steamRoot in DiscoverSteamInstallRoots())
        {
            TryAddExistingDirectory(roots, steamRoot);
            var libraryFile = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(libraryFile))
            {
                continue;
            }

            try
            {
                var text = File.ReadAllText(libraryFile);
                foreach (Match match in SteamLibraryPathPattern.Matches(text))
                {
                    var path = match.Groups[1].Value.Replace("\\\\", "\\");
                    TryAddExistingDirectory(roots, path);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Continue with the primary Steam root.
            }
        }

        return roots;
    }

    private static IEnumerable<string> DiscoverSteamInstallRoots()
    {
        var values = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                    using var key = baseKey.OpenSubKey(@"Software\Valve\Steam");
                    var path = key?.GetValue("SteamPath") as string
                        ?? key?.GetValue("InstallPath") as string;
                    if (!string.IsNullOrWhiteSpace(path))
                    {
                        values.Add(path.Replace('/', Path.DirectorySeparatorChar));
                    }
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
                {
                    // Registry discovery is best effort.
                }
            }
        }

        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        if (!string.IsNullOrWhiteSpace(programFilesX86))
        {
            values.Add(Path.Combine(programFilesX86, "Steam"));
        }

        return values.Where(Directory.Exists);
    }

    private static IEnumerable<string> DiscoverLikelyTopLevelRoots(IReadOnlyList<GameProfile> profiles)
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var tokens = profiles
            .Where(profile => profile.Curated)
            .SelectMany(profile => new[] { profile.Id, profile.InstallFolderName, profile.Name })
            .SelectMany(value => value.Split(new[] { ' ', '-', '_' }, StringSplitOptions.RemoveEmptyEntries))
            .Where(token => token.Length >= 3
                && !token.Equals("dedicated", StringComparison.OrdinalIgnoreCase)
                && !token.Equals("server", StringComparison.OrdinalIgnoreCase))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        tokens.Add("server");
        tokens.Add("steamcmd");

        foreach (var drive in DriveInfo.GetDrives().Where(drive => drive.DriveType == DriveType.Fixed && drive.IsReady))
        {
            IEnumerable<string> directories;
            try
            {
                directories = Directory.EnumerateDirectories(drive.RootDirectory.FullName, "*", SearchOption.TopDirectoryOnly).Take(500).ToArray();
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                continue;
            }

            foreach (var directory in directories)
            {
                var name = Path.GetFileName(directory);
                if (tokens.Any(token => name.Contains(token, StringComparison.OrdinalIgnoreCase)))
                {
                    roots.Add(directory);
                }
            }
        }

        return roots.Take(150);
    }

    private static IEnumerable<string> DiscoverCommonRoots()
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        TryAddExistingDirectory(roots, AppPaths.SteamCmdDirectory);

        var commonNames = new[]
        {
            "SteamServers", "Steam-Servers", "GameServers", "Game-Servers",
            "DedicatedServers", "Dedicated-Servers", "Servers", "steamcmd", "SteamCMD"
        };

        foreach (var drive in DriveInfo.GetDrives().Where(drive =>
            drive.DriveType == DriveType.Fixed && drive.IsReady))
        {
            foreach (var name in commonNames)
            {
                TryAddExistingDirectory(roots, Path.Combine(drive.RootDirectory.FullName, name));
            }
        }

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var name in commonNames)
        {
            TryAddExistingDirectory(roots, Path.Combine(userProfile, name));
        }

        return roots;
    }

    private static IEnumerable<string> EnumerateRootAndChildren(string root, int maximumDepth)
    {
        yield return root;
        foreach (var directory in ServerMetadataDetector.SafeEnumerateDirectories(root, maximumDepth))
        {
            yield return directory;
        }
    }

    private static SteamManifest? ParseManifest(string path)
    {
        var text = File.ReadAllText(path);
        var appIdText = ReadVdfValue(text, "appid");
        var installDirectory = ReadVdfValue(text, "installdir");
        if (!int.TryParse(appIdText, out var appId) || appId <= 0)
        {
            return null;
        }

        return new SteamManifest
        {
            AppId = appId,
            Name = ReadVdfValue(text, "name") ?? string.Empty,
            InstallDirectoryName = installDirectory ?? string.Empty
        };
    }

    private static string? ReadVdfValue(string text, string key)
    {
        var match = Regex.Match(
            text,
            $"\\\"{Regex.Escape(key)}\\\"\\s+\\\"([^\\\"]*)\\\"",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return match.Success ? match.Groups[1].Value : null;
    }

    private static bool LooksLikeGenericServerExecutable(string fileName)
    {
        var extension = Path.GetExtension(fileName);
        if (!extension.Equals(".exe", StringComparison.OrdinalIgnoreCase)
            && !extension.Equals(".bat", StringComparison.OrdinalIgnoreCase)
            && !extension.Equals(".cmd", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return fileName.Contains("dedicated", StringComparison.OrdinalIgnoreCase)
            || fileName.Contains("server", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("srcds.exe", StringComparison.OrdinalIgnoreCase);
    }

    private static bool LooksLikeDedicatedServer(string value)
    {
        return value.Contains("dedicated server", StringComparison.OrdinalIgnoreCase)
            || value.EndsWith(" server", StringComparison.OrdinalIgnoreCase)
            || value.Contains("server tool", StringComparison.OrdinalIgnoreCase);
    }

    private static string CleanDisplayName(string value)
    {
        var cleaned = value.Replace(" Dedicated Server", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? "Detected Game Server" : cleaned;
    }

    private static string NormalizePath(string path)
    {
        try
        {
            return Path.GetFullPath(path)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch
        {
            return path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
    }

    private static string NormalizeRelativePath(string path)
    {
        return path.Replace('/', Path.DirectorySeparatorChar)
            .Replace('\\', Path.DirectorySeparatorChar);
    }

    private static void TryAddExistingDirectory(ISet<string> roots, string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            var fullPath = Path.GetFullPath(Environment.ExpandEnvironmentVariables(path));
            if (Directory.Exists(fullPath))
            {
                roots.Add(fullPath);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            // Ignore malformed discovery roots.
        }
    }

    private sealed class SteamManifest
    {
        public int AppId { get; init; }
        public string Name { get; init; } = string.Empty;
        public string InstallDirectoryName { get; init; } = string.Empty;
    }
}
