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
    /// Compares two bots on the same games (won or not by each): <c>Plus</c> counts the games won
    /// by the candidate only, <c>Minus</c> those won by the champion only.
    /// </summary>
    public static (int Plus, int Minus, int CandidateWins, int ChampionWins) Compare(IReadOnlyList<(bool Candidate, bool Champion)> games) =>
        (games.Count(g => g.Candidate && !g.Champion), games.Count(g => g.Champion && !g.Candidate),
            games.Count(g => g.Candidate), games.Count(g => g.Champion));

    public static (int Plus, int Minus, int CandidateWins, int ChampionWins) Compare(
        IReadOnlyList<BenchCase> cases, IReadOnlyDictionary<BenchCase, string> candidate, IReadOnlyDictionary<BenchCase, string> champion) =>
        Compare([.. cases.Select(c => (candidate[c] == Results.Win, champion[c] == Results.Win))]);
}

/// <summary>Results of a game, from the measured bot's side, as written in the journal.</summary>
public static class Results
{
    public const string Win = "victoire";
    public const string Loss = "defaite";
    public const string Draw = "egalite";

    public static string For(MatchResult r, int seat) => r.IsDraw ? Draw : r.Winner == seat ? Win : Loss;
}
