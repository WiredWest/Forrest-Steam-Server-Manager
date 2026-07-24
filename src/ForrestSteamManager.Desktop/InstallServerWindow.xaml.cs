using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using ForrestSteamManager.Core;
using ForrestSteamManager.Core.Models;
using ForrestSteamManager.Desktop.Services;
using ForrestSteamManager.Ipc;
using ForrestSteamManager.Profiles.Models;
using Microsoft.Win32;

namespace ForrestSteamManager.Desktop;

public partial class InstallServerWindow : Window
{
    private readonly ManagerPipeClient _client;
    private readonly IReadOnlyList<ServerInstance> _existingServers;
    private readonly ObservableCollection<GameProfile> _visibleProfiles = [];
    private IReadOnlyList<GameProfile> _allProfiles;
    private GameProfile? _selectedProfile;
    private int _step = 1;
    private bool _busy;
    private bool _allowClose;
    private Guid? _installJobId;
    private bool _installationFinished;
    private Task? _catalogMonitorTask;
    private Guid? _catalogJobId;
    private long _lastCatalogRevision = -1;

    public InstallServerWindow(
        IReadOnlyList<GameProfile> profiles,
        IReadOnlyList<ServerInstance> existingServers,
        ManagerPipeClient client)
    {
        InitializeComponent();
        _client = client;
        _existingServers = existingServers;
        _allProfiles = profiles;
        PackageListBox.ItemsSource = _visibleProfiles;
        RebuildCategoryList();
        ApplyPackageFilter();

        var preferred = _allProfiles.FirstOrDefault(profile => profile.Featured)
            ?? _allProfiles.FirstOrDefault(profile => profile.Id != "generic-steamcmd")
            ?? _allProfiles.FirstOrDefault();
        if (preferred is not null)
        {
            PackageListBox.SelectedItem = preferred;
            PackageListBox.ScrollIntoView(preferred);
        }

        Loaded += async (_, _) => await ResumeCatalogRefreshAsync();
    }

    public bool ServerInstalled { get; private set; }

    private void PackageSearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        ApplyPackageFilterWhenReady();
    }

    private void CategoryComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ApplyPackageFilterWhenReady();
    }

    private void ApplyPackageFilterWhenReady()
    {
        if (PackageSearchTextBox is null || CategoryComboBox is null || PackageListBox is null)
        {
            return;
        }

        ApplyPackageFilter();
    }

    private void ApplyPackageFilter()
    {
        var search = PackageSearchTextBox.Text.Trim();
        var category = CategoryComboBox.SelectedItem as string ?? "All Packages";
        var selectedId = (PackageListBox.SelectedItem as GameProfile)?.Id;

        var matches = _allProfiles.Where(profile =>
        {
            if (!profile.SupportsWindows)
            {
                return false;
            }

            if (!string.Equals(category, "All Packages", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(profile.Category, category, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(search))
            {
                return true;
            }

            return profile.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                || profile.Description.Contains(search, StringComparison.OrdinalIgnoreCase)
                || profile.Category.Contains(search, StringComparison.OrdinalIgnoreCase)
                || profile.Publisher.Contains(search, StringComparison.OrdinalIgnoreCase)
                || profile.SteamAppId.ToString().Contains(search, StringComparison.OrdinalIgnoreCase);
        });

        _visibleProfiles.Clear();
        foreach (var profile in matches)
        {
            _visibleProfiles.Add(profile);
        }

        PackageCountText.Text = $"{_visibleProfiles.Count} packages shown";
        if (!string.IsNullOrWhiteSpace(selectedId))
        {
            PackageListBox.SelectedItem = _visibleProfiles.FirstOrDefault(profile => profile.Id == selectedId);
        }
        if (PackageListBox.SelectedItem is null && _visibleProfiles.Count > 0)
        {
            PackageListBox.SelectedIndex = 0;
        }
    }

    private void RebuildCategoryList()
    {
        var previous = CategoryComboBox.SelectedItem as string ?? "All Packages";
        var categories = _allProfiles
            .Where(profile => profile.SupportsWindows)
            .Select(profile => profile.Category)
            .Where(category => !string.IsNullOrWhiteSpace(category))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(category => category, StringComparer.OrdinalIgnoreCase)
            .ToList();
        categories.Insert(0, "All Packages");

        CategoryComboBox.ItemsSource = categories;
        CategoryComboBox.SelectedItem = categories.Contains(previous, StringComparer.OrdinalIgnoreCase)
            ? categories.First(category => string.Equals(category, previous, StringComparison.OrdinalIgnoreCase))
            : "All Packages";
    }

    private void PackageListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selectedProfile = PackageListBox.SelectedItem as GameProfile;
        if (_selectedProfile is null)
        {
            SelectedPackageNameText.Text = "Select a package";
            SelectedPackageMetaText.Text = string.Empty;
            SelectedPackageDescriptionText.Text = string.Empty;
            SelectedPackageNotesText.Text = string.Empty;
            return;
        }

        SelectedPackageNameText.Text = _selectedProfile.Name;
        SelectedPackageMetaText.Text = $"Steam App ID {_selectedProfile.SteamAppId}  •  {_selectedProfile.Category}  •  {(_selectedProfile.Curated ? "Configured profile" : "Catalog candidate")}";
        SelectedPackageDescriptionText.Text = _selectedProfile.Description;
        SelectedPackageNotesText.Text = string.IsNullOrWhiteSpace(_selectedProfile.InstallNotes)
            ? "The manager will install this package with SteamCMD and scan for its server executable."
            : _selectedProfile.InstallNotes;

        // Prepare a complete working set of defaults as soon as the package is selected.
        // The user can normally accept these values and start installation immediately.
        PopulateOptions(_selectedProfile);
    }

    private async void RefreshCatalogButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var snapshot = await _client.SendForPayloadAsync<SteamCatalogRefreshSnapshot>(
                IpcRequest.Create(IpcCommands.StartSteamCatalogRefresh),
                timeoutMilliseconds: 15_000);
            UpdateCatalogRefreshUi(snapshot);
            ValidationText.Foreground = System.Windows.Media.Brushes.DarkGoldenrod;
            ValidationText.Text = "Sorry for the wait—Steam catalog discovery is now running in the background. You can select and install any package already shown while more entries are populated.";
            BeginCatalogMonitoring(snapshot.JobId);
        }
        catch (Exception ex)
        {
            ValidationText.Foreground = System.Windows.Media.Brushes.Firebrick;
            ValidationText.Text = $"Catalog refresh failed to start: {ex.Message}";
        }
    }

    private async Task ResumeCatalogRefreshAsync()
    {
        try
        {
            var snapshot = await _client.SendForPayloadAsync<SteamCatalogRefreshSnapshot>(
                IpcRequest.Create(IpcCommands.GetSteamCatalogRefresh, new SteamCatalogRefreshJobIdRequest()),
                timeoutMilliseconds: 5_000);
            UpdateCatalogRefreshUi(snapshot);
            if (snapshot.IsRunning)
            {
                BeginCatalogMonitoring(snapshot.JobId);
            }
        }
        catch
        {
            // The current populated list remains usable even when status cannot be read.
        }
    }

    private void BeginCatalogMonitoring(Guid jobId)
    {
        if (_catalogMonitorTask is { IsCompleted: false } && _catalogJobId == jobId)
        {
            return;
        }

        _catalogJobId = jobId;
        _catalogMonitorTask = MonitorCatalogRefreshAsync(jobId);
    }

    private async Task MonitorCatalogRefreshAsync(Guid jobId)
    {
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
                    await ReloadProfilesAsync();
                }

                if (snapshot.IsComplete)
                {
                    if (IsVisible)
                    {
                        var title = snapshot.State == "completed"
                            ? "Steam Catalog Refresh Finished"
                            : "Steam Catalog Refresh Stopped";
                        MessageBox.Show(
                            this,
                            snapshot.Message,
                            title,
                            MessageBoxButton.OK,
                            snapshot.State == "completed" ? MessageBoxImage.Information : MessageBoxImage.Warning);
                    }
                    break;
                }

                await Task.Delay(1_500);
            }
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or OperationCanceledException or InvalidOperationException)
        {
            if (IsVisible)
            {
                CatalogRefreshStatusText.Text = $"The refresh is still running, but its current status could not be read: {ex.Message}";
            }
        }
        finally
        {
            if (_catalogJobId == jobId)
            {
                _catalogJobId = null;
            }
        }
    }

    private async Task ReloadProfilesAsync()
    {
        var selectedAppId = _selectedProfile?.SteamAppId;
        _allProfiles = await _client.SendForPayloadAsync<List<GameProfile>>(
            IpcRequest.Create(IpcCommands.GetProfiles),
            timeoutMilliseconds: 10_000);
        RebuildCategoryList();
        ApplyPackageFilter();

        if (selectedAppId.HasValue)
        {
            var refreshedSelection = _visibleProfiles.FirstOrDefault(profile => profile.SteamAppId == selectedAppId.Value);
            if (refreshedSelection is not null)
            {
                PackageListBox.SelectedItem = refreshedSelection;
                PackageListBox.ScrollIntoView(refreshedSelection);
            }
        }
    }

    private void UpdateCatalogRefreshUi(SteamCatalogRefreshSnapshot snapshot)
    {
        if (snapshot.State == "idle")
        {
            CatalogRefreshPanel.Visibility = Visibility.Collapsed;
            RefreshCatalogButton.IsEnabled = !_busy;
            RefreshCatalogButton.Content = "Refresh Steam Catalog in Background";
            return;
        }

        CatalogRefreshPanel.Visibility = Visibility.Visible;
        CatalogRefreshPhaseText.Text = snapshot.Phase;
        var elapsed = snapshot.StartedUtc == default
            ? TimeSpan.Zero
            : DateTimeOffset.UtcNow - snapshot.StartedUtc;
        var elapsedText = elapsed.TotalMinutes >= 1
            ? $"{(int)elapsed.TotalMinutes}m {elapsed.Seconds}s"
            : $"{Math.Max(0, elapsed.Seconds)}s";
        CatalogRefreshStatusText.Text = snapshot.IsRunning
            ? $"{snapshot.Message} Elapsed: {elapsedText}."
            : snapshot.Message;
        CatalogRefreshProgressBar.IsIndeterminate = snapshot.IsRunning && snapshot.TotalAppIds == 0;
        CatalogRefreshProgressBar.Value = Math.Clamp(snapshot.Percent, 0, 100);
        CatalogRefreshPercentText.Text = snapshot.IsRunning
            ? $"{snapshot.Percent:0}%"
            : snapshot.State == "completed" ? "Complete" : "Stopped";
        RefreshCatalogButton.IsEnabled = !snapshot.IsRunning && !_busy;
        RefreshCatalogButton.Content = snapshot.IsRunning
            ? "Refreshing in Background…"
            : "Refresh Steam Catalog in Background";
    }

    private void CustomAppIdButton_Click(object sender, RoutedEventArgs e)
    {
        var generic = _allProfiles.FirstOrDefault(profile => profile.Id == "generic-steamcmd");
        if (generic is null)
        {
            ValidationText.Text = "The Generic SteamCMD profile is not available.";
            return;
        }

        CategoryComboBox.SelectedItem = "All Packages";
        PackageSearchTextBox.Text = string.Empty;
        PackageListBox.SelectedItem = generic;
        PackageListBox.ScrollIntoView(generic);
        PopulateOptions(generic);
        MoveToStep(2);
        AppIdTextBox.Focus();
        AppIdTextBox.SelectAll();
    }

    private void NextButton_Click(object sender, RoutedEventArgs e)
    {
        if (_installationFinished)
        {
            _allowClose = true;
            DialogResult = ServerInstalled;
            return;
        }

        if (_busy)
        {
            return;
        }

        ValidationText.Foreground = System.Windows.Media.Brushes.Firebrick;
        ValidationText.Text = string.Empty;

        if (_step == 1)
        {
            if (_selectedProfile is null)
            {
                ValidationText.Text = "Select the game server package to install.";
                return;
            }

            PopulateOptions(_selectedProfile);
            MoveToStep(2);
            return;
        }

        if (_step == 2)
        {
            if (!ValidateOptions())
            {
                return;
            }

            PopulateReview();
            MoveToStep(3);
            return;
        }

        _ = InstallAsync();
    }

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _step <= 1)
        {
            return;
        }

        MoveToStep(_step - 1);
    }

    private void MoveToStep(int step)
    {
        _step = Math.Clamp(step, 1, 3);
        PackagePage.Visibility = _step == 1 ? Visibility.Visible : Visibility.Collapsed;
        OptionsPage.Visibility = _step == 2 ? Visibility.Visible : Visibility.Collapsed;
        ReviewPage.Visibility = _step == 3 ? Visibility.Visible : Visibility.Collapsed;
        BackButton.Visibility = _step > 1 ? Visibility.Visible : Visibility.Collapsed;
        NextButton.Content = _step switch
        {
            1 => "Next: Installation Options",
            2 => "Next: Review",
            _ => "Install Server Package"
        };

        HeaderDescriptionText.Text = _step switch
        {
            1 => "First choose the server package you want SteamCMD to install.",
            2 => "Choose where and how the selected server package should be installed.",
            _ => "Review the settings, then let the manager download and register the server."
        };

        SetStepAppearance(Step1Border, Step1Text, _step >= 1, _step == 1);
        SetStepAppearance(Step2Border, Step2Text, _step >= 2, _step == 2);
        SetStepAppearance(Step3Border, Step3Text, _step >= 3, _step == 3);
        ValidationText.Text = string.Empty;
    }

    private static void SetStepAppearance(Border border, TextBlock text, bool completed, bool active)
    {
        if (active)
        {
            border.Background = BrushFrom("#E7F1EE");
            text.Foreground = BrushFrom("#246653");
        }
        else if (completed)
        {
            border.Background = BrushFrom("#EDF4F2");
            text.Foreground = BrushFrom("#39715F");
        }
        else
        {
            border.Background = BrushFrom("#E8ECEF");
            text.Foreground = BrushFrom("#66727D");
        }
    }

    private void PopulateOptions(GameProfile profile)
    {
        OptionsPackageNameText.Text = profile.Name;
        OptionsPackageInfoText.Text = $"Steam App ID {profile.SteamAppId}. {profile.InstallNotes}";
        ServerNameTextBox.Text = FindAvailableServerName(
            profile.Name.Replace(" Dedicated Server", string.Empty, StringComparison.OrdinalIgnoreCase));
        AppIdTextBox.Text = profile.SteamAppId > 0 ? profile.SteamAppId.ToString() : string.Empty;

        var isCustomAppId = string.Equals(profile.Id, "generic-steamcmd", StringComparison.OrdinalIgnoreCase);
        AppIdTextBox.IsReadOnly = !isCustomAppId;
        AppIdHelpText.Text = isCustomAppId
            ? "Enter the Steam App ID for the server package."
            : $"Automatically selected from the {profile.Name} package profile.";

        var folderName = string.IsNullOrWhiteSpace(profile.InstallFolderName)
            ? SanitizeFolderName(profile.Name)
            : profile.InstallFolderName;
        InstallDirectoryTextBox.Text = FindAvailableInstallDirectory(
            Path.Combine(GetDefaultServerRoot(), folderName));

        ExecutableTextBox.Text = profile.Executables.TryGetValue("windows", out var executable)
            ? executable
            : string.Empty;
        LaunchArgumentsTextBox.Text = string.Join(" ", profile.LaunchArguments);

        var defaultGamePort = profile.Ports.FirstOrDefault(port => port.Key == "game")?.DefaultValue ?? 27015;
        var defaultQueryPort = profile.Ports.FirstOrDefault(port => port.Key == "query")?.DefaultValue ?? 27016;
        GamePortTextBox.Text = defaultGamePort.ToString();
        QueryPortTextBox.Text = defaultQueryPort.ToString();

        var additionalPorts = profile.Ports
            .Where(port => !string.Equals(port.Key, "game", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(port.Key, "query", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        AdditionalPortsText.Text = additionalPorts.Length == 0
            ? "Game-specific launch arguments and paths are filled automatically when known."
            : "Additional defaults: " + string.Join(", ", additionalPorts.Select(port =>
                $"{port.Name} {port.DefaultValue}/{port.Protocol.ToUpperInvariant()}"));

        var defaultPortValues = profile.Ports
            .Select(port => port.DefaultValue)
            .Where(value => value > 0)
            .ToHashSet();
        var matchingServers = _existingServers
            .Where(server => server.Ports.Values.Any(defaultPortValues.Contains))
            .Select(server => server.DisplayName)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(4)
            .ToArray();
        PortReuseInfoText.Text = matchingServers.Length == 0
            ? "Default ports are filled automatically. Multiple installed servers may reuse the same ports, but servers sharing an IP address and port cannot run at the same time."
            : $"These defaults are also registered for {string.Join(", ", matchingServers)}. Reuse is allowed; assign different ports only when those servers must run at the same time.";

        BranchComboBox.ItemsSource = profile.SuggestedBranches.Count > 0
            ? profile.SuggestedBranches
            : new List<string> { "public" };
        BranchComboBox.Text = profile.SuggestedBranches.FirstOrDefault() ?? "public";

        LoginModeComboBox.SelectedIndex = string.Equals(profile.LoginMode, "anonymous", StringComparison.OrdinalIgnoreCase)
            ? 0
            : 1;

        ValidateFilesCheckBox.IsChecked = true;
        StartAfterInstallCheckBox.IsChecked = profile.Curated
            && !string.IsNullOrWhiteSpace(ExecutableTextBox.Text);
        RestartOnCrashCheckBox.IsChecked = true;
        UpdateLoginModeVisibility();
    }


    private bool ValidateOptions()
    {
        if (_selectedProfile is null)
        {
            ValidationText.Text = "Return to the first step and select a package.";
            return false;
        }
        if (string.IsNullOrWhiteSpace(ServerNameTextBox.Text))
        {
            ValidationText.Text = "Enter a server name.";
            return false;
        }
        if (!int.TryParse(AppIdTextBox.Text, out var appId) || appId <= 0)
        {
            ValidationText.Text = "Enter a valid positive Steam App ID.";
            return false;
        }
        if (string.IsNullOrWhiteSpace(InstallDirectoryTextBox.Text))
        {
            ValidationText.Text = "Choose an installation folder.";
            return false;
        }
        if (!int.TryParse(GamePortTextBox.Text, out var gamePort) || gamePort is < 1 or > 65535)
        {
            ValidationText.Text = "Enter a valid game port from 1 through 65535.";
            return false;
        }
        if (!int.TryParse(QueryPortTextBox.Text, out var queryPort) || queryPort is < 1 or > 65535)
        {
            ValidationText.Text = "Enter a valid query port from 1 through 65535.";
            return false;
        }
        var profileGamePort = _selectedProfile.Ports.FirstOrDefault(port => port.Key == "game")?.DefaultValue;
        var profileQueryPort = _selectedProfile.Ports.FirstOrDefault(port => port.Key == "query")?.DefaultValue;
        if (gamePort == queryPort
            && profileGamePort.HasValue
            && profileQueryPort.HasValue
            && profileGamePort.Value != profileQueryPort.Value)
        {
            ValidationText.Text = "The selected profile expects separate game and query ports.";
            return false;
        }
        if (GetLoginMode() == "account" && string.IsNullOrWhiteSpace(SteamUsernameTextBox.Text))
        {
            ValidationText.Text = "Enter the Steam username required to install this package.";
            return false;
        }

        return true;
    }

    private void PopulateReview()
    {
        var profile = _selectedProfile!;
        var ports = BuildPortDictionary(profile);
        var portLines = string.Join(
            Environment.NewLine,
            ports.Select(port => $"  {port.Key,-12} {port.Value}"));

        ReviewText.Text =
            $"Package:       {profile.Name}{Environment.NewLine}" +
            $"Steam App ID:  {AppIdTextBox.Text.Trim()}{Environment.NewLine}" +
            $"Server name:   {ServerNameTextBox.Text.Trim()}{Environment.NewLine}" +
            $"Install path:  {InstallDirectoryTextBox.Text.Trim()}{Environment.NewLine}" +
            $"Login:         {(GetLoginMode() == "anonymous" ? "Anonymous" : SteamUsernameTextBox.Text.Trim())}{Environment.NewLine}" +
            $"Branch:        {GetBranch()}{Environment.NewLine}" +
            $"Ports:{Environment.NewLine}{portLines}{Environment.NewLine}" +
            $"Executable:    {(string.IsNullOrWhiteSpace(ExecutableTextBox.Text) ? "Auto-detect after install" : ExecutableTextBox.Text.Trim())}{Environment.NewLine}" +
            $"Launch args:   {ResolveLaunchArguments(LaunchArgumentsTextBox.Text, ServerNameTextBox.Text, InstallDirectoryTextBox.Text, int.Parse(GamePortTextBox.Text), int.Parse(QueryPortTextBox.Text))}";
    }


    private async Task InstallAsync()
    {
        if (_selectedProfile is null || !ValidateOptions())
        {
            return;
        }

        var appId = int.Parse(AppIdTextBox.Text);
        var gamePort = int.Parse(GamePortTextBox.Text);
        var queryPort = int.Parse(QueryPortTextBox.Text);

        var server = new ServerInstance
        {
            DisplayName = ServerNameTextBox.Text.Trim(),
            GameProfileId = _selectedProfile.Id,
            SteamAppIdOverride = appId == _selectedProfile.SteamAppId ? null : appId,
            InstallDirectory = InstallDirectoryTextBox.Text.Trim(),
            ExecutablePath = ExecutableTextBox.Text.Trim(),
            LaunchArguments = ResolveLaunchArguments(
                LaunchArgumentsTextBox.Text,
                ServerNameTextBox.Text,
                InstallDirectoryTextBox.Text,
                gamePort,
                queryPort),
            StopCommand = _selectedProfile.StopCommand,
            AutoStart = AutoStartCheckBox.IsChecked == true,
            RestartOnCrash = RestartOnCrashCheckBox.IsChecked == true,
            Ports = BuildPortDictionary(_selectedProfile)
        };

        var request = new ServerInstallRequest
        {
            Server = server,
            Options = new SteamCmdInstallOptions
            {
                LoginMode = GetLoginMode(),
                Username = SteamUsernameTextBox.Text.Trim(),
                Password = SteamPasswordBox.Password,
                Branch = GetBranch(),
                BetaPassword = BetaPasswordBox.Password,
                ValidateFiles = ValidateFilesCheckBox.IsChecked == true,
                StartAfterInstall = StartAfterInstallCheckBox.IsChecked == true
            }
        };

        SetBusy(true, "Starting the background SteamCMD installation job…");
        InstallProgressPanel.Visibility = Visibility.Visible;
        InstallProgressBar.Value = 0;
        InstallPercentText.Text = "Estimated 0%";
        InstallPhaseText.Text = "Preparing installation";
        InstallStatusText.Text = $"Preparing {_selectedProfile.Name}.";
        InstallOutputTextBox.Clear();
        CancelButton.Content = "Close (install continues)";

        try
        {
            var snapshot = await _client.SendForPayloadAsync<ServerInstallJobSnapshot>(
                IpcRequest.Create(IpcCommands.StartServerInstallJob, request),
                timeoutMilliseconds: 30_000);
            _installJobId = snapshot.JobId;
            UpdateInstallProgress(snapshot);

            while (!snapshot.IsComplete)
            {
                await Task.Delay(700);
                snapshot = await _client.SendForPayloadAsync<ServerInstallJobSnapshot>(
                    IpcRequest.Create(
                        IpcCommands.GetServerInstallJob,
                        new ServerInstallJobIdRequest { JobId = snapshot.JobId }),
                    timeoutMilliseconds: 15_000);
                UpdateInstallProgress(snapshot);
            }

            UpdateInstallProgress(snapshot);
            SteamPasswordBox.Password = string.Empty;
            BetaPasswordBox.Password = string.Empty;

            if (!string.Equals(snapshot.State, "completed", StringComparison.OrdinalIgnoreCase)
                || snapshot.Result is null)
            {
                throw new InvalidOperationException(
                    string.IsNullOrWhiteSpace(snapshot.Error)
                        ? snapshot.Message
                        : snapshot.Error);
            }

            ServerInstalled = true;
            _installationFinished = true;
            _allowClose = true;
            ValidationText.Foreground = System.Windows.Media.Brushes.SeaGreen;
            ValidationText.Text = snapshot.Result.ExecutableDetected
                ? $"Installation complete. Log: {snapshot.Result.InstallLogPath}"
                : $"Installation complete. The startup executable needs confirmation. Log: {snapshot.Result.InstallLogPath}";
            NextButton.Content = "Finish";
            NextButton.IsEnabled = true;
            BackButton.IsEnabled = false;
            CancelButton.Content = "Close";
        }
        catch (Exception ex)
        {
            _installationFinished = true;
            _allowClose = true;
            ValidationText.Foreground = System.Windows.Media.Brushes.Firebrick;
            ValidationText.Text = ex.Message;
            InstallPhaseText.Text = "Installation failed";
            InstallStatusText.Text = ex.Message;
            InstallPercentText.Text = "Failed";
            NextButton.Content = "Close";
            NextButton.IsEnabled = true;
            BackButton.IsEnabled = false;
            CancelButton.Content = "Close";
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void UpdateInstallProgress(ServerInstallJobSnapshot snapshot)
    {
        InstallProgressBar.Value = Math.Clamp(snapshot.Percent, 0, 100);
        InstallPercentText.Text = snapshot.IsEstimated && snapshot.Percent < 100
            ? $"Estimated {snapshot.Percent:0}%"
            : $"{snapshot.Percent:0}%";
        InstallPhaseText.Text = string.IsNullOrWhiteSpace(snapshot.Phase)
            ? "Installing"
            : snapshot.Phase;
        InstallStatusText.Text = snapshot.Message;

        var output = string.Join(Environment.NewLine, snapshot.RecentOutput);
        if (!string.Equals(InstallOutputTextBox.Text, output, StringComparison.Ordinal))
        {
            InstallOutputTextBox.Text = output;
            InstallOutputTextBox.ScrollToEnd();
        }
    }

    private Dictionary<string, int> BuildPortDictionary(GameProfile profile)
    {
        var ports = profile.Ports
            .Where(port => !string.IsNullOrWhiteSpace(port.Key))
            .GroupBy(port => port.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => group.First().DefaultValue,
                StringComparer.OrdinalIgnoreCase);

        ports["game"] = int.Parse(GamePortTextBox.Text);
        ports["query"] = int.Parse(QueryPortTextBox.Text);
        return ports;
    }


    private void BrowseInstallDirectoryButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select the folder where SteamCMD should install the server",
            Multiselect = false,
            InitialDirectory = Directory.Exists(InstallDirectoryTextBox.Text)
                ? InstallDirectoryTextBox.Text
                : GetDefaultServerRoot()
        };

        if (dialog.ShowDialog(this) == true)
        {
            InstallDirectoryTextBox.Text = dialog.FolderName;
        }
    }

    private void LoginModeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateLoginModeVisibility();
    }

    private void UpdateLoginModeVisibility()
    {
        if (AccountCredentialsPanel is null)
        {
            return;
        }
        AccountCredentialsPanel.Visibility = GetLoginMode() == "account"
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private string GetLoginMode()
    {
        return LoginModeComboBox.SelectedItem is ComboBoxItem { Tag: string tag }
            ? tag
            : "anonymous";
    }

    private string GetBranch()
    {
        return string.IsNullOrWhiteSpace(BranchComboBox.Text)
            ? "public"
            : BranchComboBox.Text.Trim();
    }

    private void SetBusy(bool busy, string? message = null)
    {
        _busy = busy;
        NextButton.IsEnabled = !busy;
        BackButton.IsEnabled = !busy && !_installationFinished;
        PackageListBox.IsEnabled = !busy;
        RefreshCatalogButton.IsEnabled = !busy && !_catalogJobId.HasValue;
        if (!string.IsNullOrWhiteSpace(message))
        {
            ValidationText.Text = message;
        }
    }


    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!_busy || _allowClose || _installJobId.HasValue)
        {
            return;
        }

        e.Cancel = true;
        MessageBox.Show(
            this,
            "Please wait for the current setup operation to finish. Steam catalog refreshes do not block this window and continue in the background.",
            "Setup Operation in Progress",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy && _installJobId.HasValue)
        {
            _allowClose = true;
            Close();
            return;
        }

        if (_busy)
        {
            return;
        }

        if (_installationFinished)
        {
            _allowClose = true;
            DialogResult = ServerInstalled;
            return;
        }

        DialogResult = false;
    }



    private static string ResolveLaunchArguments(
        string template,
        string serverName,
        string installDirectory,
        int gamePort,
        int queryPort)
    {
        return template
            .Replace(Environment.NewLine, " ")
            .Replace("{serverName}", EscapeArgumentValue(serverName.Trim()), StringComparison.OrdinalIgnoreCase)
            .Replace("{installDirectory}", EscapeArgumentValue(installDirectory.Trim()), StringComparison.OrdinalIgnoreCase)
            .Replace("{gamePort}", gamePort.ToString(), StringComparison.OrdinalIgnoreCase)
            .Replace("{queryPort}", queryPort.ToString(), StringComparison.OrdinalIgnoreCase)
            .Trim();
    }

    private static string EscapeArgumentValue(string value)
    {
        return value.Replace("\"", "'", StringComparison.Ordinal);
    }

    private string FindAvailableServerName(string preferredName)
    {
        var baseName = string.IsNullOrWhiteSpace(preferredName)
            ? "SteamCMD Server"
            : preferredName.Trim();
        var candidate = baseName;
        var suffix = 2;
        while (_existingServers.Any(server =>
                   string.Equals(server.DisplayName, candidate, StringComparison.OrdinalIgnoreCase)))
        {
            candidate = $"{baseName} {suffix++}";
        }

        return candidate;
    }

    private string FindAvailableInstallDirectory(string preferredPath)
    {
        var candidate = preferredPath;
        var suffix = 2;
        while (_existingServers.Any(server =>
                   string.Equals(
                       Path.GetFullPath(server.InstallDirectory).TrimEnd(Path.DirectorySeparatorChar),
                       Path.GetFullPath(candidate).TrimEnd(Path.DirectorySeparatorChar),
                       StringComparison.OrdinalIgnoreCase))
               || Directory.Exists(candidate) && Directory.EnumerateFileSystemEntries(candidate).Any())
        {
            candidate = $"{preferredPath}-{suffix++}";
        }

        return candidate;
    }



    private static string GetDefaultServerRoot()
    {
        var preferred = @"D:\SteamServers";
        if (Directory.Exists(@"D:\"))
        {
            return preferred;
        }
        return @"C:\SteamServers";
    }

    private static string SanitizeFolderName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars().ToHashSet();
        var cleaned = new string(value.Where(character => !invalid.Contains(character)).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? "SteamCMD-Server" : cleaned;
    }

    private static System.Windows.Media.SolidColorBrush BrushFrom(string hex)
    {
        return (System.Windows.Media.SolidColorBrush)new System.Windows.Media.BrushConverter().ConvertFromString(hex)!;
    }
}
