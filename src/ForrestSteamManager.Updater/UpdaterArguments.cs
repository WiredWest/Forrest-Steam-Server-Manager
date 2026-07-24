namespace ForrestSteamManager.Updater;

public sealed class UpdaterArguments
{
    public required Uri ManifestUri { get; init; }
    public bool CheckOnly { get; init; }
    public string? StageDirectory { get; init; }

    public static bool TryParse(string[] args, out UpdaterArguments arguments, out string error)
    {
        arguments = null!;
        error = string.Empty;

        Uri? manifest = null;
        string? stageDirectory = null;
        var checkOnly = false;

        for (var index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--manifest" when index + 1 < args.Length:
                    if (!Uri.TryCreate(args[++index], UriKind.Absolute, out manifest))
                    {
                        error = "The manifest URL is invalid.";
                        return false;
                    }
                    break;

                case "--stage-dir" when index + 1 < args.Length:
                    stageDirectory = args[++index];
                    break;

                case "--check":
                    checkOnly = true;
                    break;

                default:
                    error = $"Unknown or incomplete argument: {args[index]}";
                    return false;
            }
        }

        if (manifest is null)
        {
            error = "A manifest URL is required.";
            return false;
        }

        arguments = new UpdaterArguments
        {
            ManifestUri = manifest,
            CheckOnly = checkOnly,
            StageDirectory = stageDirectory
        };
        return true;
    }

    public static void PrintUsage()
    {
        Console.WriteLine("Usage:");
        Console.WriteLine("  ForrestSteamManager.Updater --manifest https://example.com/manifest.json --check");
        Console.WriteLine("  ForrestSteamManager.Updater --manifest https://example.com/manifest.json [--stage-dir C:\\Path]");
    }
}
