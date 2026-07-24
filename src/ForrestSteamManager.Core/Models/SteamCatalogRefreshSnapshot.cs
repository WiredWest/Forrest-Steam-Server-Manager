namespace ForrestSteamManager.Core.Models;

public sealed class SteamCatalogRefreshSnapshot
{
    public Guid JobId { get; set; }
    public string State { get; set; } = "idle";
    public string Phase { get; set; } = "Idle";
    public string Message { get; set; } = "The Steam package catalog has not been refreshed yet.";
    public double Percent { get; set; }
    public int TotalAppIds { get; set; }
    public int ResolvedAppIds { get; set; }
    public int AvailableProfiles { get; set; }
    public long Revision { get; set; }
    public string Error { get; set; } = string.Empty;
    public DateTimeOffset StartedUtc { get; set; }
    public DateTimeOffset UpdatedUtc { get; set; }
    public DateTimeOffset? CompletedUtc { get; set; }
    public List<string> RecentOutput { get; set; } = [];

    public bool IsComplete => State is "completed" or "failed";
    public bool IsRunning => State is "queued" or "running";
}

public sealed class SteamCatalogRefreshJobIdRequest
{
    public Guid JobId { get; set; }
}
