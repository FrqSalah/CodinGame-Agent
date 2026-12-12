namespace CodinGame.Core.Judging;

public enum SprtDecision
{
    Continue,

    /// <summary>The candidate is better (hypothesis H1 accepted).</summary>
    Better,

    /// <summary>The candidate is not better (hypothesis H0 accepted).</summary>
    NotBetter,
}

/// <summary>
/// Wald's sequential test on the candidate's wins and losses against the champion
/// (the standard method of chess engines). H0: gap ≤ <paramref name="elo0"/>;
/// H1: gap ≥ <paramref name="elo1"/>. Draws do not count.
/// </summary>
public sealed class Sprt(double elo0, double elo1, double alpha, double beta)
{
    private readonly double _winTerm = Math.Log(Expected(elo1) / Expected(elo0));
    private readonly double _lossTerm = Math.Log((1 - Expected(elo1)) / (1 - Expected(elo0)));

    public double LowerBound { get; } = Math.Log(beta / (1 - alpha));
    public double UpperBound { get; } = Math.Log((1 - beta) / alpha);

    /// <summary>Log-likelihood ratio after these results.</summary>
    public double Llr(int wins, int losses) => (wins * _winTerm) + (losses * _lossTerm);

    public SprtDecision Decide(int wins, int losses)
    {
        var llr = Llr(wins, losses);
        return llr >= UpperBound ? SprtDecision.Better
             : llr <= LowerBound ? SprtDecision.NotBetter
             : SprtDecision.Continue;
    }

    /// <summary>Expected win probability for a given Elo gap.</summary>
    public static double Expected(double elo) => 1.0 / (1.0 + Math.Pow(10, -elo / 400.0));
}
