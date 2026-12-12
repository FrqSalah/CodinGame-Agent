using CodinGame.Core.Config;
using Microsoft.Extensions.Logging;

namespace CodinGame.Core.Arena;

/// <summary>A bench case: an outside opponent, a track (seed) and a seat.</summary>
public sealed record BenchCase(string Opponent, long Seed, int Seat);

/// <summary>
/// The local bench: bots published by other players and our former champions with the best real
/// scores. Every bot measured plays the same situations, so candidate and champion are compared
/// situation by situation. Without it, the judge compares a candidate only with the champion, and
/// the bot ends up progressing only against its own latest version.
/// </summary>
public sealed class Bench(RefereeGame game, ArenaSettings arena, ILogger log)
{
    public static IReadOnlyList<BenchCase> Cases(IEnumerable<string> opponents, int gamesPerOpponent) =>
        opponents.SelectMany(o => Enumerable.Range(0, gamesPerOpponent).Select(k => new BenchCase(o, (k / 2) + 1L, k % 2))).ToList();

    /// <summary>Plays the cases missing for this bot. <paramref name="known"/> gives those already in the journal.</summary>
    public async Task PlayAsync(
        string botExe,
        IReadOnlyDictionary<string, string> opponentExes,
        IReadOnlyList<BenchCase> cases,
        IReadOnlyDictionary<BenchCase, string> known,
        Action<BenchCase, MatchResult> record,
        CancellationToken ct)
    {
        var limits = arena.Limits();
        using var slots = new SemaphoreSlim(arena.Parallele);
        var todo = cases.Where(c => !known.ContainsKey(c)).ToList();
        log.LogInformation("Bench: {N} game(s) to play ({Deja} already known)", todo.Count, cases.Count - todo.Count);

        await Task.WhenAll(todo.Select(async c =>
        {
            await slots.WaitAsync(ct);
            try
            {
                await using var bot = BotProcess.Start(botExe);
                await using var opponent = BotProcess.Start(opponentExes[c.Opponent]);
                IBotConnection[] bots = c.Seat == 0 ? [bot, opponent] : [opponent, bot];
                var result = await game.PlayAsync(bots, c.Seed, limits, ct);
                Telemetry.LocalGames.Add(1);
                record(c, result);
            }
            finally
            {
                slots.Release();
            }
        }));
    }

    /// <summary>
    /// Compares two bots case by case: <c>Plus</c> counts the cases won by the
    /// candidate and lost by the champion, <c>Minus</c> the reverse.
    /// </summary>
    public static (int Plus, int Minus, int CandidateWins, int ChampionWins) Compare(
        IReadOnlyList<BenchCase> cases,
        IReadOnlyDictionary<BenchCase, string> candidate,
        IReadOnlyDictionary<BenchCase, string> champion)
    {
        int plus = 0, minus = 0, cw = 0, chw = 0;
        foreach (var c in cases)
        {
            var a = candidate[c] == Results.Win;
            var b = champion[c] == Results.Win;
            cw += a ? 1 : 0;
            chw += b ? 1 : 0;
            plus += a && !b ? 1 : 0;
            minus += b && !a ? 1 : 0;
        }

        return (plus, minus, cw, chw);
    }
}

/// <summary>Results of a game, from the measured bot's side, as written in the journal.</summary>
public static class Results
{
    public const string Win = "victoire";
    public const string Loss = "defaite";
    public const string Draw = "egalite";

    public static string For(MatchResult r, int seat) => r.IsDraw ? Draw : r.Winner == seat ? Win : Loss;
}
