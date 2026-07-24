using System.IO;
using System.Windows;
using System.Windows.Controls;
using ForrestSteamManager.Core.Models;
using ForrestSteamManager.Profiles.Models;
using Microsoft.Win32;

namespace ForrestSteamManager.Desktop;

public partial class AddServerWindow : Window
{
    private readonly IReadOnlyList<GameProfile> _profiles;
    private readonly ServerInstance? _existingServer;

    public AddServerWindow(
        IReadOnlyList<GameProfile> profiles,
        ServerInstance? existingServer = null)
    {
        InitializeComponent();
        _profiles = profiles;
        _existingServer = existingServer;
        ProfileComboBox.ItemsSource = _profiles;
        ProfileComboBox.DisplayMemberPath = nameof(GameProfile.Name);
        ProfileComboBox.SelectedValuePath = nameof(GameProfile.Id);

        if (_existingServer is null)
        {
            ProfileComboBox.SelectedIndex = 0;
            return;
        }

        Title = "Edit Server Registration";
        WindowHeadingText.Text = "Edit Game Server";
        WindowDescriptionText.Text = "Update the executable, launch arguments, ports, or startup behavior for this installed server. Stop the server before changing its registration.";
        SaveServerButton.Content = "Save Changes";

        ProfileComboBox.SelectedItem = _profiles.FirstOrDefault(profile =>
            string.Equals(profile.Id, _existingServer.GameProfileId, StringComparison.OrdinalIgnoreCase));
        if (ProfileComboBox.SelectedItem is null)
        {
            ProfileComboBox.SelectedIndex = 0;
        }

        PopulateExistingValues(_existingServer);
    }

    public ServerInstance? CreatedServer { get; private set; }

    private void ProfileComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ProfileComboBox.SelectedItem is not GameProfile profile)
        {
            return;
        }

        ProfileDescriptionText.Text = profile.Description;
        ServerNameTextBox.Text = profile.Name.Replace(" Dedicated Server", string.Empty, StringComparison.OrdinalIgnoreCase);
        AppIdTextBox.Text = profile.SteamAppId > 0 ? profile.SteamAppId.ToString() : string.Empty;
        ExecutableTextBox.Text = profile.Executables.TryGetValue("windows", out var executable)
            ? executable
            : string.Empty;
        LaunchArgumentsTextBox.Text = string.Join(" ", profile.LaunchArguments);

        GamePortTextBox.Text = profile.Ports.FirstOrDefault(port => port.Key == "game")?.DefaultValue.ToString() ?? "27015";
        QueryPortTextBox.Text = profile.Ports.FirstOrDefault(port => port.Key == "query")?.DefaultValue.ToString() ?? "27016";
    }

    private void PopulateExistingValues(ServerInstance server)
    {
        var profile = ProfileComboBox.SelectedItem as GameProfile;
        ServerNameTextBox.Text = server.DisplayName;
        AppIdTextBox.Text = server.SteamAppIdOverride?.ToString()
            ?? (profile is { SteamAppId: > 0 } ? profile.SteamAppId.ToString() : string.Empty);
        InstallDirectoryTextBox.Text = server.InstallDirectory;
        ExecutableTextBox.Text = server.ExecutablePath;
        LaunchArgumentsTextBox.Text = server.LaunchArguments;
        GamePortTextBox.Text = server.Ports.TryGetValue("game", out var gamePort)
            ? gamePort.ToString()
            : "27015";
        QueryPortTextBox.Text = server.Ports.TryGetValue("query", out var queryPort)
            ? queryPort.ToString()
            : "27016";
        RestartOnCrashCheckBox.IsChecked = server.RestartOnCrash;
        AutoStartCheckBox.IsChecked = server.AutoStart;
    }

    private void BrowseButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select the game server installation folder",
            Multiselect = false,
            InitialDirectory = Directory.Exists(InstallDirectoryTextBox.Text)
                ? InstallDirectoryTextBox.Text
                : null
        };

        if (dialog.ShowDialog(this) == true)
        {
            InstallDirectoryTextBox.Text = dialog.FolderName;
        }
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        ValidationText.Text = string.Empty;

        if (ProfileComboBox.SelectedItem is not GameProfile profile)
        {
            ValidationText.Text = "Select a game profile.";
            return;
        }

        if (string.IsNullOrWhiteSpace(ServerNameTextBox.Text))
        {
            ValidationText.Text = "Enter a server name.";
            return;
        }

        if (string.IsNullOrWhiteSpace(InstallDirectoryTextBox.Text))
        {
            ValidationText.Text = "Select the installation folder.";
            return;
        }

        if (string.IsNullOrWhiteSpace(ExecutableTextBox.Text))
        {
            ValidationText.Text = "Enter the server executable or startup script.";
            return;
        }

        if (!int.TryParse(GamePortTextBox.Text, out var gamePort) || gamePort is < 1 or > 65535)
        {
            ValidationText.Text = "Enter a valid game port from 1 through 65535.";
            return;
        }

        if (!int.TryParse(QueryPortTextBox.Text, out var queryPort) || queryPort is < 1 or > 65535)
        {
            ValidationText.Text = "Enter a valid query port from 1 through 65535.";
            return;
        }

        int? appIdOverride = null;
        if (!string.IsNullOrWhiteSpace(AppIdTextBox.Text))
        {
            if (!int.TryParse(AppIdTextBox.Text, out var appId) || appId <= 0)
            {
                ValidationText.Text = "Steam App ID must be a positive whole number.";
                return;
            }

            if (appId != profile.SteamAppId)
            {
                appIdOverride = appId;
            }
        }
        else if (profile.SteamAppId <= 0)
        {
            ValidationText.Text = "The Custom SteamCMD profile requires a Steam App ID.";
            return;
        }

        var executable = ExecutableTextBox.Text.Trim();
        var fullExecutable = Path.IsPathRooted(executable)
            ? executable
            : Path.Combine(InstallDirectoryTextBox.Text.Trim(), executable);

        if (!File.Exists(fullExecutable))
        {
            var answer = MessageBox.Show(
                this,
                "The executable or startup script does not exist at the selected location. Save the registration anyway?",
                "Startup File Not Found",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes)
            {
                return;
            }
        }

        CreatedServer = new ServerInstance
        {
            Id = _existingServer?.Id ?? Guid.NewGuid(),
            DisplayName = ServerNameTextBox.Text.Trim(),
            GameProfileId = profile.Id,
            SteamAppIdOverride = appIdOverride,
            InstallDirectory = InstallDirectoryTextBox.Text.Trim(),
            ExecutablePath = executable,
            LaunchArguments = LaunchArgumentsTextBox.Text.Replace(Environment.NewLine, " ").Trim(),
            StopCommand = profile.StopCommand,
            AutoStart = AutoStartCheckBox.IsChecked == true,
            RestartOnCrash = RestartOnCrashCheckBox.IsChecked == true,
            Ports = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["game"] = gamePort,
                ["query"] = queryPort
            },
            ConfigurationFiles = _existingServer?.ConfigurationFiles.ToList() ?? [],
            MapDirectories = _existingServer?.MapDirectories.ToList() ?? [],
            SaveDirectories = _existingServer?.SaveDirectories.ToList() ?? [],
            ImportedFromScan = _existingServer?.ImportedFromScan ?? false,
            DetectionSource = _existingServer?.DetectionSource ?? string.Empty,
            DetectionConfidence = _existingServer?.DetectionConfidence ?? 0,
            CreatedAt = _existingServer?.CreatedAt ?? DateTimeOffset.UtcNow
        };

        DialogResult = true;
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
