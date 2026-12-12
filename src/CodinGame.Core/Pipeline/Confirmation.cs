using CodinGame.Core.Data;

namespace CodinGame.Core.Pipeline;

/// <summary>
/// Confirmation on CodinGame against real players: choice of the opponents (a fixed rule, not
/// an AI) and comparison of the candidate with the champion, game by game, on the same tracks.
/// </summary>
public static class Confirmation
{
    /// <summary>
    /// Picks <paramref name="count"/> players ranked above us, at most
    /// <paramref name="span"/> ranks above, spread evenly over that span. If some are missing (we are
    /// nearly first), the closest ones below fill in.
    /// </summary>
    public static IReadOnlyList<string> PickOpponents(IReadOnlyList<(string AgentId, int Rank)> players, int myRank, int count, int span)
    {
        var above = players.Where(p => p.Rank < myRank && p.Rank >= myRank - span).OrderBy(p => p.Rank).ToList();
        if (above.Count >= count)
        {
            return count == 1
                ? [above[^1].AgentId]
                : Enumerable.Range(0, count).Select(i => above[i * (above.Count - 1) / (count - 1)].AgentId).Distinct().ToList();
        }

        var below = players.Where(p => p.Rank > myRank).OrderBy(p => p.Rank).Take(count - above.Count);
        return above.Concat(below).Select(p => p.AgentId).ToList();
    }

    /// <summary>Compares the games played on the same tracks against the same opponents (<c>Bench.Compare</c>).</summary>
    public static (int Plus, int Minus, int CandidateWins, int ChampionWins) Compare(
        IReadOnlyList<ApiGameEntry> champion, IReadOnlyList<ApiGameEntry> candidate) =>
        Arena.Bench.Compare([.. candidate.Zip(champion, (a, b) =>
            (a.Outcome == nameof(CodinGameApi.Outcome.Win), b.Outcome == nameof(CodinGameApi.Outcome.Win)))]);

    /// <summary>
    /// Sign test: the chance that a candidate exactly as good as the champion loses at least
    /// <paramref name="minus"/> of the <paramref name="plus"/> + <paramref name="minus"/> games that only one of them wins.
    /// </summary>
    public static double SignTest(int plus, int minus)
    {
        var n = plus + minus;
        var p = 0.0;
        for (var k = minus; k <= n; k++)
        {
            p += Binomial(n, k);
        }

        return p / Math.Pow(2, n);
    }

    /// <summary>
    /// Worse than the champion against real players, beyond chance. On 24 games, one or two games
    /// apart prove nothing: trial 202, better over 2,804 local games, was rejected at +3 / -4. The
    /// real leaderboard has the last word (rollback, <c>api.retour_si_baisse</c>).
    /// </summary>
    public static bool ClearlyWorse(int plus, int minus, double alpha) => minus > plus && SignTest(plus, minus) <= alpha;

    private static double Binomial(int n, int k)
    {
        var r = 1.0;
        for (var i = 1; i <= k; i++)
        {
            r = r * (n - k + i) / i;
        }

        return r;
    }
}
