using System.Diagnostics;
using System.Text;

namespace ForrestSteamManager.SteamCmd;

public sealed class SteamCmdRunOptions
{
    public TimeSpan HeartbeatInterval { get; init; } = TimeSpan.FromSeconds(2);
    public TimeSpan? StallTimeout { get; init; }
    public TimeSpan? MaximumRuntime { get; init; }
    public Action<SteamCmdHeartbeat>? OnHeartbeat { get; init; }
}

public sealed class SteamCmdHeartbeat
{
    public TimeSpan Elapsed { get; init; }
    public TimeSpan IdleFor { get; init; }
    public int ProcessId { get; init; }
}

public sealed class SteamCmdRunner
{
    public Task<int> RunAsync(
        string steamCmdExecutable,
        string arguments,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default)
    {
        return RunAsync(
            steamCmdExecutable,
            arguments,
            onOutput,
            options: null,
            cancellationToken: cancellationToken);
    }

    public async Task<int> RunAsync(
        string steamCmdExecutable,
        string arguments,
        Action<string>? onOutput,
        SteamCmdRunOptions? options,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(steamCmdExecutable))
        {
            throw new FileNotFoundException("SteamCMD executable was not found.", steamCmdExecutable);
        }

        options ??= new SteamCmdRunOptions();
        var heartbeatInterval = options.HeartbeatInterval <= TimeSpan.Zero
            ? TimeSpan.FromSeconds(2)
            : options.HeartbeatInterval;

        var startInfo = new ProcessStartInfo
        {
            FileName = steamCmdExecutable,
            Arguments = arguments,
            WorkingDirectory = Path.GetDirectoryName(steamCmdExecutable) ?? Environment.CurrentDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("SteamCMD failed to start.");
        }

        var startedTimestamp = Stopwatch.GetTimestamp();
        long lastActivityTimestamp = startedTimestamp;
        Exception? monitorFailure = null;
        var callbackSync = new object();

        void Emit(string line, bool isError)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                return;
            }

            Interlocked.Exchange(ref lastActivityTimestamp, Stopwatch.GetTimestamp());
            lock (callbackSync)
            {
                onOutput?.Invoke(isError ? $"ERROR: {line}" : line);
            }
        }

        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var stdoutPump = PumpStreamAsync(
            process.StandardOutput,
            line => Emit(line, isError: false),
            () => Interlocked.Exchange(ref lastActivityTimestamp, Stopwatch.GetTimestamp()),
            linkedCancellation.Token);
        var stderrPump = PumpStreamAsync(
            process.StandardError,
            line => Emit(line, isError: true),
            () => Interlocked.Exchange(ref lastActivityTimestamp, Stopwatch.GetTimestamp()),
            linkedCancellation.Token);

        var monitor = Task.Run(async () =>
        {
            try
            {
                while (!process.HasExited)
                {
                    await Task.Delay(heartbeatInterval, linkedCancellation.Token);
                    if (process.HasExited)
                    {
                        break;
                    }

                    var now = Stopwatch.GetTimestamp();
                    var elapsed = Stopwatch.GetElapsedTime(startedTimestamp, now);
                    var idleFor = Stopwatch.GetElapsedTime(
                        Interlocked.Read(ref lastActivityTimestamp),
                        now);

                    options.OnHeartbeat?.Invoke(new SteamCmdHeartbeat
                    {
                        Elapsed = elapsed,
                        IdleFor = idleFor,
                        ProcessId = process.Id
                    });

                    if (options.MaximumRuntime.HasValue
                        && options.MaximumRuntime.Value > TimeSpan.Zero
                        && elapsed >= options.MaximumRuntime.Value)
                    {
                        monitorFailure = new TimeoutException(
                            $"SteamCMD exceeded the allowed runtime of {FormatDuration(options.MaximumRuntime.Value)} and was stopped so the job could not remain stuck indefinitely.");
                        TryKillProcessTree(process);
                        break;
                    }

                    if (options.StallTimeout.HasValue
                        && options.StallTimeout.Value > TimeSpan.Zero
                        && idleFor >= options.StallTimeout.Value)
                    {
                        monitorFailure = new TimeoutException(
                            $"SteamCMD produced no console activity for {FormatDuration(idleFor)} and was stopped as stalled.");
                        TryKillProcessTree(process);
                        break;
                    }
                }
            }
            catch (OperationCanceledException) when (linkedCancellation.IsCancellationRequested)
            {
                // Normal shutdown after process exit or caller cancellation.
            }
            catch (Exception ex)
            {
                monitorFailure = ex;
                TryKillProcessTree(process);
            }
        });

        try
        {
            await process.WaitForExitAsync(cancellationToken);
            await Task.WhenAll(stdoutPump, stderrPump);
        }
        catch
        {
            TryKillProcessTree(process);
            linkedCancellation.Cancel();
            try
            {
                await Task.WhenAll(stdoutPump, stderrPump);
            }
            catch
            {
                // Preserve the original cancellation or process failure.
            }
            throw;
        }
        finally
        {
            linkedCancellation.Cancel();
            try
            {
                await monitor;
            }
            catch (OperationCanceledException)
            {
                // Expected when the process exits between heartbeats.
            }
        }

        if (monitorFailure is not null)
        {
            throw monitorFailure;
        }

        return process.ExitCode;
    }

    private static async Task PumpStreamAsync(
        StreamReader reader,
        Action<string> emit,
        Action markActivity,
        CancellationToken cancellationToken)
    {
        var buffer = new char[2048];
        var pending = new StringBuilder();
        var previousWasCarriageReturn = false;

        while (true)
        {
            var read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken);
            if (read <= 0)
            {
                break;
            }

            markActivity();
            for (var index = 0; index < read; index++)
            {
                var character = buffer[index];
                if (character == '\r' || character == '\n')
                {
                    if (character == '\n' && previousWasCarriageReturn)
                    {
                        previousWasCarriageReturn = false;
                        continue;
                    }

                    if (pending.Length > 0)
                    {
                        emit(pending.ToString());
                        pending.Clear();
                    }

                    previousWasCarriageReturn = character == '\r';
                    continue;
                }

                previousWasCarriageReturn = false;
                pending.Append(character);

                // SteamCMD occasionally emits a very long fragment without any newline.
                // Flush it before it can make the UI look frozen or consume unbounded memory.
                if (pending.Length >= 8192)
                {
                    emit(pending.ToString());
                    pending.Clear();
                }
            }
        }

        if (pending.Length > 0)
        {
            emit(pending.ToString());
        }
    }

    private static void TryKillProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Preserve the original timeout or cancellation failure.
        }
    }

    private static string FormatDuration(TimeSpan value)
    {
        if (value.TotalMinutes >= 1)
        {
            return $"{(int)value.TotalMinutes}m {value.Seconds}s";
        }

        return $"{Math.Max(0, (int)value.TotalSeconds)}s";
    }
}
