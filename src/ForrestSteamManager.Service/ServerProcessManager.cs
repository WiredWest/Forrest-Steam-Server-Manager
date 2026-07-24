using System.Collections.Concurrent;
using System.Diagnostics;
using ForrestSteamManager.Core;
using ForrestSteamManager.Core.Models;

namespace ForrestSteamManager.Service;

public sealed class ServerProcessManager : IDisposable
{
    private readonly ConcurrentDictionary<Guid, RunningServer> _running = new();
    private readonly ILogger<ServerProcessManager> _logger;
    private bool _disposed;

    public ServerProcessManager(ILogger<ServerProcessManager> logger)
    {
        _logger = logger;
    }

    public ServerOverview GetOverview(ServerInstance instance)
    {
        if (!_running.TryGetValue(instance.Id, out var running))
        {
            return new ServerOverview
            {
                Instance = instance,
                State = ServerState.Stopped,
                Detail = File.Exists(ResolveExecutable(instance))
                    ? "Ready"
                    : "Executable not found"
            };
        }

        try
        {
            if (running.Process.HasExited)
            {
                _running.TryRemove(instance.Id, out _);
                return new ServerOverview
                {
                    Instance = instance,
                    State = ServerState.Stopped,
                    Detail = $"Exited with code {running.Process.ExitCode}"
                };
            }

            return new ServerOverview
            {
                Instance = instance,
                State = running.IntentionalStop ? ServerState.Stopping : ServerState.Running,
                ProcessId = running.Process.Id,
                StartedAt = running.StartedAt,
                Detail = "Process running"
            };
        }
        catch (InvalidOperationException)
        {
            _running.TryRemove(instance.Id, out _);
            return new ServerOverview
            {
                Instance = instance,
                State = ServerState.Stopped,
                Detail = "Process no longer available"
            };
        }
    }

    public Task<ServerOverview> StartAsync(ServerInstance instance, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_running.TryGetValue(instance.Id, out var existing) && !existing.Process.HasExited)
        {
            return Task.FromResult(GetOverview(instance));
        }

        var executable = ResolveExecutable(instance);
        if (!File.Exists(executable))
        {
            throw new FileNotFoundException("The registered server executable was not found.", executable);
        }

        Directory.CreateDirectory(instance.InstallDirectory);
        var logPath = Path.Combine(AppPaths.LogsDirectory, $"server-{instance.Id:N}.log");

        var isCommandScript = executable.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)
            || executable.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase);

        var startInfo = new ProcessStartInfo
        {
            FileName = isCommandScript
                ? Environment.GetEnvironmentVariable("COMSPEC") ?? "cmd.exe"
                : executable,
            Arguments = isCommandScript
                ? BuildCommandScriptArguments(executable, instance.LaunchArguments)
                : instance.LaunchArguments,
            WorkingDirectory = instance.InstallDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true
        };

        var process = new Process
        {
            StartInfo = startInfo,
            EnableRaisingEvents = true
        };

        var running = new RunningServer(instance, process, logPath);
        process.OutputDataReceived += (_, args) => WriteLog(logPath, args.Data);
        process.ErrorDataReceived += (_, args) => WriteLog(logPath, args.Data, "ERROR");

        if (!process.Start())
        {
            process.Dispose();
            throw new InvalidOperationException("The game server process failed to start.");
        }

        if (!_running.TryAdd(instance.Id, running))
        {
            process.Kill(entireProcessTree: true);
            process.Dispose();
            throw new InvalidOperationException("Another server process is already registered for this instance.");
        }

        process.Exited += (_, _) => _ = HandleExitAsync(running);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        if (process.HasExited)
        {
            _ = HandleExitAsync(running);
        }
        WriteLog(logPath, $"Started PID {process.Id}: {executable} {instance.LaunchArguments}", "MANAGER");
        _logger.LogInformation("Started {ServerName} with PID {ProcessId}", instance.DisplayName, process.Id);

        return Task.FromResult(GetOverview(instance));
    }

    public async Task<ServerOverview> StopAsync(ServerInstance instance, CancellationToken cancellationToken = default)
    {
        if (!_running.TryGetValue(instance.Id, out var running) || running.Process.HasExited)
        {
            _running.TryRemove(instance.Id, out _);
            return GetOverview(instance);
        }

        running.IntentionalStop = true;
        WriteLog(running.LogPath, "Stop requested.", "MANAGER");

        try
        {
            if (!string.IsNullOrWhiteSpace(instance.StopCommand))
            {
                await running.Process.StandardInput.WriteLineAsync(instance.StopCommand);
                await running.Process.StandardInput.FlushAsync(cancellationToken);
            }

            var exitTask = running.Process.WaitForExitAsync(cancellationToken);
            var completed = await Task.WhenAny(exitTask, Task.Delay(TimeSpan.FromSeconds(12), cancellationToken));
            if (completed != exitTask && !running.Process.HasExited)
            {
                WriteLog(running.LogPath, "Graceful stop timed out; terminating process tree.", "MANAGER");
                running.Process.Kill(entireProcessTree: true);
                await running.Process.WaitForExitAsync(cancellationToken);
            }
        }
        finally
        {
            _running.TryRemove(instance.Id, out _);
            running.Process.Dispose();
        }

        return GetOverview(instance);
    }

    private async Task HandleExitAsync(RunningServer running)
    {
        if (!running.TryBeginExitHandling())
        {
            return;
        }

        _running.TryRemove(running.Instance.Id, out _);

        var exitCode = 0;
        try
        {
            exitCode = running.Process.ExitCode;
        }
        catch
        {
            // Process information can disappear during shutdown.
        }

        WriteLog(running.LogPath, $"Process exited with code {exitCode}.", "MANAGER");
        _logger.LogWarning("{ServerName} exited with code {ExitCode}", running.Instance.DisplayName, exitCode);

        if (running.IntentionalStop)
        {
            return;
        }

        running.Process.Dispose();

        if (running.Instance.RestartOnCrash && !_disposed)
        {
            WriteLog(running.LogPath, "Unexpected exit detected. Restarting in 5 seconds.", "MANAGER");
            await Task.Delay(TimeSpan.FromSeconds(5));

            try
            {
                await StartAsync(running.Instance);
            }
            catch (Exception ex)
            {
                WriteLog(running.LogPath, $"Automatic restart failed: {ex.Message}", "ERROR");
                _logger.LogError(ex, "Automatic restart failed for {ServerName}", running.Instance.DisplayName);
            }
        }
    }


    private static string BuildCommandScriptArguments(string executable, string launchArguments)
    {
        var command = string.IsNullOrWhiteSpace(launchArguments)
            ? $"\"{executable}\""
            : $"\"{executable}\" {launchArguments}";
        return $"/d /s /c \"{command}\"";
    }

    private static string ResolveExecutable(ServerInstance instance)
    {
        if (Path.IsPathRooted(instance.ExecutablePath))
        {
            return instance.ExecutablePath;
        }

        return Path.Combine(instance.InstallDirectory, instance.ExecutablePath);
    }

    private static void WriteLog(string path, string? message, string source = "SERVER")
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        var line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} [{source}] {message}{Environment.NewLine}";
        try
        {
            File.AppendAllText(path, line);
        }
        catch
        {
            // Logging must not crash process monitoring.
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var running in _running.Values)
        {
            running.Process.Dispose();
        }
        _running.Clear();
    }

    private sealed class RunningServer
    {
        public RunningServer(ServerInstance instance, Process process, string logPath)
        {
            Instance = instance;
            Process = process;
            LogPath = logPath;
            StartedAt = DateTimeOffset.UtcNow;
        }

        public ServerInstance Instance { get; }
        public Process Process { get; }
        public string LogPath { get; }
        public DateTimeOffset StartedAt { get; }
        private int _exitHandled;

        public bool IntentionalStop { get; set; }

        public bool TryBeginExitHandling()
        {
            return Interlocked.Exchange(ref _exitHandled, 1) == 0;
        }
    }
}
