using ForrestSteamManager.Core.Models;
using ForrestSteamManager.Profiles.Models;

namespace ForrestSteamManager.SteamCmd;

public static class SteamCmdCommandBuilder
{
    public static string BuildInstallOrUpdateArguments(
        ServerInstance instance,
        GameProfile profile,
        SteamCmdInstallOptions options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instance.InstallDirectory);
        ArgumentNullException.ThrowIfNull(options);

        var appId = instance.SteamAppIdOverride.GetValueOrDefault(profile.SteamAppId);
        if (appId <= 0)
        {
            throw new InvalidOperationException("A valid Steam App ID is required.");
        }

        var loginMode = string.IsNullOrWhiteSpace(options.LoginMode)
            ? profile.LoginMode
            : options.LoginMode;

        var login = string.Equals(loginMode, "anonymous", StringComparison.OrdinalIgnoreCase)
            ? "+login anonymous"
            : BuildAuthenticatedLogin(options.Username, options.Password);

        var updateParts = new List<string> { $"+app_update {appId}" };
        if (!string.IsNullOrWhiteSpace(options.Branch)
            && !string.Equals(options.Branch, "public", StringComparison.OrdinalIgnoreCase))
        {
            updateParts.Add($"-beta {Quote(options.Branch.Trim())}");
            if (!string.IsNullOrWhiteSpace(options.BetaPassword))
            {
                updateParts.Add($"-betapassword {Quote(options.BetaPassword)}");
            }
        }

        if (options.ValidateFiles)
        {
            updateParts.Add("validate");
        }

        return $"+force_install_dir {Quote(instance.InstallDirectory)} {login} {string.Join(" ", updateParts)} +quit";
    }

    private static string BuildAuthenticatedLogin(string? username, string? password)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(username);

        return string.IsNullOrEmpty(password)
            ? $"+login {Quote(username)}"
            : $"+login {Quote(username)} {Quote(password)}";
    }

    private static string Quote(string value)
    {
        return value.Contains(' ') || value.Contains('"')
            ? $"\"{value.Replace("\"", "\\\"")}\""
            : value;
    }
}
