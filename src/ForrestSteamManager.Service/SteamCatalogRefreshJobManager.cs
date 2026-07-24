using ForrestSteamManager.Core;
using ForrestSteamManager.Core.Models;
using ForrestSteamManager.Profiles;
using ForrestSteamManager.Profiles.Models;
using ForrestSteamManager.SteamCmd;

namespace ForrestSteamManager.Service;

public sealed class SteamCatalogRefreshJobManager
{
    private const int MaxRecentOutputLines = 80;

    private readonly SteamPicsCatalogClient _picsCatalog;
    private readonly ProfileRepository _profiles;
    private readonly object _sync = new();
    private SteamCatalogRefreshSnapshot? _current;

    public SteamCatalogRefreshJobManager(
        SteamPicsCatalogClient picsCatalog,
        ProfileRepository profiles)
    {
        _picsCatalog = picsCatalog;
        _profiles = profiles;
    }

    public SteamCatalogRefreshSnapshot Start()
    {
        lock (_sync)
        {
            if (_current is { IsRunning: true })
            {
                return Clone(_current);
            }

            var now = DateTimeOffset.UtcNow;
            _current = new SteamCatalogRefreshSnapshot
            {
                JobId = Guid.NewGuid(),
                State = "queued",
                Phase = "Queued",
                Message = "Catalog refresh queued. The current package list remains available.",
                StartedUtc = now,
                UpdatedUtc = now,
                Revision = 1
            };

            var jobId = _current.JobId;
            _ = Task.Run(() => RunAsync(jobId));
            return Clone(_current);
        }
    }

    public SteamCatalogRefreshSnapshot Get(Guid? jobId = null)
    {
        lock (_sync)
        {
            if (_current is null)
            {
                return new SteamCatalogRefreshSnapshot
                {
                    State = "idle",
                    Phase = "Idle",
                    Message = "No Steam package catalog refresh is currently running.",
                    UpdatedUtc = DateTimeOffset.UtcNow
                };
            }

            if (jobId.HasValue && jobId.Value != Guid.Empty && _current.JobId != jobId.Value)
            {
                throw new KeyNotFoundException("The requested catalog refresh job is no longer available.");
            }

            return Clone(_current);
        }
    }

    private async Task RunAsync(Guid jobId)
    {
        var logPath = Path.Combine(
            AppPaths.LogsDirectory,
            $"steam-catalog-{DateTimeOffset.Now:yyyyMMdd-HHmmss}.log");
        var logSync = new object();

        void Log(string message)
        {
            lock (logSync)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
                File.AppendAllText(
                    logPath,
                    $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} {message}{Environment.NewLine}");
            }
            AddOutput(jobId, message);
        }

        try
        {
            var startingProfiles = await _profiles.GetAllAsync();
            var knownEntries = startingProfiles
                .Where(profile => profile.SteamAppId > 0)
                .GroupBy(profile => profile.SteamAppId)
                .ToDictionary(group => group.Key, group => ToCatalogEntry(group.First()));

            Update(jobId, snapshot =>
            {
                snapshot.State = "running";
                snapshot.Phase = "Connecting directly to Steam";
                snapshot.AvailableProfiles = startingProfiles.Count;
                snapshot.Message = $"Sorry for the wait. Forrest is opening a lightweight anonymous Steam connection. The current {startingProfiles.Count:N0} packages remain available, and you can install from that populated list while refresh continues.";
                snapshot.Percent = 1;
            });

            var result = await _picsCatalog.RefreshAsync(
                knownEntries,
                async (entries, resolved, total) =>
                {
                    var profiles = await _profiles.ReplaceSteamCatalogAsync(entries);
                    Update(jobId, snapshot =>
                    {
                        snapshot.TotalAppIds = total;
                        snapshot.ResolvedAppIds = Math.Min(resolved, total);
                        snapshot.AvailableProfiles = profiles.Count;
                    }, catalogChanged: true);
                },
                progress =>
                {
                    Update(jobId, snapshot =>
                    {
                        snapshot.Phase = progress.Phase;
                        snapshot.Message = progress.Message;
                        snapshot.Percent = progress.Percent;
                        if (progress.AvailableEntries > 0)
                        {
                            snapshot.TotalAppIds = progress.AvailableEntries;
                        }
                    });
                },
                Log,
                CancellationToken.None);

            var finalProfiles = await _profiles.GetAllAsync();
            Update(jobId, snapshot =>
            {
                snapshot.State = "completed";
                snapshot.Phase = "Complete";
                snapshot.Message = result.FailedBatches == 0
                    ? $"Steam catalog refresh finished. {finalProfiles.Count:N0} installable packages are available. Steam returned {result.DiscoveredAppIds:N0} dedicated-server App IDs, checked {result.MetadataEntriesChecked:N0} uncached metadata entries, and filled {result.NamesResolved:N0} names in {FormatDuration(result.Elapsed)}."
                    : $"Steam catalog refresh finished with partial metadata. {finalProfiles.Count:N0} installable packages are available. {result.FailedBatches:N0} slow metadata batches were skipped, but their App IDs remain usable and can be filled on a later refresh.";
                snapshot.Percent = 100;
                snapshot.TotalAppIds = result.TotalEntries;
                snapshot.AvailableProfiles = finalProfiles.Count;
                snapshot.CompletedUtc = DateTimeOffset.UtcNow;
            });
            Log($"DIRECT STEAM CATALOG REFRESH COMPLETE: {finalProfiles.Count:N0} profiles available. Log: {logPath}");
        }
        catch (Exception ex)
        {
            var fallbackProfiles = await _profiles.GetAllAsync();
            Log($"DIRECT STEAM CATALOG REFRESH FAILED: {ex}");
            Update(jobId, snapshot =>
            {
                snapshot.State = "completed";
                snapshot.Phase = "Completed with cached catalog";
                snapshot.Message = $"Steam did not complete the direct catalog request, so Forrest kept the existing {fallbackProfiles.Count:N0} populated packages instead of leaving refresh stuck. You can continue installing from that list and try again later. {ex.Message}";
                snapshot.Percent = 100;
                snapshot.AvailableProfiles = fallbackProfiles.Count;
                snapshot.Error = ex.ToString();
                snapshot.CompletedUtc = DateTimeOffset.UtcNow;
            });
        }
    }

    private static SteamCatalogEntry ToCatalogEntry(GameProfile profile)
    {
        profile.Executables.TryGetValue("windows", out var executable);
        return new SteamCatalogEntry
        {
            AppId = profile.SteamAppId,
            Name = profile.Name,
            AppType = "Tool",
            InstallDirectoryName = profile.InstallFolderName,
            WindowsExecutable = executable ?? string.Empty,
            SupportsWindows = profile.SupportsWindows,
            SupportsLinux = profile.SupportsLinux,
            Source = profile.CatalogSource
        };
    }

    private static string FormatDuration(TimeSpan value)
    {
        if (value.TotalMinutes >= 1)
        {
            return $"{(int)value.TotalMinutes}m {value.Seconds}s";
        }

        return $"{Math.Max(0, (int)value.TotalSeconds)}s";
    }

    private void AddOutput(Guid jobId, string message)
    {
        lock (_sync)
        {
            if (_current is null || _current.JobId != jobId)
            {
                return;
            }

            _current.RecentOutput.Add(message);
            while (_current.RecentOutput.Count > MaxRecentOutputLines)
            {
                _current.RecentOutput.RemoveAt(0);
            }
            _current.UpdatedUtc = DateTimeOffset.UtcNow;
        }
    }

    private void Update(
        Guid jobId,
        Action<SteamCatalogRefreshSnapshot> update,
        bool catalogChanged = false)
    {
        lock (_sync)
        {
            if (_current is null || _current.JobId != jobId)
            {
                return;
            }

            update(_current);
            _current.UpdatedUtc = DateTimeOffset.UtcNow;
            if (catalogChanged)
            {
                _current.Revision++;
            }
        }
    }

    private static SteamCatalogRefreshSnapshot Clone(SteamCatalogRefreshSnapshot source)
    {
        return new SteamCatalogRefreshSnapshot
        {
            JobId = source.JobId,
            State = source.State,
            Phase = source.Phase,
            Message = source.Message,
            Percent = source.Percent,
            TotalAppIds = source.TotalAppIds,
            ResolvedAppIds = source.ResolvedAppIds,
            AvailableProfiles = source.AvailableProfiles,
            Revision = source.Revision,
            Error = source.Error,
            StartedUtc = source.StartedUtc,
            UpdatedUtc = source.UpdatedUtc,
            CompletedUtc = source.CompletedUtc,
            RecentOutput = source.RecentOutput.ToList()
        };
    }
}
