using ForrestSteamManager.Core.Models;
using ForrestSteamManager.Profiles.Models;

namespace ForrestSteamManager.Service;

public sealed class ServerMetadataDetector
{
    private static readonly HashSet<string> ConfigurationDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "cfg", "config", "configs", "configuration"
    };

    private static readonly HashSet<string> MapDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "map", "maps", "workshop"
    };

    private static readonly HashSet<string> SaveDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "save", "saves", "saved", "savegames", "world", "worlds"
    };

    private static readonly HashSet<string> CommonConfigurationExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cfg", ".ini", ".json", ".xml", ".yaml", ".yml", ".properties", ".toml"
    };

    public void EnrichServer(ServerInstance server, GameProfile profile)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(profile);

        if (string.IsNullOrWhiteSpace(server.InstallDirectory) || !Directory.Exists(server.InstallDirectory))
        {
            return;
        }

        var detectedExecutable = DetectExecutable(server.InstallDirectory, server.ExecutablePath, profile);
        if (!string.IsNullOrWhiteSpace(detectedExecutable))
        {
            server.ExecutablePath = detectedExecutable;
        }

        server.ConfigurationFiles = DetectConfigurationFiles(server.InstallDirectory, profile);
        server.MapDirectories = DetectDirectories(server.InstallDirectory, MapDirectoryNames, maximumDepth: 5);
        server.SaveDirectories = DetectSaveDirectories(server.InstallDirectory, profile);
    }

    public string? DetectExecutable(
        string installDirectory,
        string? requestedExecutable,
        GameProfile profile)
    {
        if (!Directory.Exists(installDirectory))
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(requestedExecutable))
        {
            var requestedPath = Path.IsPathRooted(requestedExecutable)
                ? requestedExecutable
                : Path.Combine(installDirectory, requestedExecutable);
            if (File.Exists(requestedPath))
            {
                return Path.IsPathRooted(requestedExecutable)
                    ? requestedPath
                    : Path.GetRelativePath(installDirectory, requestedPath);
            }
        }

        if (profile.Executables.TryGetValue("windows", out var profileExecutable)
            && !string.IsNullOrWhiteSpace(profileExecutable))
        {
            var profilePath = Path.Combine(installDirectory, profileExecutable);
            if (File.Exists(profilePath))
            {
                return Path.GetRelativePath(installDirectory, profilePath);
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
            var matches = SafeEnumerateFiles(installDirectory, pattern, maximumDepth: 7)
                .Where(path => !IsRuntimeOrClientFile(path))
                .OrderBy(path => RelativeDepth(installDirectory, path))
                .ThenBy(path => path.Length)
                .ToArray();

            var match = matches.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(match))
            {
                return Path.GetRelativePath(installDirectory, match);
            }
        }

        return null;
    }

    public List<string> DetectConfigurationFiles(string installDirectory, GameProfile profile)
    {
        var results = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var definition in profile.ConfigurationFiles)
        {
            var path = Path.Combine(installDirectory, NormalizeRelativePath(definition.Path));
            if (File.Exists(path))
            {
                results.Add(Path.GetFullPath(path));
            }
        }

        foreach (var directory in SafeEnumerateDirectories(installDirectory, maximumDepth: 5))
        {
            if (!ConfigurationDirectoryNames.Contains(Path.GetFileName(directory)))
            {
                continue;
            }

            foreach (var file in SafeEnumerateFiles(directory, "*", maximumDepth: 2))
            {
                if (CommonConfigurationExtensions.Contains(Path.GetExtension(file)))
                {
                    results.Add(Path.GetFullPath(file));
                }

                if (results.Count >= 250)
                {
                    break;
                }
            }

            if (results.Count >= 250)
            {
                break;
            }
        }

        foreach (var file in SafeEnumerateFiles(installDirectory, "*", maximumDepth: 1))
        {
            if (CommonConfigurationExtensions.Contains(Path.GetExtension(file)))
            {
                results.Add(Path.GetFullPath(file));
            }
        }

        return results
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public List<string> DetectSaveDirectories(string installDirectory, GameProfile profile)
    {
        var results = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var userDataRoots = DiscoverUserDataRoots();
        foreach (var relativePath in profile.SaveDirectories)
        {
            var normalized = NormalizeRelativePath(relativePath);
            var path = Path.Combine(installDirectory, normalized);
            if (Directory.Exists(path))
            {
                results.Add(Path.GetFullPath(path));
            }

            foreach (var userRoot in userDataRoots)
            {
                var userPath = Path.Combine(userRoot, normalized);
                if (Directory.Exists(userPath))
                {
                    results.Add(Path.GetFullPath(userPath));
                }
            }

            var leafName = Path.GetFileName(normalized);
            if (leafName.Length >= 5 && results.Count < 40)
            {
                foreach (var userRoot in userDataRoots)
                {
                    foreach (var candidate in SafeEnumerateDirectories(userRoot, maximumDepth: 5)
                        .Where(directory => Path.GetFileName(directory).Equals(leafName, StringComparison.OrdinalIgnoreCase))
                        .Take(10))
                    {
                        results.Add(Path.GetFullPath(candidate));
                    }
                }
            }
        }

        foreach (var directory in DetectDirectories(installDirectory, SaveDirectoryNames, maximumDepth: 6))
        {
            results.Add(directory);
        }

        return results
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public List<string> DetectDirectories(
        string installDirectory,
        IReadOnlySet<string> names,
        int maximumDepth)
    {
        return SafeEnumerateDirectories(installDirectory, maximumDepth)
            .Where(path => names.Contains(Path.GetFileName(path)))
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .Take(100)
            .ToList();
    }

    private static IReadOnlyList<string> DiscoverUserDataRoots()
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var systemDrive = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
        var usersRoot = Path.Combine(systemDrive, "Users");
        if (!Directory.Exists(usersRoot))
        {
            return Array.Empty<string>();
        }

        IEnumerable<string> userDirectories;
        try
        {
            userDirectories = Directory.EnumerateDirectories(usersRoot, "*", SearchOption.TopDirectoryOnly).ToArray();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return Array.Empty<string>();
        }

        foreach (var userDirectory in userDirectories)
        {
            var name = Path.GetFileName(userDirectory);
            if (name.Equals("Public", StringComparison.OrdinalIgnoreCase)
                || name.Equals("Default", StringComparison.OrdinalIgnoreCase)
                || name.Equals("Default User", StringComparison.OrdinalIgnoreCase)
                || name.Equals("All Users", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var candidate in new[]
            {
                userDirectory,
                Path.Combine(userDirectory, "Documents"),
                Path.Combine(userDirectory, "AppData", "Local"),
                Path.Combine(userDirectory, "AppData", "LocalLow"),
                Path.Combine(userDirectory, "AppData", "Roaming")
            })
            {
                if (Directory.Exists(candidate))
                {
                    roots.Add(candidate);
                }
            }
        }

        return roots.ToArray();
    }

    public static IEnumerable<string> SafeEnumerateDirectories(string root, int maximumDepth)
    {
        if (!Directory.Exists(root))
        {
            yield break;
        }

        var rootFullPath = Path.GetFullPath(root);
        var pending = new Queue<(string Path, int Depth)>();
        pending.Enqueue((rootFullPath, 0));
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var examined = 0;

        while (pending.Count > 0 && examined < 30000)
        {
            var current = pending.Dequeue();
            if (!visited.Add(current.Path))
            {
                continue;
            }

            examined++;
            if (current.Depth >= maximumDepth)
            {
                continue;
            }

            IEnumerable<string> directories;
            try
            {
                directories = Directory.EnumerateDirectories(current.Path).ToArray();
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                continue;
            }

            foreach (var directory in directories)
            {
                FileAttributes attributes;
                try
                {
                    attributes = File.GetAttributes(directory);
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
                {
                    continue;
                }

                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    continue;
                }

                yield return directory;
                pending.Enqueue((directory, current.Depth + 1));
            }
        }
    }

    public static IEnumerable<string> SafeEnumerateFiles(
        string root,
        string pattern,
        int maximumDepth)
    {
        if (!Directory.Exists(root))
        {
            yield break;
        }

        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(root, pattern, SearchOption.TopDirectoryOnly).ToArray();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or ArgumentException)
        {
            files = Array.Empty<string>();
        }

        foreach (var file in files)
        {
            yield return file;
        }

        foreach (var directory in SafeEnumerateDirectories(root, maximumDepth))
        {
            try
            {
                files = Directory.EnumerateFiles(directory, pattern, SearchOption.TopDirectoryOnly).ToArray();
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or ArgumentException)
            {
                continue;
            }

            foreach (var file in files)
            {
                yield return file;
            }
        }
    }

    private static int RelativeDepth(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        return relative.Count(character => character == Path.DirectorySeparatorChar || character == Path.AltDirectorySeparatorChar);
    }

    private static string NormalizeRelativePath(string path)
    {
        return path.Replace('/', Path.DirectorySeparatorChar)
            .Replace('\\', Path.DirectorySeparatorChar);
    }

    private static bool IsRuntimeOrClientFile(string path)
    {
        var fileName = Path.GetFileName(path);
        return fileName.Equals("steamcmd.exe", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("steam.exe", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("steamerrorreporter.exe", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("UnityCrashHandler64.exe", StringComparison.OrdinalIgnoreCase)
            || path.Contains($"{Path.DirectorySeparatorChar}steamapps{Path.DirectorySeparatorChar}downloading{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
            || path.Contains($"{Path.DirectorySeparatorChar}_CommonRedist{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);
    }
}
