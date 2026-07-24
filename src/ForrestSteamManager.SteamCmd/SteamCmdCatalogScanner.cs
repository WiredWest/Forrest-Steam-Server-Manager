using System.Text;
using System.Text.RegularExpressions;
using ForrestSteamManager.Core.Models;

namespace ForrestSteamManager.SteamCmd;

public sealed partial class SteamCmdCatalogScanner
{
    private const int AnonymousDedicatedServerPackageId = 17906;
    private const int NameResolutionBatchSize = 40;

    private readonly SteamCmdRunner _runner;

    public SteamCmdCatalogScanner(SteamCmdRunner runner)
    {
        _runner = runner;
    }

    public static void RunParserSelfTest()
    {
        var packageIds = ParsePackageAppIds(
        [
            "\"appids\"",
            "{",
            "    \"0\"    \"294420\"",
            "    \"1\"    \"2394010\"",
            "}"
        ]);

        if (!packageIds.SequenceEqual([294420, 2394010]))
        {
            throw new InvalidOperationException("SteamCMD package catalog parser self-test failed.");
        }

        if (!SteamCmdProgressParser.TryParsePercentage(
                "Update state (0x61) downloading, progress: 37.5 (123 / 456)",
                out var parsedProgress)
            || Math.Abs(parsedProgress - 37.5) > 0.01)
        {
            throw new InvalidOperationException("SteamCMD progress parser self-test failed.");
        }

        var entries = ParseAppInfo(
        [
            "AppID : 294420, change number : 1",
            "\"common\"",
            "{",
            "    \"name\"    \"7 Days to Die Dedicated Server\"",
            "    \"type\"    \"Tool\"",
            "    \"oslist\"  \"windows,linux\"",
            "}",
            "AppID : 294420, change number : 1",
            "\"config\"",
            "{",
            "    \"installdir\" \"7 Days to Die Dedicated Server\"",
            "    \"executable\" \"7DaysToDieServer.x86_64\"",
            "    \"oslist\" \"linux\"",
            "    \"executable\" \"7DaysToDieServer.exe\"",
            "    \"oslist\" \"windows\"",
            "}"
        ],
        [294420]);

        var entry = entries.SingleOrDefault();
        if (entry is null
            || entry.AppId != 294420
            || !string.Equals(entry.Name, "7 Days to Die Dedicated Server", StringComparison.Ordinal)
            || !string.Equals(entry.WindowsExecutable, "7DaysToDieServer.exe", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("SteamCMD app metadata parser self-test failed.");
        }
    }

    public Task<IReadOnlyList<int>> DiscoverAnonymousDedicatedServerAppIdsAsync(
        string steamCmdExecutable,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        return DiscoverAnonymousDedicatedServerAppIdsAsync(
            steamCmdExecutable,
            onDiscoveredCountChanged: null,
            onHeartbeat: null,
            onOutput: onOutput,
            cancellationToken: cancellationToken);
    }

    public async Task<IReadOnlyList<int>> DiscoverAnonymousDedicatedServerAppIdsAsync(
        string steamCmdExecutable,
        Action<int>? onDiscoveredCountChanged,
        Action<SteamCmdHeartbeat>? onHeartbeat,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        onOutput?.Invoke(
            $"Reading SteamCMD anonymous dedicated-server package {AnonymousDedicatedServerPackageId}...");

        var streamingParser = new PackageAppIdStreamParser();
        var streamedIds = new HashSet<int>();
        var streamSync = new object();
        var lastReportedCount = 0;
        IReadOnlyList<string> packageOutput;

        try
        {
            packageOutput = await RunScriptAsync(
                steamCmdExecutable,
                [
                    "@ShutdownOnFailedCommand 0",
                    "@NoPromptForPassword 1",
                    "login anonymous",
                    $"package_info_print {AnonymousDedicatedServerPackageId}",
                    "quit"
                ],
                line =>
                {
                    if (streamingParser.TryRead(line, out var appId) && appId > 0)
                    {
                        var count = 0;
                        lock (streamSync)
                        {
                            streamedIds.Add(appId);
                            count = streamedIds.Count;
                        }

                        if (count == 1 || count - lastReportedCount >= 25)
                        {
                            lastReportedCount = count;
                            onDiscoveredCountChanged?.Invoke(count);
                        }
                    }

                    onOutput?.Invoke(line);
                },
                new SteamCmdRunOptions
                {
                    HeartbeatInterval = TimeSpan.FromSeconds(2),
                    StallTimeout = TimeSpan.FromSeconds(45),
                    MaximumRuntime = TimeSpan.FromSeconds(75),
                    OnHeartbeat = onHeartbeat
                },
                cancellationToken);
        }
        catch (TimeoutException) when (streamedIds.Count > 0)
        {
            lock (streamSync)
            {
                onOutput?.Invoke(
                    $"SteamCMD stopped responding after returning {streamedIds.Count:N0} package IDs. Forrest will keep the partial list instead of leaving the refresh stuck.");
                onDiscoveredCountChanged?.Invoke(streamedIds.Count);
                return streamedIds.OrderBy(value => value).ToArray();
            }
        }

        var appIds = ParsePackageAppIds(packageOutput)
            .Concat(streamedIds)
            .Distinct()
            .OrderBy(value => value)
            .ToArray();

        if (appIds.Length == 0)
        {
            throw new InvalidDataException(
                "SteamCMD connected to Steam but returned no App IDs from anonymous dedicated-server package 17906.");
        }

        onDiscoveredCountChanged?.Invoke(appIds.Length);
        onOutput?.Invoke(
            $"Steam reported {appIds.Length:N0} anonymously installable dedicated-server App IDs. The list can now be used while names continue resolving in the background.");
        return appIds;
    }

    public async Task ResolveAppNamesInBatchesAsync(
        string steamCmdExecutable,
        IReadOnlyList<int> appIds,
        Func<IReadOnlyList<SteamCatalogEntry>, int, int, Task> onBatchResolved,
        Action<int, int>? onProgress = null,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(onBatchResolved);

        if (appIds.Count == 0)
        {
            return;
        }

        var completed = 0;
        var batchNumber = 0;
        foreach (var batch in appIds.Chunk(NameResolutionBatchSize))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var commands = new List<string>
            {
                "@ShutdownOnFailedCommand 0",
                "@NoPromptForPassword 1",
                "login anonymous"
            };

            // Valve documents app_info_print with one App ID argument. The parser reads
            // only the common/config values Forrest needs and ignores the rest.
            foreach (var appId in batch)
            {
                commands.Add($"app_info_print {appId}");
            }
            commands.Add("quit");

            onOutput?.Invoke(
                $"Resolving names for package batch {batchNumber + 1} ({completed + 1:N0}-{completed + batch.Length:N0} of {appIds.Count:N0})...");

            var seenInBatch = 0;
            var appInfoOutput = await RunScriptAsync(
                steamCmdExecutable,
                commands,
                line =>
                {
                    onOutput?.Invoke(line);
                    if (!AppInfoHeaderRegex().IsMatch(line))
                    {
                        return;
                    }

                    seenInBatch++;
                    if (seenInBatch == 1 || seenInBatch % 10 == 0 || seenInBatch == batch.Length)
                    {
                        onProgress?.Invoke(
                            Math.Min(completed + seenInBatch, appIds.Count),
                            appIds.Count);
                    }
                },
                new SteamCmdRunOptions
                {
                    HeartbeatInterval = TimeSpan.FromSeconds(3),
                    StallTimeout = TimeSpan.FromSeconds(45),
                    MaximumRuntime = TimeSpan.FromSeconds(60),
                    OnHeartbeat = heartbeat =>
                    {
                        if ((int)heartbeat.Elapsed.TotalSeconds % 15 < 3)
                        {
                            onOutput?.Invoke(
                                $"SteamCMD is still resolving this metadata batch. Elapsed {FormatDuration(heartbeat.Elapsed)}; last console activity {FormatDuration(heartbeat.IdleFor)} ago.");
                        }
                    }
                },
                cancellationToken);

            var entries = ParseAppInfo(appInfoOutput, batch);
            completed += batch.Length;
            batchNumber++;
            await onBatchResolved(entries, completed, appIds.Count);

            onOutput?.Invoke(
                $"Resolved package names for {completed:N0} of {appIds.Count:N0} previously uncached App IDs.");
        }
    }

    // Retained for callers and tests that want one complete result.
    public async Task<IReadOnlyList<SteamCatalogEntry>> ScanAnonymousDedicatedServersAsync(
        string steamCmdExecutable,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        var appIds = await DiscoverAnonymousDedicatedServerAppIdsAsync(
            steamCmdExecutable,
            onOutput,
            cancellationToken);

        var entries = appIds.ToDictionary(
            appId => appId,
            CreatePlaceholderEntry);

        await ResolveAppNamesInBatchesAsync(
            steamCmdExecutable,
            appIds,
            (batchEntries, _, _) =>
            {
                foreach (var entry in batchEntries)
                {
                    entries[entry.AppId] = entry;
                }
                return Task.CompletedTask;
            },
            null,
            onOutput,
            cancellationToken);

        return entries.Values
            .OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static SteamCatalogEntry CreatePlaceholderEntry(int appId)
    {
        return new SteamCatalogEntry
        {
            AppId = appId,
            Name = $"Steam Dedicated Server App {appId}",
            AppType = "Tool",
            InstallDirectoryName = $"Steam-Server-{appId}",
            SupportsWindows = true,
            Source = "steamcmd-package-17906-pending"
        };
    }

    private Task<IReadOnlyList<string>> RunScriptAsync(
        string steamCmdExecutable,
        IEnumerable<string> commands,
        Action<string>? onOutput,
        CancellationToken cancellationToken)
    {
        return RunScriptAsync(
            steamCmdExecutable,
            commands,
            onOutput,
            options: null,
            cancellationToken: cancellationToken);
    }

    private async Task<IReadOnlyList<string>> RunScriptAsync(
        string steamCmdExecutable,
        IEnumerable<string> commands,
        Action<string>? onOutput,
        SteamCmdRunOptions? options,
        CancellationToken cancellationToken)
    {
        var scriptPath = Path.Combine(
            Path.GetTempPath(),
            $"forrest-steamcmd-{Guid.NewGuid():N}.txt");
        var lines = new List<string>();
        var sync = new object();

        try
        {
            await File.WriteAllLinesAsync(scriptPath, commands, Encoding.UTF8, cancellationToken);
            var arguments = $"+runscript \"{scriptPath}\"";
            var exitCode = await _runner.RunAsync(
                steamCmdExecutable,
                arguments,
                line =>
                {
                    lock (sync)
                    {
                        lines.Add(line);
                    }
                    onOutput?.Invoke(line);
                },
                options,
                cancellationToken);

            if (exitCode != 0)
            {
                throw new InvalidOperationException(
                    $"SteamCMD catalog query exited with code {exitCode}.");
            }

            lock (sync)
            {
                return lines.ToArray();
            }
        }
        finally
        {
            try
            {
                File.Delete(scriptPath);
            }
            catch
            {
                // Temporary catalog scripts are safe to remove later if Windows still has one open.
            }
        }
    }

    private static string FormatDuration(TimeSpan value)
    {
        if (value.TotalMinutes >= 1)
        {
            return $"{(int)value.TotalMinutes}m {value.Seconds}s";
        }

        return $"{Math.Max(0, (int)value.TotalSeconds)}s";
    }

    private sealed class PackageAppIdStreamParser
    {
        private bool _waitingForBlock;
        private bool _insideBlock;
        private int _depth;

        public bool TryRead(string rawLine, out int appId)
        {
            appId = 0;
            var line = rawLine.Trim();

            if (!_insideBlock
                && line.StartsWith("\"appids\"", StringComparison.OrdinalIgnoreCase))
            {
                _waitingForBlock = true;
                if (line.Contains('{'))
                {
                    _waitingForBlock = false;
                    _insideBlock = true;
                    _depth = 1;
                }
                return false;
            }

            if (_waitingForBlock && line == "{")
            {
                _waitingForBlock = false;
                _insideBlock = true;
                _depth = 1;
                return false;
            }

            if (!_insideBlock)
            {
                return false;
            }

            if (line == "{")
            {
                _depth++;
                return false;
            }

            if (line == "}")
            {
                _depth--;
                if (_depth <= 0)
                {
                    _insideBlock = false;
                }
                return false;
            }

            var match = QuotedPairRegex().Match(line);
            return match.Success
                && int.TryParse(match.Groups["value"].Value, out appId)
                && appId > 0;
        }
    }

    private static IReadOnlyList<int> ParsePackageAppIds(IEnumerable<string> lines)
    {
        var appIds = new List<int>();
        var waitingForBlock = false;
        var insideBlock = false;
        var depth = 0;

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();

            if (!insideBlock
                && line.StartsWith("\"appids\"", StringComparison.OrdinalIgnoreCase))
            {
                waitingForBlock = true;
                if (line.Contains('{'))
                {
                    waitingForBlock = false;
                    insideBlock = true;
                    depth = 1;
                }
                continue;
            }

            if (waitingForBlock && line == "{")
            {
                waitingForBlock = false;
                insideBlock = true;
                depth = 1;
                continue;
            }

            if (!insideBlock)
            {
                continue;
            }

            if (line == "{")
            {
                depth++;
                continue;
            }

            if (line == "}")
            {
                depth--;
                if (depth <= 0)
                {
                    break;
                }
                continue;
            }

            var match = QuotedPairRegex().Match(line);
            if (match.Success && int.TryParse(match.Groups["value"].Value, out var appId) && appId > 0)
            {
                appIds.Add(appId);
            }
        }

        return appIds;
    }

    private static IReadOnlyList<SteamCatalogEntry> ParseAppInfo(
        IReadOnlyList<string> lines,
        IEnumerable<int> requestedAppIds)
    {
        var requested = requestedAppIds.ToHashSet();
        var entries = new Dictionary<int, SteamCatalogEntry>();
        var currentAppId = 0;
        var currentBlock = new List<string>();

        void CommitCurrent()
        {
            if (currentAppId <= 0 || !requested.Contains(currentAppId) || currentBlock.Count == 0)
            {
                currentBlock.Clear();
                return;
            }

            var text = string.Join(Environment.NewLine, currentBlock);
            var name = ReadQuotedValue(text, "name");
            var type = ReadQuotedValue(text, "type");
            var osList = ReadQuotedValue(text, "oslist");
            var installDirectory = ReadQuotedValue(text, "installdir");
            var executable = ReadWindowsExecutable(text);

            entries.TryGetValue(currentAppId, out var existing);

            var resolvedName = !string.IsNullOrWhiteSpace(name)
                ? name
                : existing?.Name ?? $"Steam Dedicated Server App {currentAppId}";
            var resolvedType = !string.IsNullOrWhiteSpace(type)
                ? type
                : existing?.AppType ?? "Tool";
            var resolvedInstallDirectory = !string.IsNullOrWhiteSpace(installDirectory)
                ? SanitizeFolderName(installDirectory)
                : existing?.InstallDirectoryName ?? SanitizeFolderName(resolvedName);
            var resolvedExecutable = !string.IsNullOrWhiteSpace(executable)
                ? NormalizeExecutable(executable)
                : existing?.WindowsExecutable ?? string.Empty;
            var supportsWindows = string.IsNullOrWhiteSpace(osList)
                ? existing?.SupportsWindows ?? true
                : existing?.SupportsWindows == true
                    || osList.Contains("windows", StringComparison.OrdinalIgnoreCase);
            var supportsLinux = string.IsNullOrWhiteSpace(osList)
                ? existing?.SupportsLinux ?? false
                : existing?.SupportsLinux == true
                    || osList.Contains("linux", StringComparison.OrdinalIgnoreCase);

            entries[currentAppId] = new SteamCatalogEntry
            {
                AppId = currentAppId,
                Name = resolvedName,
                AppType = resolvedType,
                InstallDirectoryName = resolvedInstallDirectory,
                WindowsExecutable = resolvedExecutable,
                SupportsWindows = supportsWindows,
                SupportsLinux = supportsLinux,
                Source = string.IsNullOrWhiteSpace(name)
                    ? "steamcmd-package-17906-pending"
                    : "steamcmd-package-17906"
            };

            currentBlock.Clear();
        }

        foreach (var rawLine in lines)
        {
            var header = AppInfoHeaderRegex().Match(rawLine);
            if (header.Success && int.TryParse(header.Groups["appid"].Value, out var headerAppId))
            {
                CommitCurrent();
                currentAppId = headerAppId;
                currentBlock.Add(rawLine);
                continue;
            }

            if (currentAppId > 0)
            {
                currentBlock.Add(rawLine);
            }
        }

        CommitCurrent();
        return entries.Values.ToArray();
    }

    private static string ReadQuotedValue(string block, string key)
    {
        var match = Regex.Match(
            block,
            $"\\\"{Regex.Escape(key)}\\\"\\s+\\\"(?<value>[^\\\"]*)\\\"",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return match.Success ? match.Groups["value"].Value.Trim() : string.Empty;
    }

    private static string ReadWindowsExecutable(string block)
    {
        var matches = Regex.Matches(
            block,
            "\"executable\"\\s+\"(?<value>[^\"]+)\"",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        if (matches.Count == 0)
        {
            return string.Empty;
        }

        foreach (Match match in matches)
        {
            var nextStart = match.Index + match.Length;
            var nextExecutable = block.IndexOf("\"executable\"", nextStart, StringComparison.OrdinalIgnoreCase);
            var sectionEnd = nextExecutable >= 0
                ? nextExecutable
                : Math.Min(block.Length, nextStart + 1800);
            var section = block[nextStart..sectionEnd];
            var osList = ReadQuotedValue(section, "oslist");
            if (osList.Contains("windows", StringComparison.OrdinalIgnoreCase))
            {
                return match.Groups["value"].Value.Trim();
            }
        }

        var executableMatch = matches
            .Cast<Match>()
            .FirstOrDefault(match =>
                match.Groups["value"].Value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));

        return (executableMatch ?? matches[0]).Groups["value"].Value.Trim();
    }

    private static string NormalizeExecutable(string executable)
    {
        return executable
            .Replace('/', Path.DirectorySeparatorChar)
            .TrimStart(Path.DirectorySeparatorChar)
            .Trim();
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

    [GeneratedRegex("\\bAppID\\s*:\\s*(?<appid>\\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AppInfoHeaderRegex();

    [GeneratedRegex("^\\\"(?<key>\\d+)\\\"\\s+\\\"(?<value>\\d+)\\\"$", RegexOptions.CultureInvariant)]
    private static partial Regex QuotedPairRegex();
}
