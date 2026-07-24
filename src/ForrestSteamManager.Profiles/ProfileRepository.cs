using System.Text.Json;
using ForrestSteamManager.Core;
using ForrestSteamManager.Core.Models;
using ForrestSteamManager.Profiles.Models;

namespace ForrestSteamManager.Profiles;

public sealed class ProfileRepository
{
    private readonly IReadOnlyList<string> _directories;
    private readonly string _catalogCachePath;
    private readonly SemaphoreSlim _catalogLock = new(1, 1);

    public ProfileRepository(string catalogCachePath, params string[] directories)
    {
        _catalogCachePath = catalogCachePath;
        _directories = directories
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<IReadOnlyList<GameProfile>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var profiles = await LoadCuratedProfilesAsync(cancellationToken);
        var catalogProfiles = await LoadCatalogCacheAsync(cancellationToken);

        foreach (var profile in catalogProfiles)
        {
            if (profile.SteamAppId > 0 && profiles.Values.Any(existing => existing.SteamAppId == profile.SteamAppId))
            {
                continue;
            }

            profiles[profile.Id] = profile;
        }

        return profiles.Values
            .OrderByDescending(profile => profile.Featured)
            .ThenByDescending(profile => profile.Curated)
            .ThenBy(profile => profile.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<GameProfile?> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        var profiles = await GetAllAsync(cancellationToken);
        return profiles.FirstOrDefault(profile =>
            string.Equals(profile.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<IReadOnlyList<GameProfile>> ReplaceSteamCatalogAsync(
        IEnumerable<SteamCatalogEntry> entries,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);

        await _catalogLock.WaitAsync(cancellationToken);
        try
        {
            var curated = await LoadCuratedProfilesAsync(cancellationToken);
            var curatedAppIds = curated.Values
                .Where(profile => profile.SteamAppId > 0)
                .Select(profile => profile.SteamAppId)
                .ToHashSet();

            var discovered = entries
                .Where(entry => entry.AppId > 0)
                .Where(entry => !curatedAppIds.Contains(entry.AppId))
                .GroupBy(entry => entry.AppId)
                .Select(group => group.First())
                .Select(CreateDiscoveredProfile)
                .OrderBy(profile => profile.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            var cacheDirectory = Path.GetDirectoryName(_catalogCachePath);
            if (!string.IsNullOrWhiteSpace(cacheDirectory))
            {
                Directory.CreateDirectory(cacheDirectory);
            }

            var temporaryPath = _catalogCachePath + ".tmp";
            await File.WriteAllTextAsync(
                temporaryPath,
                JsonSerializer.Serialize(discovered, JsonDefaults.Options),
                cancellationToken);
            File.Move(temporaryPath, _catalogCachePath, overwrite: true);

            return await GetAllAsync(cancellationToken);
        }
        finally
        {
            _catalogLock.Release();
        }
    }

    private async Task<Dictionary<string, GameProfile>> LoadCuratedProfilesAsync(
        CancellationToken cancellationToken)
    {
        var profiles = new Dictionary<string, GameProfile>(StringComparer.OrdinalIgnoreCase);

        foreach (var directory in _directories)
        {
            if (!Directory.Exists(directory))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(directory, "*.json", SearchOption.TopDirectoryOnly))
            {
                await using var stream = File.OpenRead(file);
                var profile = await JsonSerializer.DeserializeAsync<GameProfile>(
                    stream,
                    JsonDefaults.Options,
                    cancellationToken);

                if (profile is null || string.IsNullOrWhiteSpace(profile.Id))
                {
                    continue;
                }

                profiles[profile.Id] = profile;
            }
        }

        return profiles;
    }

    private async Task<IReadOnlyList<GameProfile>> LoadCatalogCacheAsync(
        CancellationToken cancellationToken)
    {
        if (!File.Exists(_catalogCachePath))
        {
            return Array.Empty<GameProfile>();
        }

        try
        {
            await using var stream = File.OpenRead(_catalogCachePath);
            return await JsonSerializer.DeserializeAsync<List<GameProfile>>(
                stream,
                JsonDefaults.Options,
                cancellationToken) ?? [];
        }
        catch (JsonException)
        {
            return Array.Empty<GameProfile>();
        }
        catch (IOException)
        {
            return Array.Empty<GameProfile>();
        }
    }

    private static GameProfile CreateDiscoveredProfile(SteamCatalogEntry entry)
    {
        var safeName = string.IsNullOrWhiteSpace(entry.InstallDirectoryName)
            ? SanitizeFolderName(entry.Name)
            : SanitizeFolderName(entry.InstallDirectoryName);
        var executable = entry.WindowsExecutable?.Trim() ?? string.Empty;

        var searchPatterns = new List<string>();
        if (!string.IsNullOrWhiteSpace(executable))
        {
            searchPatterns.Add(Path.GetFileName(executable));
        }
        searchPatterns.AddRange(["*server*.exe", "*dedicated*.exe", "*.bat", "*.cmd"]);

        return new GameProfile
        {
            ProfileVersion = 1,
            Id = $"steam-{entry.AppId}",
            Name = string.IsNullOrWhiteSpace(entry.Name)
                ? $"Steam Dedicated Server App {entry.AppId}"
                : entry.Name.Trim(),
            Description = "Dedicated-server application discovered directly from Steam's anonymous dedicated-server package.",
            Category = "SteamCMD Catalog",
            SteamAppId = entry.AppId,
            LoginMode = "anonymous",
            Curated = false,
            SupportsWindows = entry.SupportsWindows,
            SupportsLinux = entry.SupportsLinux,
            InstallFolderName = safeName,
            InstallNotes = string.IsNullOrWhiteSpace(executable)
                ? "Steam confirms this App ID is available to an anonymous Steam server session. The manager will install it and automatically scan for its startup executable, configuration files, maps, and saves. Game-specific port defaults are not yet known, so standard Steam server defaults are supplied."
                : $"Steam confirms this App ID is available to an anonymous Steam server session. Steam metadata suggests the Windows startup file '{executable}'. The manager will verify it after installation and scan for configuration files, maps, and saves.",
            CatalogSource = string.IsNullOrWhiteSpace(entry.Source)
                ? "steamcmd-package-17906"
                : entry.Source,
            Executables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["windows"] = executable
            },
            ExecutableSearchPatterns = searchPatterns
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList(),
            Ports =
            [
                new PortDefinition { Key = "game", Name = "Game Port", Protocol = "UDP", DefaultValue = 27015 },
                new PortDefinition { Key = "query", Name = "Query Port", Protocol = "UDP", DefaultValue = 27016 }
            ]
        };
    }

    private static string SanitizeFolderName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars().ToHashSet();
        var cleaned = new string(value
            .Where(character => !invalid.Contains(character))
            .ToArray())
            .Trim();

        return string.IsNullOrWhiteSpace(cleaned) ? "SteamCMD-Server" : cleaned;
    }
}
