using System.Diagnostics;

namespace CodinGame.Core.Arena;

/// <summary>A built bot, run as a process and driven through its standard input and output.</summary>
public sealed class BotProcess : IBotConnection, IAsyncDisposable
{
    private readonly Process _process;
    private Task<string?>? _pendingRead;

    private BotProcess(Process process) => _process = process;

    /// <summary>
    /// Starts a bot. With <c>FARM_BOT_USER</c>, it runs as that user, without rights and without
    /// the farm's environment: a bot (written by an agent or from elsewhere) can read neither
    /// the CodinGame token nor Antigravity's login.
    /// </summary>
    public static BotProcess Start(string executable)
    {
        var info = new ProcessStartInfo
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        if (Environment.GetEnvironmentVariable("FARM_BOT_USER") is { Length: > 0 } user)
        {
            info.FileName = "setpriv";
            foreach (var a in new[] { $"--reuid={user}", $"--regid={user}", "--init-groups", "--", executable })
            {
                info.ArgumentList.Add(a);
            }

            info.Environment.Clear();
            info.Environment["PATH"] = "/usr/bin:/bin";
        }
        else
        {
            info.FileName = executable;
        }
        var process = Process.Start(info) ?? throw new InvalidOperationException($"Impossible de lancer {executable}.");
        process.ErrorDataReceived += (_, _) => { };
        process.BeginErrorReadLine();
        return new BotProcess(process);
    }

    public async Task SendAsync(IReadOnlyList<string> lines, CancellationToken ct)
    {
        try
        {
            foreach (var line in lines)
            {
                await _process.StandardInput.WriteLineAsync(line.AsMemory(), ct);
            }

            await _process.StandardInput.FlushAsync(ct);
        }
        catch (IOException)
        {
            // The bot stopped: the next read will see it.
        }
    }

    public async Task<string?> ReadLineAsync(TimeSpan timeout, CancellationToken ct)
    {
        // A read that timed out is still running: take it up again rather than start a second one.
        _pendingRead ??= _process.StandardOutput.ReadLineAsync(ct).AsTask();
        var finished = await Task.WhenAny(_pendingRead, Task.Delay(timeout, ct));
        if (finished != _pendingRead)
        {
            return null;
        }

        var line = await _pendingRead;
        _pendingRead = null;
        return line;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                await _process.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception)
        {
            // Already ended or impossible to kill: nothing more to do.
        }

        _process.Dispose();
    }
}
