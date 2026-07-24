using ForrestSteamManager.Core.Models;
using SteamKit2;

namespace ForrestSteamManager.SteamCmd;

public sealed class SteamPicsCatalogClient
{
    private const uint AnonymousDedicatedServerPackageId = 17906;
    private const int MetadataBatchSize = 50;
    private const int MetadataRetryBatchSize = 10;
    private static readonly TimeSpan ConnectionTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan PackageTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MetadataBatchTimeout = TimeSpan.FromSeconds(35);
    private static readonly TimeSpan MetadataRetryBatchTimeout = TimeSpan.FromSeconds(20);

    public static void RunParserSelfTest()
    {
        var packageRoot = new KeyValue("17906");
        var appIds = new KeyValue("appids");
        appIds.Children.Add(new KeyValue("0", "294420"));
        appIds.Children.Add(new KeyValue("1", "2394010"));
        packageRoot.Children.Add(appIds);

        var parsedIds = ExtractPackageAppIds(packageRoot);
        if (!parsedIds.SequenceEqual([294420, 2394010]))
        {
            throw new InvalidOperationException("Steam PICS package parser self-test failed.");
        }

        var appRoot = new KeyValue("appinfo");
        var common = new KeyValue("common");
        common.Children.Add(new KeyValue("name", "Example Dedicated Server"));
        common.Children.Add(new KeyValue("type", "Tool"));
        common.Children.Add(new KeyValue("oslist", "windows,linux"));
        appRoot.Children.Add(common);

        var config = new KeyValue("config");
        config.Children.Add(new KeyValue("installdir", "Example Server"));
        var launch = new KeyValue("launch");
        var launchItem = new KeyValue("0");
        launchItem.Children.Add(new KeyValue("executable", "ExampleServer.exe"));
        var launchConfig = new KeyValue("config");
        launchConfig.Children.Add(new KeyValue("oslist", "windows"));
        launchItem.Children.Add(launchConfig);
        launch.Children.Add(launchItem);
        config.Children.Add(launch);
        appRoot.Children.Add(config);

        var parsedEntry = ParseAppInfo(123456, appRoot);
        if (!string.Equals(parsedEntry.Name, "Example Dedicated Server", StringComparison.Ordinal)
            || !string.Equals(parsedEntry.InstallDirectoryName, "Example Server", StringComparison.Ordinal)
            || !string.Equals(parsedEntry.WindowsExecutable, "ExampleServer.exe", StringComparison.Ordinal)
            || !parsedEntry.SupportsWindows
            || !parsedEntry.SupportsLinux)
        {
            throw new InvalidOperationException("Steam PICS app metadata parser self-test failed.");
        }
    }

    public async Task<SteamPicsCatalogRefreshResult> RefreshAsync(
        IReadOnlyDictionary<int, SteamCatalogEntry> existingEntries,
        Func<IReadOnlyList<SteamCatalogEntry>, int, int, Task> onCatalogUpdated,
        Action<SteamPicsCatalogProgress>? onProgress = null,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(existingEntries);
        ArgumentNullException.ThrowIfNull(onCatalogUpdated);

        var started = DateTimeOffset.UtcNow;
        using var connection = new SteamPicsConnection(onOutput);

        onProgress?.Invoke(new SteamPicsCatalogProgress
        {
            Phase = "Connecting directly to Steam",
            Message = "Opening a lightweight anonymous Steam network session. SteamCMD is not used for catalog discovery.",
            Percent = 1,
            Elapsed = DateTimeOffset.UtcNow - started
        });

        await connection.ConnectAsync(ConnectionTimeout, cancellationToken);

        onProgress?.Invoke(new SteamPicsCatalogProgress
        {
            Phase = "Reading Steam server package",
            Message = $"Requesting anonymous dedicated-server package {AnonymousDedicatedServerPackageId} directly from Steam.",
            Percent = 4,
            Elapsed = DateTimeOffset.UtcNow - started
        });

        var packageAccessToken = await connection.GetPackageAccessTokenAsync(
            AnonymousDedicatedServerPackageId,
            TimeSpan.FromSeconds(10),
            cancellationToken);

        var packageCallbacks = await connection.RequestProductInfoAsync(
            [],
            [new SteamApps.PICSRequest(AnonymousDedicatedServerPackageId, packageAccessToken)],
            PackageTimeout,
            cancellationToken);

        var packageInfo = packageCallbacks
            .SelectMany(callback => callback.Packages.Values)
            .FirstOrDefault(info => info.ID == AnonymousDedicatedServerPackageId);

        if (packageInfo is null)
        {
            throw new InvalidDataException(
                $"Steam connected successfully but did not return package {AnonymousDedicatedServerPackageId}.");
        }

        var discoveredAppIds = ExtractPackageAppIds(packageInfo.KeyValues);
        if (discoveredAppIds.Count == 0)
        {
            throw new InvalidDataException(
                $"Steam returned package {AnonymousDedicatedServerPackageId}, but it contained no dedicated-server App IDs.");
        }

        var allAppIds = discoveredAppIds
            .Concat(existingEntries.Keys.Where(appId => appId > 0))
            .Distinct()
            .OrderBy(appId => appId)
            .ToArray();

        var catalog = new Dictionary<int, SteamCatalogEntry>();
        foreach (var appId in allAppIds)
        {
            catalog[appId] = existingEntries.TryGetValue(appId, out var existing)
                ? Clone(existing)
                : CreatePlaceholderEntry(appId);
        }

        var unresolved = allAppIds
            .Where(appId => !HasUsefulName(catalog[appId]))
            .ToArray();

        await onCatalogUpdated(
            catalog.Values.OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase).ToArray(),
            allAppIds.Length - unresolved.Length,
            allAppIds.Length);

        onOutput?.Invoke(
            $"Steam returned {discoveredAppIds.Count:N0} anonymous dedicated-server App IDs. The complete ID list is available now; resolving {unresolved.Length:N0} uncached names and startup details in the background.");

        onProgress?.Invoke(new SteamPicsCatalogProgress
        {
            Phase = unresolved.Length == 0 ? "Finalizing catalog" : "Resolving names and details",
            Message = unresolved.Length == 0
                ? $"All {allAppIds.Length:N0} package entries were already cached."
                : $"{allAppIds.Length:N0} package IDs are available now. Resolving {unresolved.Length:N0} uncached entries in direct Steam batches.",
            Percent = unresolved.Length == 0 ? 98 : 10,
            Completed = 0,
            Total = unresolved.Length,
            AvailableEntries = allAppIds.Length,
            Elapsed = DateTimeOffset.UtcNow - started
        });

        var processed = 0;
        var resolved = 0;
        var failedBatches = 0;

        foreach (var batch in unresolved.Chunk(MetadataBatchSize))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var batchNumber = processed / MetadataBatchSize + 1;
            var totalBatches = (int)Math.Ceiling(unresolved.Length / (double)MetadataBatchSize);

            onOutput?.Invoke(
                $"Requesting Steam metadata batch {batchNumber:N0} of {totalBatches:N0} ({batch.Length:N0} App IDs)...");

            IReadOnlyList<SteamApps.PICSProductInfoCallback> callbacks;
            try
            {
                callbacks = await connection.RequestProductInfoAsync(
                    batch.Select(appId => new SteamApps.PICSRequest((uint)appId)).ToArray(),
                    [],
                    MetadataBatchTimeout,
                    cancellationToken);
            }
            catch (TimeoutException)
            {
                onOutput?.Invoke(
                    $"Steam did not finish metadata batch {batchNumber:N0} quickly enough. Retrying that batch as smaller groups so one slow App ID cannot hold up the rest of the catalog.");

                foreach (var retryBatch in batch.Chunk(MetadataRetryBatchSize))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    IReadOnlyList<SteamApps.PICSProductInfoCallback> retryCallbacks;
                    try
                    {
                        retryCallbacks = await connection.RequestProductInfoAsync(
                            retryBatch.Select(appId => new SteamApps.PICSRequest((uint)appId)).ToArray(),
                            [],
                            MetadataRetryBatchTimeout,
                            cancellationToken);
                    }
                    catch (TimeoutException)
                    {
                        failedBatches++;
                        processed += retryBatch.Length;
                        onOutput?.Invoke(
                            $"Steam skipped {retryBatch.Length:N0} optional metadata entries after the smaller retry also timed out. Their App IDs remain visible and installable as placeholders.");
                        await PublishProgressAsync();
                        continue;
                    }

                    MergeResolvedEntries(retryCallbacks);
                    processed += retryBatch.Length;
                    await PublishProgressAsync();
                }

                continue;
            }

            MergeResolvedEntries(callbacks);
            processed += batch.Length;
            await PublishProgressAsync();

            void MergeResolvedEntries(IReadOnlyList<SteamApps.PICSProductInfoCallback> productCallbacks)
            {
                var resolvedEntries = productCallbacks
                    .SelectMany(callback => callback.Apps.Values)
                    .GroupBy(info => info.ID)
                    .Select(group => ParseAppInfo((int)group.Key, group.Last().KeyValues))
                    .ToArray();

                foreach (var entry in resolvedEntries)
                {
                    catalog[entry.AppId] = entry;
                }

                resolved += resolvedEntries.Count(entry => HasUsefulName(entry));
            }

            async Task PublishProgressAsync()
            {
                await onCatalogUpdated(
                    catalog.Values.OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase).ToArray(),
                    allAppIds.Length - unresolved.Length + resolved,
                    allAppIds.Length);

                var percent = CalculateMetadataPercent(processed, unresolved.Length);
                onProgress?.Invoke(new SteamPicsCatalogProgress
                {
                    Phase = "Resolving names and details",
                    Message = $"{allAppIds.Length:N0} packages are usable now. Steam metadata: {processed:N0} of {unresolved.Length:N0} uncached entries checked; {resolved:N0} names filled this refresh.",
                    Percent = percent,
                    Completed = processed,
                    Total = unresolved.Length,
                    AvailableEntries = allAppIds.Length,
                    Elapsed = DateTimeOffset.UtcNow - started
                });
            }
        }

        return new SteamPicsCatalogRefreshResult
        {
            Entries = catalog.Values
                .OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray(),
            DiscoveredAppIds = discoveredAppIds.Count,
            TotalEntries = allAppIds.Length,
            MetadataEntriesChecked = processed,
            NamesResolved = resolved,
            FailedBatches = failedBatches,
            Elapsed = DateTimeOffset.UtcNow - started
        };
    }

    internal static IReadOnlyList<int> ExtractPackageAppIds(KeyValue root)
    {
        var appIdsNode = FindFirst(root, "appids");
        if (appIdsNode is null)
        {
            return [];
        }

        var idsFromValues = appIdsNode.Children
            .Select(child => ParsePositiveInt(child.Value))
            .Where(value => value > 0)
            .Distinct()
            .OrderBy(value => value)
            .ToArray();

        if (idsFromValues.Length > 0)
        {
            return idsFromValues;
        }

        return appIdsNode.Children
            .Select(child => ParsePositiveInt(child.Name))
            .Where(value => value > 0)
            .Distinct()
            .OrderBy(value => value)
            .ToArray();
    }

    internal static SteamCatalogEntry ParseAppInfo(int appId, KeyValue root)
    {
        var common = FindFirst(root, "common");
        var config = FindFirst(root, "config");
        var name = GetDirectValue(common, "name");
        var appType = GetDirectValue(common, "type");
        var osList = GetDirectValue(common, "oslist");
        var installDirectory = GetDirectValue(config, "installdir");
        var windowsExecutable = FindWindowsExecutable(config ?? root);

        var supportsWindows = string.IsNullOrWhiteSpace(osList)
            || ContainsCsvValue(osList, "windows");
        var supportsLinux = ContainsCsvValue(osList, "linux");

        return new SteamCatalogEntry
        {
            AppId = appId,
            Name = string.IsNullOrWhiteSpace(name)
                ? $"Steam Dedicated Server App {appId}"
                : name.Trim(),
            AppType = string.IsNullOrWhiteSpace(appType) ? "Tool" : appType.Trim(),
            InstallDirectoryName = string.IsNullOrWhiteSpace(installDirectory)
                ? (string.IsNullOrWhiteSpace(name) ? $"SteamCMD-Server-{appId}" : name.Trim())
                : installDirectory.Trim(),
            WindowsExecutable = windowsExecutable,
            SupportsWindows = supportsWindows,
            SupportsLinux = supportsLinux,
            Source = string.IsNullOrWhiteSpace(name)
                ? "steam-pics-package-17906-pending"
                : "steam-pics-package-17906"
        };
    }

    internal static SteamCatalogEntry CreatePlaceholderEntry(int appId)
    {
        return new SteamCatalogEntry
        {
            AppId = appId,
            Name = $"Steam Dedicated Server App {appId}",
            AppType = "Tool",
            InstallDirectoryName = $"SteamCMD-Server-{appId}",
            SupportsWindows = true,
            SupportsLinux = false,
            Source = "steam-pics-package-17906-pending"
        };
    }

    private static string FindWindowsExecutable(KeyValue root)
    {
        var launch = FindFirst(root, "launch");
        if (launch is not null)
        {
            foreach (var item in launch.Children)
            {
                var executable = GetDirectValue(item, "executable");
                if (string.IsNullOrWhiteSpace(executable) || !executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var itemConfig = GetDirectChild(item, "config");
                var itemOsList = GetDirectValue(itemConfig, "oslist");
                if (string.IsNullOrWhiteSpace(itemOsList) || ContainsCsvValue(itemOsList, "windows"))
                {
                    return executable.Trim().Replace('/', '\\');
                }
            }
        }

        var candidates = Enumerate(root)
            .Where(node => string.Equals(node.Name, "executable", StringComparison.OrdinalIgnoreCase))
            .Select(node => node.Value?.Trim() ?? string.Empty)
            .Where(value => value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(value => value.Contains("server", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(value => value.Contains("dedicated", StringComparison.OrdinalIgnoreCase))
            .ThenBy(value => value.Length)
            .ToArray();

        return candidates.FirstOrDefault()?.Replace('/', '\\') ?? string.Empty;
    }

    private static IEnumerable<KeyValue> Enumerate(KeyValue root)
    {
        yield return root;
        foreach (var child in root.Children)
        {
            foreach (var descendant in Enumerate(child))
            {
                yield return descendant;
            }
        }
    }

    private static KeyValue? FindFirst(KeyValue root, string name)
    {
        return Enumerate(root).FirstOrDefault(node =>
            string.Equals(node.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private static KeyValue? GetDirectChild(KeyValue? root, string name)
    {
        return root?.Children.FirstOrDefault(child =>
            string.Equals(child.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private static string GetDirectValue(KeyValue? root, string name)
    {
        return GetDirectChild(root, name)?.AsString() ?? string.Empty;
    }

    private static bool ContainsCsvValue(string value, string expected)
    {
        return value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(item => string.Equals(item, expected, StringComparison.OrdinalIgnoreCase));
    }

    private static int ParsePositiveInt(string? value)
    {
        return int.TryParse(value, out var parsed) && parsed > 0 ? parsed : 0;
    }

    private static bool HasUsefulName(SteamCatalogEntry entry)
    {
        return !string.IsNullOrWhiteSpace(entry.Name)
            && !entry.Name.StartsWith("Steam Dedicated Server App ", StringComparison.OrdinalIgnoreCase)
            && !entry.Source.EndsWith("-pending", StringComparison.OrdinalIgnoreCase);
    }

    private static SteamCatalogEntry Clone(SteamCatalogEntry source)
    {
        return new SteamCatalogEntry
        {
            AppId = source.AppId,
            Name = source.Name,
            AppType = source.AppType,
            InstallDirectoryName = source.InstallDirectoryName,
            WindowsExecutable = source.WindowsExecutable,
            SupportsWindows = source.SupportsWindows,
            SupportsLinux = source.SupportsLinux,
            Source = source.Source
        };
    }

    private static double CalculateMetadataPercent(int completed, int total)
    {
        if (total <= 0)
        {
            return 98;
        }

        return Math.Clamp(10d + (88d * completed / total), 10d, 98d);
    }

    private sealed class SteamPicsConnection : IDisposable
    {
        private readonly SteamClient _client;
        private readonly CallbackManager _callbackManager;
        private readonly SteamUser _steamUser;
        private readonly SteamApps _steamApps;
        private readonly Action<string>? _onOutput;
        private readonly CancellationTokenSource _pumpCancellation = new();
        private readonly TaskCompletionSource<bool> _loggedOn = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private Task? _pumpTask;
        private bool _disposing;

        public SteamPicsConnection(Action<string>? onOutput)
        {
            _onOutput = onOutput;
            _client = new SteamClient();
            _callbackManager = new CallbackManager(_client);
            _steamUser = _client.GetHandler<SteamUser>()
                ?? throw new InvalidOperationException("SteamKit did not provide the SteamUser handler.");
            _steamApps = _client.GetHandler<SteamApps>()
                ?? throw new InvalidOperationException("SteamKit did not provide the SteamApps handler.");

            _callbackManager.Subscribe<SteamClient.ConnectedCallback>(_ =>
            {
                _onOutput?.Invoke("Connected to Steam. Signing in anonymously...");
                _steamUser.LogOnAnonymous();
            });

            _callbackManager.Subscribe<SteamUser.LoggedOnCallback>(callback =>
            {
                if (callback.Result == EResult.OK)
                {
                    _onOutput?.Invoke("Anonymous Steam session is ready.");
                    _loggedOn.TrySetResult(true);
                }
                else
                {
                    _loggedOn.TrySetException(new InvalidOperationException(
                        $"Steam anonymous sign-in failed: {callback.Result}."));
                }
            });

            _callbackManager.Subscribe<SteamClient.DisconnectedCallback>(callback =>
            {
                if (_disposing || callback.UserInitiated)
                {
                    return;
                }

                _loggedOn.TrySetException(
                    new IOException("The direct Steam catalog connection was interrupted."));
            });

        }

        public async Task ConnectAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            _pumpTask = Task.Run(PumpCallbacks);
            _onOutput?.Invoke("Connecting directly to the Steam network...");
            _client.Connect();

            try
            {
                await _loggedOn.Task.WaitAsync(timeout, cancellationToken);
            }
            catch (TimeoutException)
            {
                throw new TimeoutException(
                    $"Steam did not complete the anonymous catalog connection within {timeout.TotalSeconds:N0} seconds.");
            }
        }

        public async Task<ulong> GetPackageAccessTokenAsync(
            uint packageId,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            async Task<ulong> ExecuteRequestAsync()
            {
                var callback = await _steamApps.PICSGetAccessTokens(null, packageId);
                return callback.PackageTokens.TryGetValue(packageId, out var token) ? token : 0UL;
            }

            try
            {
                var token = await ExecuteRequestAsync().WaitAsync(timeout, cancellationToken);
                _onOutput?.Invoke(token == 0
                    ? $"Steam did not require a separate access token for package {packageId}."
                    : $"Steam granted catalog access for package {packageId}.");
                return token;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _onOutput?.Invoke(
                    $"Steam did not return a package access token promptly; continuing with the public package request. {ex.Message}");
                return 0UL;
            }
        }

        public async Task<IReadOnlyList<SteamApps.PICSProductInfoCallback>> RequestProductInfoAsync(
            IReadOnlyList<SteamApps.PICSRequest> apps,
            IReadOnlyList<SteamApps.PICSRequest> packages,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            async Task<IReadOnlyList<SteamApps.PICSProductInfoCallback>> ExecuteRequestAsync()
            {
                var resultSet = await _steamApps.PICSGetProductInfo(
                    apps,
                    packages,
                    metaDataOnly: false);
                return resultSet.Results;
            }

            try
            {
                return await ExecuteRequestAsync().WaitAsync(timeout, cancellationToken);
            }
            catch (TimeoutException)
            {
                throw new TimeoutException(
                    $"Steam did not finish the catalog metadata request within {timeout.TotalSeconds:N0} seconds.");
            }
        }

        private void PumpCallbacks()
        {
            try
            {
                while (!_pumpCancellation.IsCancellationRequested)
                {
                    _callbackManager.RunWaitCallbacks(TimeSpan.FromMilliseconds(250));
                }
            }
            catch (Exception ex) when (_pumpCancellation.IsCancellationRequested)
            {
                _ = ex;
            }
            catch (Exception ex)
            {
                _loggedOn.TrySetException(ex);
            }
        }

        public void Dispose()
        {
            _disposing = true;
            try
            {
                _steamUser.LogOff();
            }
            catch
            {
                // The connection may already be gone.
            }

            try
            {
                _client.Disconnect();
            }
            catch
            {
                // Cleanup must not hide a completed refresh.
            }

            _pumpCancellation.Cancel();
            try
            {
                _pumpTask?.Wait(TimeSpan.FromSeconds(2));
            }
            catch
            {
                // The callback pump is being torn down.
            }

            _pumpCancellation.Dispose();
        }
    }
}

public sealed class SteamPicsCatalogProgress
{
    public string Phase { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public double Percent { get; init; }
    public int Completed { get; init; }
    public int Total { get; init; }
    public int AvailableEntries { get; init; }
    public TimeSpan Elapsed { get; init; }
}

public sealed class SteamPicsCatalogRefreshResult
{
    public IReadOnlyList<SteamCatalogEntry> Entries { get; init; } = [];
    public int DiscoveredAppIds { get; init; }
    public int TotalEntries { get; init; }
    public int MetadataEntriesChecked { get; init; }
    public int NamesResolved { get; init; }
    public int FailedBatches { get; init; }
    public TimeSpan Elapsed { get; init; }
}
