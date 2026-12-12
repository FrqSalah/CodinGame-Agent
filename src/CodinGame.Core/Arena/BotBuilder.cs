using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace CodinGame.Core.Arena;

public sealed record BuildResult(bool Success, string? Executable, string Errors);

/// <summary>
/// Builds a bot's source with the command of the configuration, and keeps
/// the executable in a cache by the source's hash.
/// </summary>
public sealed class BotBuilder(string cacheDirectory, string commandTemplate, string sourceFileName)
{
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>Stable hash of a source: identifies a bot everywhere in the journal.</summary>
    public static string Hash(string source) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source.Replace("\r\n", "\n"))))[..16];

    public async Task<BuildResult> BuildAsync(string source, CancellationToken ct)
    {
        var dir = Path.Combine(cacheDirectory, Hash(source));
        var exe = Path.Combine(dir, OperatingSystem.IsWindows() ? "bot.exe" : "bot");
        if (File.Exists(exe))
        {
            return new BuildResult(true, exe, "");
        }

        await Gate.WaitAsync(ct);
        try
        {
            if (File.Exists(exe))
            {
                return new BuildResult(true, exe, "");
            }

            Directory.CreateDirectory(dir);
            var src = Path.Combine(dir, sourceFileName);
            await File.WriteAllTextAsync(src, source, ct);

            var parts = commandTemplate.Replace("{source}", src).Replace("{sortie}", exe)
                .Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var info = new ProcessStartInfo(parts[0])
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                WorkingDirectory = dir,
            };
            foreach (var arg in parts.Skip(1))
            {
                info.ArgumentList.Add(arg);
            }

            using var process = Process.Start(info) ?? throw new InvalidOperationException($"Compiler not found: {parts[0]}");
            var stderr = process.StandardError.ReadToEndAsync(ct);
            var stdout = process.StandardOutput.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            var errors = (await stderr + await stdout).Trim();
            return process.ExitCode == 0 && File.Exists(exe)
                ? new BuildResult(true, exe, errors)
                : new BuildResult(false, null, string.IsNullOrEmpty(errors) ? $"code de sortie {process.ExitCode}" : errors);
        }
        finally
        {
            Gate.Release();
        }
    }
}
