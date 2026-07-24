using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using ForrestSteamManager.Core.Models;
using ForrestSteamManager.Profiles.Models;

namespace ForrestSteamManager.Desktop;

public partial class DetectedServersWindow : Window
{
    private readonly IReadOnlyDictionary<string, GameProfile> _profiles;

    public DetectedServersWindow(
        IReadOnlyList<DetectedServerInstallation> detections,
        IReadOnlyList<GameProfile> profiles)
    {
        InitializeComponent();
        _profiles = profiles.ToDictionary(profile => profile.Id, StringComparer.OrdinalIgnoreCase);
        Choices = new ObservableCollection<DetectedServerChoice>(detections
            .Where(detection => !detection.AlreadyRegistered)
            .Select(detection => new DetectedServerChoice
            {
                Detection = detection,
                IsSelected = !detection.RequiresReview,
                ProfileName = _profiles.TryGetValue(detection.GameProfileId, out var profile)
                    ? profile.Name
                    : detection.GameProfileId
            }));
        DataContext = this;
        SummaryText.Text = $"{Choices.Count} unregistered installation candidate{(Choices.Count == 1 ? string.Empty : "s")} found.";

        if (Choices.Count > 0)
        {
            ServersDataGrid.SelectedIndex = 0;
        }
    }

    public ObservableCollection<DetectedServerChoice> Choices { get; }
    public IReadOnlyList<ServerInstance> SelectedServers { get; private set; } = Array.Empty<ServerInstance>();

    private void ServersDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ServersDataGrid.SelectedItem is not DetectedServerChoice choice)
        {
            return;
        }

        var detection = choice.Detection;
        SelectedNameText.Text = detection.DisplayName;
        SelectedDetailsText.Text =
            $"Profile: {choice.ProfileName}{Environment.NewLine}" +
            $"Steam App ID: {(detection.SteamAppId?.ToString() ?? "Not confirmed")}{Environment.NewLine}" +
            $"Startup file: {(string.IsNullOrWhiteSpace(detection.ExecutablePath) ? "Not confirmed" : detection.ExecutablePath)}{Environment.NewLine}" +
            $"Configuration files: {detection.ConfigurationFiles.Count}{Environment.NewLine}" +
            $"Map folders: {detection.MapDirectories.Count}{Environment.NewLine}" +
            $"Save folders: {detection.SaveDirectories.Count}{Environment.NewLine}" +
            $"Detection confidence: {detection.ConfidencePercent}%{Environment.NewLine}" +
            $"Source: {detection.DetectionSource}" +
            (detection.Notes.Count == 0
                ? string.Empty
                : $"{Environment.NewLine}{Environment.NewLine}{string.Join(Environment.NewLine, detection.Notes.Select(note => "• " + note))}");
        ReviewWarningText.Visibility = detection.RequiresReview ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ImportButton_Click(object sender, RoutedEventArgs e)
    {
        var selected = Choices.Where(choice => choice.IsSelected).ToArray();
        if (selected.Length == 0)
        {
            MessageBox.Show(this, "Select at least one server to import.", "Nothing Selected", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var uncertainCount = selected.Count(choice => choice.Detection.RequiresReview);
        if (uncertainCount > 0)
        {
            var answer = MessageBox.Show(
                this,
                $"{uncertainCount} selected installation{(uncertainCount == 1 ? " needs" : "s need")} review because one or more paths could not be confirmed. Import anyway and review those registrations before starting them?",
                "Review Required",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes)
            {
                return;
            }
        }

        SelectedServers = selected.Select(choice => ToServerInstance(choice.Detection)).ToArray();
        DialogResult = true;
    }

    private static ServerInstance ToServerInstance(DetectedServerInstallation detection)
    {
        return new ServerInstance
        {
            DisplayName = detection.DisplayName,
            GameProfileId = detection.GameProfileId,
            SteamAppIdOverride = detection.SteamAppId,
            InstallDirectory = detection.InstallDirectory,
            ExecutablePath = detection.ExecutablePath,
            LaunchArguments = detection.LaunchArguments,
            StopCommand = detection.StopCommand,
            RestartOnCrash = true,
            AutoStart = false,
            Ports = new Dictionary<string, int>(detection.Ports, StringComparer.OrdinalIgnoreCase),
            ConfigurationFiles = detection.ConfigurationFiles.ToList(),
            MapDirectories = detection.MapDirectories.ToList(),
            SaveDirectories = detection.SaveDirectories.ToList(),
            ImportedFromScan = true,
            DetectionSource = detection.DetectionSource,
            DetectionConfidence = detection.ConfidencePercent
        };
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}

public sealed class DetectedServerChoice
{
    public bool IsSelected { get; set; }
    public required DetectedServerInstallation Detection { get; init; }
    public string ProfileName { get; init; } = string.Empty;
    public string ConfidenceText => Detection.RequiresReview
        ? $"{Detection.ConfidencePercent}% Review"
        : $"{Detection.ConfidencePercent}%";
}
