using System.Collections.Concurrent;
using ForrestSteamManager.Core.Models;

namespace ForrestSteamManager.Service;

public sealed class ServerInstallJobManager
{
    private const int MaximumOutputLines = 400;

    private readonly ConcurrentDictionary<Guid, InstallJob> _jobs = new();
    private readonly ServerInstallationManager _installer;
    private readonly ILogger<ServerInstallJobManager> _logger;

    public ServerInstallJobManager(
        ServerInstallationManager installer,
        ILogger<ServerInstallJobManager> logger)
    {
        _installer = installer;
        _logger = logger;
    }

    public ServerInstallJobSnapshot Start(ServerInstallRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var job = new InstallJob(Guid.NewGuid());
        if (!_jobs.TryAdd(job.JobId, job))
        {
            throw new InvalidOperationException("The installation job could not be created.");
        }

        _ = Task.Run(async () =>
        {
            try
            {
                job.Update(new ServerInstallProgress
                {
                    Percent = 1,
                    IsEstimated = true,
                    Phase = "Queued",
                    Message = "Preparing the SteamCMD installation job."
                });

                var result = await _installer.InstallAsync(
                    request,
                    job.Update,
                    CancellationToken.None);
                job.Complete(result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Server installation job {JobId} failed", job.JobId);
                job.Fail(ex.Message);
            }
        });

        return job.Snapshot();
    }

    public ServerInstallJobSnapshot Get(Guid jobId)
    {
        return _jobs.TryGetValue(jobId, out var job)
            ? job.Snapshot()
            : throw new KeyNotFoundException("The requested installation job was not found.");
    }

    private sealed class InstallJob
    {
        private readonly object _sync = new();
        private readonly Queue<string> _output = new();
        private ServerInstallJobSnapshot _snapshot;

        public InstallJob(Guid jobId)
        {
            JobId = jobId;
            var now = DateTimeOffset.UtcNow;
            _snapshot = new ServerInstallJobSnapshot
            {
                JobId = jobId,
                State = "running",
                Percent = 0,
                IsEstimated = true,
                Phase = "Queued",
                Message = "Waiting to start.",
                StartedAt = now,
                UpdatedAt = now
            };
        }

        public Guid JobId { get; }

        public void Update(ServerInstallProgress progress)
        {
            lock (_sync)
            {
                if (!string.IsNullOrWhiteSpace(progress.OutputLine))
                {
                    _output.Enqueue(progress.OutputLine);
                    while (_output.Count > MaximumOutputLines)
                    {
                        _output.Dequeue();
                    }
                }

                _snapshot.Percent = Math.Clamp(
                    Math.Max(_snapshot.Percent, progress.Percent),
                    0,
                    99.5);
                _snapshot.IsEstimated = progress.IsEstimated;
                _snapshot.Phase = string.IsNullOrWhiteSpace(progress.Phase)
                    ? _snapshot.Phase
                    : progress.Phase;
                _snapshot.Message = string.IsNullOrWhiteSpace(progress.Message)
                    ? _snapshot.Message
                    : progress.Message;
                _snapshot.UpdatedAt = DateTimeOffset.UtcNow;
            }
        }

        public void Complete(ServerInstallResult result)
        {
            lock (_sync)
            {
                _snapshot.State = "completed";
                _snapshot.Percent = 100;
                _snapshot.IsEstimated = false;
                _snapshot.Phase = "Complete";
                _snapshot.Message = result.Started
                    ? "Installation completed and the server was started."
                    : "Installation completed successfully.";
                _snapshot.InstallLogPath = result.InstallLogPath;
                _snapshot.Result = result;
                _snapshot.UpdatedAt = DateTimeOffset.UtcNow;
            }
        }

        public void Fail(string error)
        {
            lock (_sync)
            {
                _snapshot.State = "failed";
                _snapshot.IsEstimated = false;
                _snapshot.Phase = "Failed";
                _snapshot.Message = error;
                _snapshot.Error = error;
                _snapshot.UpdatedAt = DateTimeOffset.UtcNow;
            }
        }

        public ServerInstallJobSnapshot Snapshot()
        {
            lock (_sync)
            {
                return new ServerInstallJobSnapshot
                {
                    JobId = _snapshot.JobId,
                    State = _snapshot.State,
                    Percent = _snapshot.Percent,
                    IsEstimated = _snapshot.IsEstimated,
                    Phase = _snapshot.Phase,
                    Message = _snapshot.Message,
                    RecentOutput = _output.ToList(),
                    InstallLogPath = _snapshot.InstallLogPath,
                    Result = _snapshot.Result,
                    Error = _snapshot.Error,
                    StartedAt = _snapshot.StartedAt,
                    UpdatedAt = _snapshot.UpdatedAt
                };
            }
        }
    }
}
