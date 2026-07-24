using ForrestSteamManager.Core;
using ForrestSteamManager.Updater;

if (!UpdaterArguments.TryParse(args, out var arguments, out var error))
{
    Console.Error.WriteLine(error);
    UpdaterArguments.PrintUsage();
    return 2;
}

try
{
    AppPaths.EnsureDirectories();
    var client = new UpdateClient();
    Console.WriteLine($"Checking {arguments.ManifestUri} …");
    var manifest = await client.GetManifestAsync(arguments.ManifestUri);

    Console.WriteLine($"Available version: {manifest.Version} ({manifest.Channel})");
    foreach (var note in manifest.ReleaseNotes)
    {
        Console.WriteLine($"  - {note}");
    }

    if (arguments.CheckOnly)
    {
        return 0;
    }

    var destination = arguments.StageDirectory
        ?? Path.Combine(AppPaths.UpdatesDirectory, manifest.Version);

    var stagedPath = await client.DownloadVerifyAndStageAsync(manifest, destination);
    Console.WriteLine($"Verified update staged at: {stagedPath}");
    Console.WriteLine("Milestone 1 intentionally stops before replacing the active installation.");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Update failed: {ex.Message}");
    return 1;
}
