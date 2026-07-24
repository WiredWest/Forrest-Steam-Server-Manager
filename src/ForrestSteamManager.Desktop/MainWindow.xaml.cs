using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ForrestSteamManager.Core;
using ForrestSteamManager.Core.Models;
using ForrestSteamManager.Desktop.Services;
using ForrestSteamManager.Ipc;
using ForrestSteamManager.Profiles.Models;
using Microsoft.Win32;

namespace ForrestSteamManager.Desktop;

public partial class MainWindow : Window
{
    private readonly ManagerPipeClient _client = new();
    private IReadOnlyList<GameProfile> _profiles = Array.Empty<GameProfile>();
    private IReadOnlyList<ServerOverview> _lastServers = Array.Empty<ServerOverview>();
    private bool _firstRunFlowCompleted;
    private bool _portableStartAttempted;
    private bool _busy;
    private bool _serviceOnline;
    private Process? _portableServiceProcess;
    private string _currentPage = "dashboard";
    private Task? _catalogMonitorTask;
    private Guid? _catalogMonitorJobId;
    private long _lastCatalogRevision = -1;
    private bool _installWizardOpening;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += MainWindow_Loaded;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        ShowPage("dashboard");
        await RefreshAsync(attemptPortableStart: true);
        await RunFirstSetupFlowIfNeededAsync();
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        await RefreshAsync(attemptPortableStart: true);
    }

    private void NavigationButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string page })
        {
            ShowPage(page);
        }
    }

    private async void AddServerButton_Click(object sender, RoutedEventArgs e)
    {
        if (_installWizardOpening)
        {
            return;
        }

        _installWizardOpening = true;
        SetInstallButtonsBusy(true);
        StatusText.Text = "Opening the new server installer…";
        await Dispatcher.Yield(DispatcherPriority.Render);

        try
        {
            await OpenInstallWizardAsync();
        }
        finally
        {
            _installWizardOpening = false;
            SetInstallButtonsBusy(false);
        }
    }

    private async void RegisterExistingButton_Click(object sender, RoutedEventArgs e)
    {
        await OpenRegisterExistingWindowAsync();
    }

    private async void ScanServersButton_Click(object sender, RoutedEventArgs e)
    {
        await ScanAndImportExistingServersAsync(new ServerDiscoveryRequest());
    }

    private async void ScanFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Choose a folder containing one or more game servers",
            Multiselect = false
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        await ScanAndImportExistingServersAsync(new ServerDiscoveryRequest
        {
            AdditionalRoots = [dialog.FolderName],
            IncludeCommonLocations = false,
            IncludeSteamLibraries = false
        });
    }

    private async void RefreshCatalogButton_Click(object sender, RoutedEventArgs e)
    {
        if (!await EnsureServiceAvailableAsync())
        {
            return;
        }

        try
        {
            var snapshot = await _client.SendForPayloadAsync<SteamCatalogRefreshSnapshot>(
                IpcRequest.Create(IpcCommands.StartSteamCatalogRefresh),
                timeoutMilliseconds: 15_000);

            UpdateCatalogRefreshUi(snapshot);
            StatusText.Text = "Sorry for the wait—Steam catalog discovery is running in the background. You can keep using Forrest and install from the packages already populated.";
            BeginCatalogMonitoring(snapshot.JobId, notifyWhenFinished: true);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Catalog Refresh Failed", MessageBoxButton.OK, MessageBoxImage.Error);
            StatusText.Text = ex.Message;
        }
    }

    private void BeginCatalogMonitoring(Guid jobId, bool notifyWhenFinished)
    {
        if (_catalogMonitorTask is { IsCompleted: false } && _catalogMonitorJobId == jobId)
        {
            return;
        }

        _catalogMonitorJobId = jobId;
        _catalogMonitorTask = MonitorCatalogRefreshAsync(jobId, notifyWhenFinished);
    }

    private async Task ResumeCatalogRefreshMonitoringAsync()
    {
        if (!_serviceOnline)
        {
            return;
        }

        try
        {
            var snapshot = await _client.SendForPayloadAsync<SteamCatalogRefreshSnapshot>(
                IpcRequest.Create(IpcCommands.GetSteamCatalogRefresh, new SteamCatalogRefreshJobIdRequest()),
                timeoutMilliseconds: 5_000);
            UpdateCatalogRefreshUi(snapshot);
            if (snapshot.IsRunning)
            {
                BeginCatalogMonitoring(snapshot.JobId, notifyWhenFinished: true);
            }
        }
        catch
        {
            // Catalog monitoring is supplemental and must not interrupt normal server management.
        }
    }

    private async Task MonitorCatalogRefreshAsync(Guid jobId, bool notifyWhenFinished)
    {
        var completionNotified = false;
        try
        {
            while (true)
            {
                var snapshot = await _client.SendForPayloadAsync<SteamCatalogRefreshSnapshot>(
                    IpcRequest.Create(
                        IpcCommands.GetSteamCatalogRefresh,
                        new SteamCatalogRefreshJobIdRequest { JobId = jobId }),
                    timeoutMilliseconds: 10_000);

                UpdateCatalogRefreshUi(snapshot);
                if (snapshot.Revision != _lastCatalogRevision)
                {
                    _lastCatalogRevision = snapshot.Revision;
                    await LoadProfilesOnlyAsync();
                }

                if (snapshot.IsComplete)
                {
                    if (notifyWhenFinished && !completionNotified)
                    {
                        completionNotified = true;
                        var installerIsOpen = OwnedWindows
                            .OfType<InstallServerWindow>()
                            .Any(window => window.IsVisible);
                        if (!installerIsOpen)
                        {
                            var title = snapshot.State == "completed"
                                ? "Steam Catalog Refresh Finished"
                                : "Steam Catalog Refresh Stopped";
                            var icon = snapshot.State == "completed"
                                ? MessageBoxImage.Information
                                : MessageBoxImage.Warning;
                            MessageBox.Show(
                                this,
                                snapshot.Message,
                                title,
                                MessageBoxButton.OK,
                                icon);
                        }
                    }
                    break;
                }

                await Task.Delay(1_500);
            }
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or OperationCanceledException or InvalidOperationException)
        {
            StatusText.Text = $"Catalog refresh status could not be read: {ex.Message}";
        }
        finally
        {
            if (_catalogMonitorJobId == jobId)
            {
                _catalogMonitorJobId = null;
            }
        }
    }

    private async Task LoadProfilesOnlyAsync()
    {
        _profiles = await _client.SendForPayloadAsync<List<GameProfile>>(
            IpcRequest.Create(IpcCommands.GetProfiles),
            timeoutMilliseconds: 10_000);
        ProfileCountText.Text = _profiles.Count.ToString();
        RenderSteamCmdPage();
        RenderProfilesPage();
    }

    private void UpdateCatalogRefreshUi(SteamCatalogRefreshSnapshot snapshot)
    {
        if (snapshot.State == "idle")
        {
            CatalogRefreshBanner.Visibility = Visibility.Collapsed;
            RefreshCatalogButton.IsEnabled = true;
            RefreshCatalogButton.Content = "Refresh Steam Package Catalog";
            return;
        }

        CatalogRefreshBanner.Visibility = Visibility.Visible;
        CatalogRefreshPhaseText.Text = snapshot.Phase;
        var elapsed = snapshot.StartedUtc == default
            ? TimeSpan.Zero
            : DateTimeOffset.UtcNow - snapshot.StartedUtc;
        var elapsedText = elapsed.TotalMinutes >= 1
            ? $"{(int)elapsed.TotalMinutes}m {elapsed.Seconds}s"
            : $"{Math.Max(0, elapsed.Seconds)}s";
        CatalogRefreshMessageText.Text = snapshot.IsRunning
            ? $"{snapshot.Message} Elapsed: {elapsedText}."
            : snapshot.Message;
        CatalogRefreshProgressBar.IsIndeterminate = snapshot.IsRunning && snapshot.TotalAppIds == 0;
        CatalogRefreshProgressBar.Value = Math.Clamp(snapshot.Percent, 0, 100);
        CatalogRefreshPercentText.Text = snapshot.IsRunning
            ? $"{snapshot.Percent:0}%"
            : snapshot.State == "completed" ? "Complete" : "Stopped";
        RefreshCatalogButton.IsEnabled = !snapshot.IsRunning;
        RefreshCatalogButton.Content = snapshot.IsRunning
            ? "Refreshing in Background…"
            : "Refresh Steam Package Catalog";
        StatusText.Text = snapshot.Message;
    }

    private void OpenSteamCmdFolderButton_Click(object sender, RoutedEventArgs e)
    {
        AppPaths.EnsureDirectories();
        OpenPath(AppPaths.SteamCmdDirectory);
    }

    private void OpenServiceLogButton_Click(object sender, RoutedEventArgs e)
    {
        AppPaths.EnsureDirectories();
        if (!File.Exists(AppPaths.ServiceLogPath))
        {
            File.WriteAllText(AppPaths.ServiceLogPath, "No service log entries have been written yet." + Environment.NewLine);
        }
        OpenPath(AppPaths.ServiceLogPath);
    }

    private async void RepairServiceButton_Click(object sender, RoutedEventArgs e)
    {
        await RepairOrInstallServiceAsync();
    }

    private async Task RunFirstSetupFlowIfNeededAsync()
    {
        if (_firstRunFlowCompleted || !_serviceOnline || _lastServers.Count != 0)
        {
            return;
        }

        _firstRunFlowCompleted = true;
        var imported = await ScanAndImportExistingServersAsync(
            new ServerDiscoveryRequest(),
            showNothingFoundMessage: false);

        if (!imported && _lastServers.Count == 0)
        {
            await OpenInstallWizardAsync();
        }
    }

    private async Task<bool> ScanAndImportExistingServersAsync(
        ServerDiscoveryRequest request,
        bool showNothingFoundMessage = true)
    {
        if (_busy || !await EnsureServiceAvailableAsync())
        {
            return false;
        }

        SetBusy(true, "Scanning Steam libraries and common server folders…");
        try
        {
            var detections = await _client.SendForPayloadAsync<List<DetectedServerInstallation>>(
                IpcRequest.Create(IpcCommands.DiscoverExistingServers, request),
                timeoutMilliseconds: 180000);

            var unregistered = detections.Where(item => !item.AlreadyRegistered).ToArray();
            if (unregistered.Length == 0)
            {
                StatusText.Text = "No unregistered dedicated-server installations were found.";
                if (showNothingFoundMessage)
                {
                    MessageBox.Show(
                        this,
                        "No unregistered game server installations were found in the scanned locations. You can scan a specific folder or install a new SteamCMD package.",
                        "No Existing Servers Found",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
                return false;
            }

            var dialog = new DetectedServersWindow(unregistered, _profiles) { Owner = this };
            if (dialog.ShowDialog() != true || dialog.SelectedServers.Count == 0)
            {
                StatusText.Text = $"Found {unregistered.Length} server installation candidate(s); none were imported.";
                return false;
            }

            var importedCount = 0;
            foreach (var detectedServer in dialog.SelectedServers)
            {
                var serverToSave = detectedServer;
                if (detectedServer.DetectionConfidence < 80
                    || string.IsNullOrWhiteSpace(detectedServer.ExecutablePath))
                {
                    var review = new AddServerWindow(_profiles, detectedServer)
                    {
                        Owner = this,
                        Title = "Confirm Detected Server"
                    };
                    if (review.ShowDialog() != true || review.CreatedServer is null)
                    {
                        continue;
                    }

                    serverToSave = review.CreatedServer;
                    serverToSave.ImportedFromScan = true;
                    serverToSave.DetectionSource = detectedServer.DetectionSource;
                    serverToSave.DetectionConfidence = detectedServer.DetectionConfidence;
                }

                var response = await _client.SendAsync(
                    IpcRequest.Create(IpcCommands.AddOrUpdateServer, serverToSave),
                    timeoutMilliseconds: 15000);
                if (!response.Success)
                {
                    throw new InvalidOperationException(response.Message);
                }
                importedCount++;
            }

            SetBusy(false);
            await RefreshAsync(attemptPortableStart: false);
            ShowPage("servers");
            StatusText.Text = $"Imported {importedCount} existing server installation{(importedCount == 1 ? string.Empty : "s")}.";
            return importedCount > 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Server Discovery Failed", MessageBoxButton.OK, MessageBoxImage.Error);
            StatusText.Text = ex.Message;
            return false;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task OpenInstallWizardAsync()
    {
        if (_busy || !await EnsureServiceAvailableAsync())
        {
            return;
        }

        if (_profiles.Count == 0)
        {
            await RefreshAsync(attemptPortableStart: false);
        }

        if (_profiles.Count == 0)
        {
            MessageBox.Show(
                this,
                "The background manager is connected, but no installable game profiles were loaded. Repair the installation or open Game Profiles to refresh the catalog.",
                "No Install Packages Available",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var dialog = new InstallServerWindow(
            _profiles,
            _lastServers.Select(server => server.Instance).ToArray(),
            _client)
        {
            Owner = this
        };
        if (dialog.ShowDialog() == true && dialog.ServerInstalled)
        {
            await RefreshAsync(attemptPortableStart: false);
            ShowPage("servers");
        }

        await ResumeCatalogRefreshMonitoringAsync();
    }

    private async Task OpenRegisterExistingWindowAsync()
    {
        if (_busy || !await EnsureServiceAvailableAsync())
        {
            return;
        }

        var dialog = new AddServerWindow(_profiles) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.CreatedServer is null)
        {
            return;
        }

        await RunCommandAsync(
            IpcRequest.Create(IpcCommands.AddOrUpdateServer, dialog.CreatedServer),
            "Inspecting and saving the server registration…");
        ShowPage("servers");
    }

    private async Task<bool> EnsureServiceAvailableAsync()
    {
        if (_serviceOnline)
        {
            return true;
        }

        await RefreshAsync(attemptPortableStart: true);
        if (_serviceOnline)
        {
            return true;
        }

        var answer = MessageBox.Show(
            this,
            "The local background manager is not running. Repair or install it now? Windows may ask for administrator approval.",
            "Background Service Offline",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (answer == MessageBoxResult.Yes)
        {
            await RepairOrInstallServiceAsync();
        }

        return _serviceOnline;
    }

    private async Task RepairOrInstallServiceAsync()
    {
        var installerScript = FindPackageFile(Path.Combine("scripts", "install-manager.ps1"))
            ?? FindPackageFile(Path.Combine("scripts", "install-service.ps1"));
        if (installerScript is null)
        {
            MessageBox.Show(
                this,
                "The service installer script could not be found beside this application. Re-extract or republish the complete standalone package.",
                "Installer Missing",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return;
        }

        try
        {
            SetBusy(true, "Waiting for administrator approval to repair the service…");
            if (_portableServiceProcess is { HasExited: false })
            {
                _portableServiceProcess.Kill(entireProcessTree: true);
                await _portableServiceProcess.WaitForExitAsync();
                _portableServiceProcess.Dispose();
                _portableServiceProcess = null;
                await Task.Delay(500);
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = installerScript.EndsWith("install-manager.ps1", StringComparison.OrdinalIgnoreCase)
                    ? $"-NoProfile -ExecutionPolicy Bypass -File \"{installerScript}\" -NoLaunch"
                    : $"-NoProfile -ExecutionPolicy Bypass -File \"{installerScript}\"",
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = Path.GetDirectoryName(installerScript)!
            };
            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("The service installer did not start.");
            await process.WaitForExitAsync();
            if (process.ExitCode != 0)
            {
                var logTail = ReadServiceLogTail(35);
                throw new InvalidOperationException(
                    $"The service installer exited with code {process.ExitCode}.{Environment.NewLine}{Environment.NewLine}{logTail}");
            }

            SetBusy(true, "Waiting for the repaired service to open its control channel…");
            Exception? lastFailure = null;
            for (var attempt = 0; attempt < 30; attempt++)
            {
                await Task.Delay(500);
                try
                {
                    await LoadServiceDataAsync();
                    lastFailure = null;
                    break;
                }
                catch (Exception ex) when (ex is TimeoutException or IOException or OperationCanceledException or InvalidOperationException)
                {
                    lastFailure = ex;
                }
            }

            if (!_serviceOnline)
            {
                var detail = lastFailure is null ? string.Empty : $"{Environment.NewLine}{lastFailure.Message}";
                throw new InvalidOperationException(
                    $"The service installer completed, but the control channel never became ready.{detail}{Environment.NewLine}{Environment.NewLine}Diagnostic log: {AppPaths.ServiceLogPath}");
            }
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            StatusText.Text = "Service repair was cancelled.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Service Repair Failed", MessageBoxButton.OK, MessageBoxImage.Error);
            StatusText.Text = ex.Message;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task RefreshAsync(bool attemptPortableStart)
    {
        if (_busy)
        {
            return;
        }

        SetBusy(true, "Connecting to the local background manager…");
        try
        {
            await LoadServiceDataAsync();
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or OperationCanceledException or InvalidOperationException)
        {
            Exception failure = ex;
            if (attemptPortableStart && !_portableStartAttempted)
            {
                _portableStartAttempted = true;
                var started = await TryStartPortableServiceAsync();
                if (started)
                {
                    try
                    {
                        await LoadServiceDataAsync();
                        return;
                    }
                    catch (Exception retryEx) when (retryEx is TimeoutException or IOException or OperationCanceledException or InvalidOperationException)
                    {
                        failure = retryEx;
                    }
                }
            }

            _serviceOnline = false;
            SetServiceStatus(false);
            _profiles = Array.Empty<GameProfile>();
            _lastServers = Array.Empty<ServerOverview>();
            RenderAllData();
            StatusText.Text = $"Service unavailable: {failure.Message}";
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task LoadServiceDataAsync()
    {
        var ping = await _client.SendAsync(IpcRequest.Create(IpcCommands.Ping));
        if (!ping.Success)
        {
            throw new InvalidOperationException(ping.Message);
        }

        _profiles = await _client.SendForPayloadAsync<List<GameProfile>>(
            IpcRequest.Create(IpcCommands.GetProfiles),
            timeoutMilliseconds: 10000);
        _lastServers = await _client.SendForPayloadAsync<List<ServerOverview>>(
            IpcRequest.Create(IpcCommands.ListServers),
            timeoutMilliseconds: 10000);

        _serviceOnline = true;
        SetServiceStatus(true);
        RenderAllData();
        StatusText.Text = $"Last refreshed {DateTime.Now:h:mm:ss tt}";
        _ = ResumeCatalogRefreshMonitoringAsync();
    }

    private async Task<bool> TryStartPortableServiceAsync()
    {
        var serviceExecutable = FindPackageFile(Path.Combine("Service", "ForrestSteamManager.Service.exe"));
        if (serviceExecutable is null)
        {
            return false;
        }

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = serviceExecutable,
                WorkingDirectory = Path.GetDirectoryName(serviceExecutable)!,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            _portableServiceProcess = Process.Start(startInfo);
            if (_portableServiceProcess is null)
            {
                return false;
            }

            for (var attempt = 0; attempt < 20; attempt++)
            {
                await Task.Delay(350);
                try
                {
                    var response = await _client.SendAsync(IpcRequest.Create(IpcCommands.Ping), 750);
                    if (response.Success)
                    {
                        StatusText.Text = "Started the local background manager in portable mode.";
                        return true;
                    }
                }
                catch
                {
                    // Give the process more time to initialize.
                }
            }
        }
        catch
        {
            // The permanent repair button remains available.
        }

        return false;
    }

    private void RenderAllData()
    {
        RenderServers(_lastServers);
        RenderSteamCmdPage();
        RenderBackupPage();
        RenderSchedulesPage();
        RenderProfilesPage();
        RenderSettingsPage();
    }

    private void RenderServers(IReadOnlyList<ServerOverview> servers)
    {
        DashboardServersPanel.Children.Clear();
        ServersPagePanel.Children.Clear();

        TotalServersText.Text = servers.Count.ToString();
        RunningServersText.Text = servers.Count(server => server.State == ServerState.Running).ToString();
        StoppedServersText.Text = servers.Count(server => server.State == ServerState.Stopped).ToString();
        ProfileCountText.Text = _profiles.Count.ToString();

        EmptyState.Visibility = servers.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        DashboardServersPanel.Visibility = servers.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        if (servers.Count == 0)
        {
            ServersPagePanel.Children.Add(CreateInformationCard(
                "No managed servers yet",
                "Use Scan This Computer to find stopped or manually installed servers, register a specific installation, or install a new SteamCMD package."));
            return;
        }

        foreach (var server in servers)
        {
            DashboardServersPanel.Children.Add(CreateServerCard(server));
            ServersPagePanel.Children.Add(CreateServerCard(server));
        }
    }

    private void RenderSteamCmdPage()
    {
        SteamCmdStatusText.Text =
            $"Server-install engine: {AppPaths.SteamCmdExecutablePath}{Environment.NewLine}" +
            $"Install engine status: {(File.Exists(AppPaths.SteamCmdExecutablePath) ? "Installed" : "Will download automatically when needed")}{Environment.NewLine}" +
            $"Background catalog engine: {AppPaths.SteamCatalogSteamCmdExecutablePath}{Environment.NewLine}" +
            $"Catalog engine status: {(File.Exists(AppPaths.SteamCatalogSteamCmdExecutablePath) ? "Installed" : "Will download automatically when refreshed")}{Environment.NewLine}" +
            $"Available package profiles: {_profiles.Count}";
        SteamCmdProfilesList.ItemsSource = _profiles.Select(profile =>
            $"{profile.Name}  •  App ID {(profile.SteamAppId > 0 ? profile.SteamAppId : "Custom")}").ToArray();
    }

    private void RenderBackupPage()
    {
        var items = new List<string>();
        foreach (var server in _lastServers.Select(item => item.Instance))
        {
            items.Add($"{server.DisplayName} — {server.ConfigurationFiles.Count} configuration file(s), {server.SaveDirectories.Count} save folder(s)");
            items.AddRange(server.SaveDirectories.Select(path => $"    SAVE: {path}"));
            items.AddRange(server.ConfigurationFiles.Take(20).Select(path => $"    CFG:  {path}"));
        }
        BackupLocationsList.ItemsSource = items.Count > 0
            ? items
            : new[] { "No save or configuration locations are registered yet. Run server discovery or add a server first." };
    }

    private void RenderSchedulesPage()
    {
        SchedulesList.ItemsSource = _lastServers.Count > 0
            ? _lastServers.Select(item =>
                $"{item.Instance.DisplayName} — Start with manager: {(item.Instance.AutoStart ? "Yes" : "No")}; Restart after crash: {(item.Instance.RestartOnCrash ? "Yes" : "No")}").ToArray()
            : new[] { "No servers are registered." };
    }

    private void RenderProfilesPage()
    {
        ProfilesDataGrid.ItemsSource = _profiles.Select(profile => new ProfileRow
        {
            Name = profile.Name,
            SteamAppId = profile.SteamAppId > 0 ? profile.SteamAppId.ToString() : "Custom",
            Category = profile.Category,
            WindowsExecutable = profile.Executables.TryGetValue("windows", out var executable) ? executable : string.Empty,
            ConfigurationCount = profile.ConfigurationFiles.Count,
            CatalogSource = profile.CatalogSource
        }).ToArray();
    }

    private void RenderSettingsPage()
    {
        SettingsServiceStatusText.Text = _serviceOnline
            ? $"The background manager is connected. Data and logs are stored under {AppPaths.ProgramDataRoot}."
            : $"The background manager is offline. Use Repair / Install Service. Startup details are written to {AppPaths.ServiceLogPath}.";
        ApplicationVersionText.Text = $"Installed version: {Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "unknown"}";
    }

    private UIElement CreateServerCard(ServerOverview overview)
    {
        var profile = _profiles.FirstOrDefault(item =>
            string.Equals(item.Id, overview.Instance.GameProfileId, StringComparison.OrdinalIgnoreCase));

        var card = new Border
        {
            Background = Brushes.White,
            BorderBrush = BrushFrom("#D9DEE3"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(19),
            Margin = new Thickness(0, 0, 0, 12)
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = new Border
        {
            Width = 44,
            Height = 44,
            CornerRadius = new CornerRadius(9),
            Background = BrushFrom("#E7F1EE"),
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock
            {
                Text = GetInitials(profile?.Name ?? overview.Instance.GameProfileId),
                Foreground = BrushFrom("#2B7A66"),
                FontWeight = FontWeights.Bold,
                FontSize = 14,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        grid.Children.Add(icon);

        var details = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(details, 1);
        details.Children.Add(new TextBlock
        {
            Text = overview.Instance.DisplayName,
            Foreground = BrushFrom("#17212B"),
            FontSize = 17,
            FontWeight = FontWeights.SemiBold
        });
        details.Children.Add(new TextBlock
        {
            Text = profile?.Name ?? overview.Instance.GameProfileId,
            Foreground = BrushFrom("#66727D"),
            FontSize = 12,
            Margin = new Thickness(0, 3, 0, 0)
        });
        details.Children.Add(new TextBlock
        {
            Text = BuildDetailLine(overview),
            Foreground = BrushFrom("#66727D"),
            FontSize = 12,
            Margin = new Thickness(0, 8, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        grid.Children.Add(details);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(actions, 2);
        actions.Children.Add(new Border
        {
            Background = GetStatusBackground(overview.State),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(0, 0, 12, 0),
            Child = new TextBlock
            {
                Text = overview.State.ToString().ToUpperInvariant(),
                Foreground = GetStatusForeground(overview.State),
                FontSize = 10,
                FontWeight = FontWeights.Bold
            }
        });

        var isRunning = overview.State is ServerState.Running or ServerState.Starting or ServerState.Stopping;
        var hasStartupFile = !string.IsNullOrWhiteSpace(overview.Instance.ExecutablePath);
        var primary = new Button
        {
            Content = isRunning ? "Stop" : hasStartupFile ? "Start" : "Review Paths",
            Tag = hasStartupFile ? overview.Instance.Id : overview.Instance,
            Style = (Style)FindResource(isRunning ? "SecondaryButtonStyle" : "PrimaryButtonStyle"),
            Margin = new Thickness(0, 0, 8, 0)
        };
        if (isRunning)
        {
            primary.Click += StopServer_Click;
        }
        else if (hasStartupFile)
        {
            primary.Click += StartServer_Click;
        }
        else
        {
            primary.Click += EditServer_Click;
        }
        actions.Children.Add(primary);

        var edit = new Button
        {
            Content = "Edit",
            Tag = overview.Instance,
            IsEnabled = !isRunning,
            Style = (Style)FindResource("SecondaryButtonStyle"),
            Margin = new Thickness(0, 0, 8, 0)
        };
        edit.Click += EditServer_Click;
        actions.Children.Add(edit);

        var openFolder = new Button
        {
            Content = "Folder",
            Tag = overview.Instance.InstallDirectory,
            Style = (Style)FindResource("SecondaryButtonStyle"),
            Margin = new Thickness(0, 0, 8, 0)
        };
        openFolder.Click += OpenServerFolder_Click;
        actions.Children.Add(openFolder);

        var remove = new Button
        {
            Content = "Remove",
            Tag = overview.Instance.Id,
            IsEnabled = !isRunning,
            Style = (Style)FindResource("DangerButtonStyle")
        };
        remove.Click += RemoveServer_Click;
        actions.Children.Add(remove);

        grid.Children.Add(actions);
        card.Child = grid;
        return card;
    }

    private static UIElement CreateInformationCard(string heading, string body)
    {
        return new Border
        {
            Background = Brushes.White,
            BorderBrush = BrushFrom("#D9DEE3"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(24),
            Child = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = heading, FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = BrushFrom("#17212B") },
                    new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap, Foreground = BrushFrom("#66727D"), Margin = new Thickness(0, 8, 0, 0) }
                }
            }
        };
    }

    private async void StartServer_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Guid id })
        {
            await RunCommandAsync(IpcRequest.Create(IpcCommands.StartServer, new ServerIdRequest { Id = id }), "Starting server…");
        }
    }

    private async void StopServer_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Guid id })
        {
            await RunCommandAsync(IpcRequest.Create(IpcCommands.StopServer, new ServerIdRequest { Id = id }), "Stopping server…", 16000);
        }
    }

    private async void EditServer_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ServerInstance server } || _busy)
        {
            return;
        }

        var dialog = new AddServerWindow(_profiles, server) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.CreatedServer is null)
        {
            return;
        }

        await RunCommandAsync(IpcRequest.Create(IpcCommands.AddOrUpdateServer, dialog.CreatedServer), "Inspecting and saving server changes…");
    }

    private void OpenServerFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path })
        {
            OpenPath(path);
        }
    }

    private async void RemoveServer_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Guid id })
        {
            return;
        }

        var answer = MessageBox.Show(
            this,
            "Remove this server registration? The game server files will not be deleted.",
            "Remove Server",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (answer == MessageBoxResult.Yes)
        {
            await RunCommandAsync(IpcRequest.Create(IpcCommands.DeleteServer, new ServerIdRequest { Id = id }), "Removing server registration…");
        }
    }

    private async Task RunCommandAsync(IpcRequest request, string busyMessage, int timeoutMilliseconds = 15000)
    {
        if (_busy)
        {
            return;
        }

        SetBusy(true, busyMessage);
        try
        {
            var response = await _client.SendAsync(request, timeoutMilliseconds);
            if (!response.Success)
            {
                throw new InvalidOperationException(response.Message);
            }
            StatusText.Text = response.Message;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Operation Failed", MessageBoxButton.OK, MessageBoxImage.Error);
            StatusText.Text = ex.Message;
        }
        finally
        {
            SetBusy(false);
            await RefreshAsync(attemptPortableStart: false);
        }
    }

    private void ShowPage(string page)
    {
        _currentPage = page;
        var pages = new Dictionary<string, FrameworkElement>(StringComparer.OrdinalIgnoreCase)
        {
            ["dashboard"] = DashboardPage,
            ["servers"] = ServersPage,
            ["steamcmd"] = SteamCmdPage,
            ["backups"] = BackupsPage,
            ["schedules"] = SchedulesPage,
            ["profiles"] = ProfilesPage,
            ["updates"] = UpdatesPage,
            ["settings"] = SettingsPage
        };

        foreach (var item in pages)
        {
            item.Value.Visibility = string.Equals(item.Key, page, StringComparison.OrdinalIgnoreCase)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        var headings = page switch
        {
            "servers" => ("Servers", "Detected, imported, and installed dedicated-server instances."),
            "steamcmd" => ("SteamCMD", "Manage the SteamCMD engine and available dedicated-server packages."),
            "backups" => ("Backups", "Review automatically detected configuration, world, and save locations."),
            "schedules" => ("Schedules", "Control startup, crash recovery, updates, and future timed actions."),
            "profiles" => ("Game Profiles", "Definitions that tell the manager how each dedicated server is installed and configured."),
            "updates" => ("Application Updates", "Update the standalone desktop app, service, and game profiles safely."),
            "settings" => ("Settings", "Repair the local service and control automatic server discovery."),
            _ => ("Server Dashboard", "Install, detect, control, and monitor dedicated game servers from one native application.")
        };
        PageTitleText.Text = headings.Item1;
        PageSubtitleText.Text = headings.Item2;

        var navButtons = new[]
        {
            DashboardNavButton, ServersNavButton, SteamCmdNavButton, BackupsNavButton,
            SchedulesNavButton, ProfilesNavButton, UpdatesNavButton, SettingsNavButton
        };
        foreach (var button in navButtons)
        {
            var active = string.Equals(button.Tag as string, page, StringComparison.OrdinalIgnoreCase);
            button.Background = active ? BrushFrom("#263541") : Brushes.Transparent;
            button.Foreground = active ? Brushes.White : BrushFrom("#C9D0D6");
            button.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }

    private void SetInstallButtonsBusy(bool busy)
    {
        InstallNavButton.IsEnabled = !busy;
        InstallHeaderButton.IsEnabled = !busy;
        InstallFirstServerButton.IsEnabled = !busy;

        InstallNavButton.Content = busy ? "⏳  Opening installer…" : "＋  Install New Server";
        InstallHeaderButton.Content = busy ? "⏳ Opening installer…" : "＋ Install New Server";
        InstallFirstServerButton.Content = busy ? "Opening installer…" : "Install First Server";
    }

    private void SetBusy(bool busy, string? message = null)
    {
        _busy = busy;
        if (!string.IsNullOrWhiteSpace(message))
        {
            StatusText.Text = message;
        }
    }

    private void SetServiceStatus(bool online)
    {
        ServiceStatusText.Text = online ? "Service online" : "Service offline";
        ServiceStatusDot.Fill = BrushFrom(online ? "#2B7A66" : "#B04A4A");
        ServiceStatusBorder.Background = BrushFrom(online ? "#E7F1EE" : "#F6E8E8");
        ServiceStatusText.Foreground = BrushFrom(online ? "#246653" : "#8C3636");
        RepairServiceHeaderButton.Visibility = online ? Visibility.Collapsed : Visibility.Visible;
        RepairServiceSidebarButton.Visibility = online ? Visibility.Collapsed : Visibility.Visible;
        LocalManagementText.Text = online
            ? "Background manager connected"
            : "Background manager needs repair";
        SettingsServiceStatusText.Text = online
            ? "The background management service is connected."
            : "The background management service is offline.";
    }

    private static string BuildDetailLine(ServerOverview overview)
    {
        var pid = overview.ProcessId.HasValue ? $"PID {overview.ProcessId.Value}  •  " : string.Empty;
        var port = overview.Instance.Ports.TryGetValue("game", out var gamePort) ? $"Port {gamePort}  •  " : string.Empty;
        var paths = $"{overview.Instance.ConfigurationFiles.Count} cfg  •  {overview.Instance.MapDirectories.Count} map folders  •  {overview.Instance.SaveDirectories.Count} save folders";
        return $"{pid}{port}{paths}  •  {overview.Detail ?? overview.Instance.InstallDirectory}";
    }

    private static string GetInitials(string value)
    {
        var words = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Concat(words.Take(2).Select(word => char.ToUpperInvariant(word[0])));
    }

    private static Brush GetStatusBackground(ServerState state) => state switch
    {
        ServerState.Running => BrushFrom("#E1F2EA"),
        ServerState.Starting or ServerState.Updating or ServerState.Installing => BrushFrom("#FFF2D8"),
        ServerState.Crashed or ServerState.Error => BrushFrom("#F7E1E1"),
        _ => BrushFrom("#E8ECEF")
    };

    private static Brush GetStatusForeground(ServerState state) => state switch
    {
        ServerState.Running => BrushFrom("#20644F"),
        ServerState.Starting or ServerState.Updating or ServerState.Installing => BrushFrom("#805E1C"),
        ServerState.Crashed or ServerState.Error => BrushFrom("#8C3636"),
        _ => BrushFrom("#4F5A64")
    };

    private static SolidColorBrush BrushFrom(string hex)
    {
        return (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
    }

    private static void OpenPath(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            MessageBox.Show($"The path does not exist:{Environment.NewLine}{path}", "Path Not Found", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = path,
            UseShellExecute = true
        });
    }

    private static string? FindPackageFile(string relativePath)
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        for (var level = 0; level < 8 && current is not null; level++, current = current.Parent)
        {
            var candidate = Path.Combine(current.FullName, relativePath);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static string ReadServiceLogTail(int lineCount)
    {
        try
        {
            if (!File.Exists(AppPaths.ServiceLogPath))
            {
                return $"No service log was created at {AppPaths.ServiceLogPath}.";
            }

            var lines = File.ReadLines(AppPaths.ServiceLogPath).TakeLast(lineCount);
            return $"Service log ({AppPaths.ServiceLogPath}):{Environment.NewLine}"
                + string.Join(Environment.NewLine, lines);
        }
        catch (Exception ex)
        {
            return $"The service log could not be read: {ex.Message}";
        }
    }

    private sealed class ProfileRow
    {
        public string Name { get; init; } = string.Empty;
        public string SteamAppId { get; init; } = string.Empty;
        public string Category { get; init; } = string.Empty;
        public string WindowsExecutable { get; init; } = string.Empty;
        public int ConfigurationCount { get; init; }
        public string CatalogSource { get; init; } = string.Empty;
    }
}
