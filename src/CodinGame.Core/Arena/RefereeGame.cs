using System.Diagnostics;
using System.Globalization;

namespace CodinGame.Core.Arena;

/// <summary>A line-by-line link to a bot (a real process or a fake test bot).</summary>
public interface IBotConnection
{
    Task SendAsync(IReadOnlyList<string> lines, CancellationToken ct);

    /// <summary>Reads a line; <c>null</c> if the bot does not answer in time or has stopped.</summary>
    Task<string?> ReadLineAsync(TimeSpan timeout, CancellationToken ct);
}

public sealed record TurnLimits(TimeSpan FirstTurn, TimeSpan Turn);

public enum FaultKind
{
    None,
    Timeout,
    InvalidOutput,
}

/// <summary>Result of a game. <see cref="Winner"/> is -1 for a draw.</summary>
public sealed record MatchResult(int Winner, IReadOnlyList<FaultKind> Faults, string? Detail = null)
{
    public bool IsDraw => Winner < 0;

    /// <summary>Every turn of the game, when it was asked for (<see cref="RefereeGame.PlayAsync"/>).</summary>
    public IReadOnlyList<RelayExchange>? Relay { get; init; }
}

/// <summary>One turn of one player: the lines the engine sent it and its answer.</summary>
public sealed record RelayExchange(int Player, IReadOnlyList<string> Input, IReadOnlyList<string> Output);

/// <summary>
/// Plays two bots with an existing engine ("referee"), with the protocol of
/// <c>cg-brutaltester</c> (legacy mode): the engine writes <c>###Input p</c> followed by the
/// lines for player p, <c>###Output p n</c> to ask for n lines of answer,
/// and <c>###End winner loser</c> at the end. This program simulates nothing: it relays,
/// and it applies the time limits the engine does not apply.
/// </summary>
public sealed class RefereeGame(string refereeCommand)
{
    /// <param name="relay">Keep every turn in <see cref="MatchResult.Relay"/>, for the loss analysis.</param>
    /// <param name="map">Play this map (checkpoints in order) instead of one drawn from <paramref name="seed"/>: the engine's "###Validate" start, used to replay a real game.</param>
    public async Task<MatchResult> PlayAsync(
        IReadOnlyList<IBotConnection> bots, long seed, TurnLimits limits, CancellationToken ct, bool relay = false, IReadOnlyList<(int X, int Y)>? map = null)
    {
        var parts = refereeCommand.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var info = new ProcessStartInfo(parts[0])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in parts.Skip(1))
        {
            info.ArgumentList.Add(arg);
        }

        using var referee = Process.Start(info) ?? throw new InvalidOperationException($"Engine not found: {parts[0]}");
        var errors = new List<string>();
        referee.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                lock (errors)
                {
                    errors.Add(e.Data);
                }
            }
        };
        referee.BeginErrorReadLine();
        try
        {
            var start = map is null
                ? [$"###Seed {seed.ToString(CultureInfo.InvariantCulture)}", "###Start 2"]
                : new[] { "###Validate", map.Count.ToString(CultureInfo.InvariantCulture) }
                    .Concat(map.Select(c => string.Create(CultureInfo.InvariantCulture, $"{c.X} {c.Y}"))).ToArray();
            foreach (var line in start)
            {
                await referee.StandardInput.WriteLineAsync(line.AsMemory(), ct);
            }

            await referee.StandardInput.FlushAsync(ct);
            var exchanges = relay ? new List<RelayExchange>() : null;
            var result = await RelayAsync(referee, errors, bots, limits, exchanges, ct);
            return result with { Relay = exchanges };
        }
        finally
        {
            if (!referee.HasExited)
            {
                referee.Kill(entireProcessTree: true);
            }
        }
    }

    private static async Task<MatchResult> RelayAsync(
        Process referee, List<string> errors, IReadOnlyList<IBotConnection> bots, TurnLimits limits, List<RelayExchange>? exchanges, CancellationToken ct)
    {
        var faults = new[] { FaultKind.None, FaultKind.None };
        var answered = new bool[2];
        var pending = new[] { new List<string>(), new List<string>() };
        var target = -1;

        while (true)
        {
            var line = await referee.StandardOutput.ReadLineAsync(ct)
                       ?? throw new InvalidOperationException("The engine stopped without announcing the end of the game.");
            if (!line.StartsWith("###", StringComparison.Ordinal))
            {
                if (target < 0)
                {
                    throw new InvalidOperationException($"Engine line outside an ###Input block: \"{line}\"");
                }

                pending[target].Add(line);
                continue;
            }

            var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            switch (words[0])
            {
                case "###Input":
                    target = Player(words, 1);
                    break;

                case "###Output":
                    var player = Player(words, 1);
                    var count = int.Parse(words[2], CultureInfo.InvariantCulture);
                    target = -1;
                    await bots[player].SendAsync(pending[player], ct);
                    var sent = exchanges is null ? null : pending[player].ToList();
                    pending[player].Clear();

                    var limit = answered[player] ? limits.Turn : limits.FirstTurn;
                    answered[player] = true;
                    var replies = new List<string>(count);
                    for (var i = 0; i < count; i++)
                    {
                        var reply = await bots[player].ReadLineAsync(limit, ct);
                        if (reply is null)
                        {
                            faults[player] = FaultKind.Timeout;
                            return new MatchResult(1 - player, faults, $"player {player}: no answer in time");
                        }

                        replies.Add(reply);
                    }

                    exchanges?.Add(new RelayExchange(player, sent!, replies));

                    foreach (var reply in replies)
                    {
                        await referee.StandardInput.WriteLineAsync(reply.AsMemory(), ct);
                    }

                    await referee.StandardInput.FlushAsync(ct);
                    break;

                case "###End":
                    // "###End winner loser"; two players on a draw share a rank: "###End 01".
                    if (words.Length < 3)
                    {
                        return new MatchResult(-1, faults, "draw");
                    }

                    var winner = Player(words, 1);
                    // The engine reports an invalid output on its error output, just before stopping.
                    await referee.WaitForExitAsync(ct).WaitAsync(TimeSpan.FromSeconds(2), ct).ContinueWith(_ => { }, CancellationToken.None);
                    bool invalid;
                    lock (errors)
                    {
                        invalid = errors.Any(e => e.Contains("INVALID", StringComparison.OrdinalIgnoreCase));
                    }

                    if (!invalid)
                    {
                        return new MatchResult(winner, faults);
                    }

                    faults[1 - winner] = FaultKind.InvalidOutput;
                    return new MatchResult(winner, faults, $"player {1 - winner}: invalid output");

                default:
                    throw new InvalidOperationException($"Unknown engine command: \"{line}\"");
            }
        }
    }

    private static int Player(string[] words, int index) =>
        words.Length > index && int.TryParse(words[index], NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) && p is 0 or 1
            ? p
            : throw new InvalidOperationException($"Unreadable player number: \"{string.Join(' ', words)}\"");
}
