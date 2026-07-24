namespace ForrestSteamManager.Core.Models;

public sealed class ServerInstallProgress
{
    public double Percent { get; set; }
    public bool IsEstimated { get; set; } = true;
    public string Phase { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string? OutputLine { get; set; }
}

public sealed class ServerInstallJobSnapshot
{
    public Guid JobId { get; set; }
    public string State { get; set; } = "queued";
    public double Percent { get; set; }
    public bool IsEstimated { get; set; } = true;
    public string Phase { get; set; } = "Queued";
    public string Message { get; set; } = string.Empty;
    public List<string> RecentOutput { get; set; } = [];
    public string InstallLogPath { get; set; } = string.Empty;
    public ServerInstallResult? Result { get; set; }
    public string Error { get; set; } = string.Empty;
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public bool IsComplete =>
        string.Equals(State, "completed", StringComparison.OrdinalIgnoreCase)
        || string.Equals(State, "failed", StringComparison.OrdinalIgnoreCase)
        || string.Equals(State, "cancelled", StringComparison.OrdinalIgnoreCase);
}

public sealed class ServerInstallJobIdRequest
{
    public Guid JobId { get; set; }
}
