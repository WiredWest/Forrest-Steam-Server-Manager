using System.IO.Compression;

namespace ForrestSteamManager.SteamCmd;

public sealed class SteamCmdBootstrapper
{
    private static readonly Uri WindowsDownloadUri = new(
        "https://steamcdn-a.akamaihd.net/client/installer/steamcmd.zip");

    private readonly HttpClient _httpClient;

    public SteamCmdBootstrapper()
    {
        _httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromMinutes(10)
        };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("ForrestSteamServerManager/0.2");
    }

    public async Task<string> EnsureWindowsSteamCmdAsync(
        string installDirectory,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(installDirectory);
        var executablePath = Path.Combine(installDirectory, "steamcmd.exe");
        if (File.Exists(executablePath))
        {
            onOutput?.Invoke($"Using SteamCMD at {executablePath}");
            return executablePath;
        }

        var zipPath = Path.Combine(installDirectory, "steamcmd-download.zip");
        onOutput?.Invoke("Downloading SteamCMD for Windows...");

        using (var response = await _httpClient.GetAsync(
                   WindowsDownloadUri,
                   HttpCompletionOption.ResponseHeadersRead,
                   cancellationToken))
        {
            response.EnsureSuccessStatusCode();
            await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using var output = File.Create(zipPath);
            await input.CopyToAsync(output, cancellationToken);
        }

        onOutput?.Invoke("Extracting SteamCMD...");
        ZipFile.ExtractToDirectory(zipPath, installDirectory, overwriteFiles: true);
        File.Delete(zipPath);

        if (!File.Exists(executablePath))
        {
            throw new FileNotFoundException(
                "SteamCMD downloaded, but steamcmd.exe was not found after extraction.",
                executablePath);
        }

        onOutput?.Invoke("SteamCMD is ready.");
        return executablePath;
    }
}
