using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace CodinGame.Core;

/// <summary>
/// Traces and metrics of the farm, shown by the Aspire dashboard.
/// Names start with "CodinGame." so that the ServiceDefaults pick them up.
/// </summary>
public static class Telemetry
{
    public const string Name = "CodinGame.Farm";

    public static readonly ActivitySource Source = new(Name);
    public static readonly Meter Meter = new(Name);

    public static readonly Counter<long> LocalGames =
        Meter.CreateCounter<long>("farm.parties.locales", description: "Games played in the simulator");

    public static readonly Counter<long> ApiGames =
        Meter.CreateCounter<long>("farm.parties.api", description: "Test games played on CodinGame");

    public static readonly Counter<long> Trials =
        Meter.CreateCounter<long>("farm.essais", description: "Trials ended, by verdict");

    public static readonly Counter<long> AgentTokens =
        Meter.CreateCounter<long>("farm.agent.tokens", description: "Tokens used by the agents, by role");

    public static readonly Histogram<double> AgentSeconds =
        Meter.CreateHistogram<double>("farm.agent.duree", unit: "s", description: "Duration of an agent call");

    private static long _apiTestGamesLeft = -1;
    private static long _championWins;
    private static long _championGames;
    private static long _trialNumber;
    private static double _benchWinRate = -1;

    static Telemetry()
    {
        Meter.CreateObservableGauge("farm.api.parties_restantes",
            () => Interlocked.Read(ref _apiTestGamesLeft),
            description: "CodinGame test games left in the tightest window");
        Meter.CreateObservableGauge("farm.champion.victoires_contre_boss",
            () => Interlocked.Read(ref _championGames) == 0
                ? 0.0
                : (double)Interlocked.Read(ref _championWins) / Interlocked.Read(ref _championGames),
            description: "Win rate of the champion against the boss, on CodinGame");
        Meter.CreateObservableGauge("farm.champion.victoires_banc",
            () => Volatile.Read(ref _benchWinRate),
            description: "Win rate of the champion against the outside opponents (-1 = not measured yet)");
        Meter.CreateObservableGauge("farm.essai.numero",
            () => Interlocked.Read(ref _trialNumber),
            description: "Number of the latest trial started");
    }

    public static void SetApiTestGamesLeft(long value) => Interlocked.Exchange(ref _apiTestGamesLeft, value);

    public static void SetChampionScore(long wins, long games)
    {
        Interlocked.Exchange(ref _championWins, wins);
        Interlocked.Exchange(ref _championGames, games);
    }

    public static void SetTrialNumber(long value) => Interlocked.Exchange(ref _trialNumber, value);

    public static void SetBenchWinRate(double value) => Volatile.Write(ref _benchWinRate, value);
}
