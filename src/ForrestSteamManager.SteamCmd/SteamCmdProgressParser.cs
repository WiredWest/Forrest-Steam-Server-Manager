using System.Globalization;
using System.Text.RegularExpressions;

namespace ForrestSteamManager.SteamCmd;

public static partial class SteamCmdProgressParser
{
    public static bool TryParsePercentage(string? line, out double percentage)
    {
        percentage = 0;
        if (string.IsNullOrWhiteSpace(line))
        {
            return false;
        }

        var match = ProgressRegex().Match(line);
        if (match.Success && TryParsePercent(match.Groups["percent"].Value, out percentage))
        {
            return true;
        }

        match = PercentSymbolRegex().Match(line);
        if (match.Success && TryParsePercent(match.Groups["percent"].Value, out percentage))
        {
            return true;
        }

        var bytesMatch = ByteProgressRegex().Match(line);
        if (bytesMatch.Success
            && double.TryParse(bytesMatch.Groups["current"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var current)
            && double.TryParse(bytesMatch.Groups["total"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var total)
            && total > 0)
        {
            percentage = Math.Clamp((current / total) * 100d, 0, 100);
            return true;
        }

        return false;
    }

    private static bool TryParsePercent(string value, out double percentage)
    {
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out percentage)
            || double.IsNaN(percentage)
            || double.IsInfinity(percentage))
        {
            percentage = 0;
            return false;
        }

        percentage = Math.Clamp(percentage, 0, 100);
        return true;
    }

    [GeneratedRegex(@"\bprogress\s*:\s*(?<percent>\d+(?:\.\d+)?)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ProgressRegex();

    [GeneratedRegex(@"(?<percent>\d+(?:\.\d+)?)\s*%", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PercentSymbolRegex();

    [GeneratedRegex(@"\(\s*(?<current>\d+(?:\.\d+)?)\s*/\s*(?<total>\d+(?:\.\d+)?)\s*\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ByteProgressRegex();
}
