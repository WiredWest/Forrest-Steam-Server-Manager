using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using ForrestSteamManager.Core;
using ForrestSteamManager.Core.Models;

namespace ForrestSteamManager.Updater;

public sealed class UpdateClient
{
    private readonly HttpClient _httpClient;

    public UpdateClient(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? new HttpClient
        {
            Timeout = TimeSpan.FromMinutes(10)
        };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("ForrestSteamManager-Updater/1.0");
    }

    public async Task<UpdateManifest> GetManifestAsync(
        Uri manifestUri,
        CancellationToken cancellationToken = default)
    {
        await using var stream = await _httpClient.GetStreamAsync(manifestUri, cancellationToken);
        var manifest = await JsonSerializer.DeserializeAsync<UpdateManifest>(
            stream,
            JsonDefaults.Options,
            cancellationToken);

        if (manifest is null || string.IsNullOrWhiteSpace(manifest.Version))
        {
            throw new InvalidDataException("The update manifest is invalid.");
        }

        if (!Uri.TryCreate(manifest.PackageUrl, UriKind.Absolute, out _))
        {
            throw new InvalidDataException("The update package URL is invalid.");
        }

        if (manifest.Sha256.Length != 64 || !manifest.Sha256.All(Uri.IsHexDigit))
        {
            throw new InvalidDataException("The manifest does not contain a valid SHA-256 hash.");
        }

        return manifest;
    }

    public async Task<string> DownloadVerifyAndStageAsync(
        UpdateManifest manifest,
        string destinationDirectory,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(destinationDirectory);
        var packagePath = Path.Combine(destinationDirectory, $"ForrestSteamManager-{manifest.Version}.zip.download");
        var extractedPath = Path.Combine(destinationDirectory, "staged");

        await using (var source = await _httpClient.GetStreamAsync(manifest.PackageUrl, cancellationToken))
        await using (var destination = File.Create(packagePath))
        {
            await source.CopyToAsync(destination, cancellationToken);
        }

        var actualHash = await ComputeSha256Async(packagePath, cancellationToken);
        if (!actualHash.Equals(manifest.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(packagePath);
            throw new InvalidDataException(
                $"Update package hash mismatch. Expected {manifest.Sha256}; received {actualHash}.");
        }

        if (Directory.Exists(extractedPath))
        {
            Directory.Delete(extractedPath, recursive: true);
        }

        Directory.CreateDirectory(extractedPath);
        ZipFile.ExtractToDirectory(packagePath, extractedPath, overwriteFiles: true);

        File.WriteAllText(
            Path.Combine(destinationDirectory, "staged-version.txt"),
            $"{manifest.Version}{Environment.NewLine}{actualHash}{Environment.NewLine}");

        return extractedPath;
    }

    private static async Task<string> ComputeSha256Async(
        string path,
        CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash);
    }
}
