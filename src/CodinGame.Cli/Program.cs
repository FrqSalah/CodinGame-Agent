using System.Globalization;
using CodinGame.Core;
using CodinGame.Core.Agents;
using CodinGame.Core.Arena;
using CodinGame.Core.CodinGameApi;
using CodinGame.Core.Config;
using CodinGame.Core.Data;
using CodinGame.Core.Pipeline;
using CodinGame.Core.Report;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// farm <command> [arguments]
//   servir                 continuous loop (the default, what the container runs)
//   essai [pipeline]       a single trial
//   verifier [pipeline]    checks the prerequisites, spending nothing but an API read
//   bilan [pipeline]       summary of the journal
//   duel <a> <b> [n]       local duel between two bot sources, with the pipeline's engine
//   rejuger <trial>        judges again the candidate of a past trial (duel, confirmation, promotion)
//   juger <source> <idea> [note]  judges a bot written outside the farm, with the same steps and thresholds
//   banc                   measures the champion against the outside opponents (results kept in the journal)
//   page <file.html>       writes the status page to a file (served live by "servir" when FARM_WEB_URL is set)

var command = args.FirstOrDefault() ?? "servir";
var rest = args.Skip(1).ToArray();

var builder = Host.CreateApplicationBuilder([]);
builder.AddServiceDefaults();
builder.Logging.AddSimpleConsole(o =>
{
    o.SingleLine = true;
    o.TimestampFormat = "yyyy-MM-dd HH:mm:ss ";
});
builder.Services.AddSingleton(FarmPaths.FromEnvironment());
builder.Services.AddSingleton(_ => new HttpClient { Timeout = TimeSpan.FromSeconds(100) });
builder.Services.AddSingleton(sp => new CodinGameClient(
    sp.GetRequiredService<HttpClient>(),
    sp.GetRequiredService<FarmPaths>().TokenFile,
    sp.GetRequiredService<ILogger<CodinGameClient>>()));
builder.Services.AddSingleton<AntigravityRunner>();
builder.Services.AddSingleton(sp => new OpenRouterRunner(
    new HttpClient { Timeout = Timeout.InfiniteTimeSpan }, // bounded per call by agents.*.minutes_max
    sp.GetRequiredService<FarmPaths>().OpenRouterKeyFile,
    sp.GetRequiredService<ILogger<OpenRouterRunner>>()));
builder.Services.AddSingleton<IAgentRunner>(sp => new FallbackAgentRunner(
    new AgentRouter(sp.GetRequiredService<AntigravityRunner>(), sp.GetRequiredService<OpenRouterRunner>()),
    sp.GetRequiredService<FarmPaths>(),
    sp.GetRequiredService<ILogger<FallbackAgentRunner>>()));
builder.Services.AddSingleton<Farm>();

using var host = builder.Build();
await host.StartAsync();
var ct = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
var paths = host.Services.GetRequiredService<FarmPaths>();
var farm = host.Services.GetRequiredService<Farm>();
var log = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("farm");

int code;
try
{
    code = command switch
    {
        "servir" => await Serve(),
        "essai" => await RunTrial(),
        "verifier" => await Check(),
        "bilan" => Report(),
        "duel" => await LocalDuel(),
        "banc" => await BenchChampion(),
        "page" when rest.Length > 0 => WritePage(rest[0]),
        "rejuger" when rest.Length > 0 => (await farm.RejudgeAsync(paths.PipelineNames().First(), long.Parse(rest[0], CultureInfo.InvariantCulture), ct)).Verdict == Verdicts.Kept ? 0 : 2,
        "juger" when rest.Length > 1 => (await farm.JudgeGivenAsync(paths.PipelineNames().First(),
            new GivenCandidate(await File.ReadAllTextAsync(rest[0], ct), rest[1], rest.Length > 2 ? await File.ReadAllTextAsync(rest[2], ct) : rest[1]), ct)).Verdict == Verdicts.Kept ? 0 : 2,
        _ => Usage(),
    };
}
catch (OperationCanceledException) when (ct.IsCancellationRequested)
{
    code = 0;
}
catch (Exception ex) when (ex is ConfigException or CodinGameException)
{
    log.LogError("{Message}", ex.Message);
    code = 1;
}

await host.StopAsync();
return code;

string PipelineArg(int index = 0) =>
    rest.Length > index ? rest[index] : paths.PipelineNames().FirstOrDefault()
        ?? throw new ConfigException($"no pipeline found in {paths.SeedRoot}");

async Task<int> Serve()
{
    if (Environment.GetEnvironmentVariable("FARM_AGENT_USER") is { } user)
    {
        AntigravityRunner.EnsurePermissions($"/home/{user}", [Path.Combine(paths.DataRoot, "pipelines"), paths.SeedRoot]);
        await host.Services.GetRequiredService<IAgentRunner>().GrantAsync($"/home/{user}/.gemini", ct);
    }

    // Status page: only when a listening address is given (FARM_WEB_URL, in the compose file).
    WebApplication? web = null;
    if (Environment.GetEnvironmentVariable("FARM_WEB_URL") is { Length: > 0 } url)
    {
        var wb = WebApplication.CreateSlimBuilder();
        wb.WebHost.UseUrls(url);
        wb.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning); // not five lines per visit
        web = wb.Build();
        web.MapGet("/", () => TypedResults.Content(RenderStatus(), "text/html; charset=utf-8"));
        await web.StartAsync(ct);
        log.LogInformation("Status page served on {Url}", url);
    }

    var rankings = farm.RecordRankingsForeverAsync(ct);
    try
    {
        await farm.RunForeverAsync(ct);
    }
    finally
    {
        if (web is not null)
        {
            await web.StopAsync(CancellationToken.None);
        }
    }

    await rankings.ContinueWith(_ => { }, TaskScheduler.Default);
    return 0;
}

int WritePage(string file)
{
    File.WriteAllText(file, RenderStatus());
    Console.WriteLine($"Status page written to {file}");
    return 0;
}

string RenderStatus()
{
    var name = paths.PipelineNames().First();
    var p = paths.Pipeline(name);
    using var journal = new Journal(p.Journal);
    var champion = journal.ChampionHash();
    var blocked = host.Services.GetRequiredService<IAgentRunner>() is FallbackAgentRunner chain
        ? chain.Blocked()
        : new Dictionary<string, DateTime>();
    return StatusPage.Render(new StatusData(
        name,
        journal.Rankings(),
        journal.Champions(),
        journal.AllTrials(),
        journal.CurrentTrial(),
        champion is null ? [] : journal.BenchSummary(champion),
        blocked,
        journal.TokenAverages(10),
        File.Exists(p.Orientation) ? File.ReadAllText(p.Orientation) : "",
        DateTime.UtcNow,
        TimeSpan.FromMinutes(ConfigLoader.Load(p.ConfigSeed, p.ConfigData).Api.ReleveClassementMinutes),
        journal.ScoredChampions(),
        CodinGame.Core.Analysis.LossReport.Breakdown(champion is null ? [] : journal.Analyses(champion, "battle", "test")),
        journal.RealGamesMeasuredSince(DateTime.UtcNow.AddHours(-24))));
}

async Task<int> RunTrial() => await farm.RunOnceAsync(PipelineArg(), ct) ? 0 : 2;

async Task<int> Check()
{
    var name = PipelineArg();
    var ok = true;
    void Line(bool pass, string what)
    {
        ok &= pass;
        Console.WriteLine($"{(pass ? "[ok]   " : "[FAIL] ")} {what}");
    }

    Line(File.Exists(paths.TokenFile), "CodinGame token present (its content is never shown)");
    var (ctx, journal) = farm.Open(name);
    using (journal)
    {
        Line(true, $"configuration valid: {ctx.Paths.ConfigData}");
        try
        {
            var ready = await farm.PrepareAsync(ctx, ct);
            Line(ready, $"CodinGame API, league covered ({string.Join(", ", ctx.Config.Ligues)}) and local engine");
            Line(journal.ChampionHash() is not null, $"champion built ({journal.ChampionHash()})");
        }
        catch (Exception ex) when (ex is CodinGameException or ConfigException)
        {
            Line(false, ex.Message);
        }

        var status = await host.Services.GetRequiredService<IAgentRunner>().CheckAsync(ct);
        Line(status.Availability == AgentAvailability.Ready, $"Antigravity: {status.Detail}");
        if (status.Models.Count > 0)
        {
            Console.WriteLine($"         models: {string.Join(", ", status.Models)}");
        }

        if (host.Services.GetRequiredService<IAgentRunner>() is FallbackAgentRunner chain && chain.Blocked().Count > 0)
        {
            Console.WriteLine($"         models set aside (limit reached): {string.Join(", ", chain.Blocked().Select(b => $"{b.Key} until {b.Value:HH:mm} UTC"))}");
        }

        var windows = await host.Services.GetRequiredService<CodinGameClient>().TestGameWindowsAsync(ctx.Config.Jeu, ct);
        if (windows.Count > 0)
        {
            // Every window, not just the tightest: 10 left out of 10 per minute is not a shortage.
            Console.WriteLine($"         test games left: {string.Join(", ", windows.Select(w => $"{w.Name.Replace("test_games_", "")} {w.Remaining}/{w.Limit}"))}");
            Console.WriteLine($"         a confirmation needs {ctx.Config.Api.ConfirmationCost}");
        }
    }

    return ok ? 0 : 1;
}

int Report()
{
    var name = PipelineArg();
    var (ctx, journal) = farm.Open(name);
    using (journal)
    {
        var trials = journal.AllTrials();
        Console.WriteLine($"Pipeline {name} — champion {journal.ChampionHash() ?? "(none)"}, {journal.ChampionCount() - 1} promotion(s)");
        foreach (var group in trials.GroupBy(t => t.Verdict ?? "?").OrderByDescending(g => g.Count()))
        {
            Console.WriteLine($"  {group.Key,-12} {group.Count()}");
        }

        var tokens = journal.TokenAverages(10);
        if (tokens.Trials > 0)
        {
            Console.WriteLine($"  mean tokens over the last {tokens.Trials} measured trials: thinker {tokens.Penseur:N0}, coder {tokens.Codeur:N0}, fresh look {tokens.RegardNeuf:N0}, total {tokens.Total:N0}");
        }

        Console.WriteLine();
        foreach (var t in trials.TakeLast(15).Reverse())
        {
            Console.WriteLine($"#{t.Id,-4} {t.Verdict,-12} {t.Wins,4} W {t.Losses,4} L  {Clip(t.Idea, 70)}");
        }
    }

    return 0;
}

async Task<int> LocalDuel()
{
    if (rest.Length < 2)
    {
        return Usage();
    }

    var name = paths.PipelineNames().First();
    var (ctx, journal) = farm.Open(name);
    using (journal)
    {
        // A duel of n games stops at n: no second round.
        var n = rest.Length > 2 ? int.Parse(rest[2], CultureInfo.InvariantCulture) : 0;
        var settings = n > 0
            ? ctx.Config.Arene with { PartiesMax = n, PartiesMin = Math.Min(ctx.Config.Arene.PartiesMin, n), PartiesProlongation = n }
            : ctx.Config.Arene;
        var a = await ctx.Builder.BuildAsync(await File.ReadAllTextAsync(rest[0], ct), ct);
        var b = await ctx.Builder.BuildAsync(await File.ReadAllTextAsync(rest[1], ct), ct);
        if (!a.Success || !b.Success)
        {
            log.LogError("Build failed: {Erreurs}", a.Success ? b.Errors : a.Errors);
            return 1;
        }

        var outcome = await new Duel(ctx.Referee, settings, log).RunAsync(a.Executable!, b.Executable!, null, ct);
        Console.WriteLine($"{Path.GetFileName(rest[0])} against {Path.GetFileName(rest[1])}: {outcome.Wins} W / {outcome.Losses} L / {outcome.Draws} D, LLR {outcome.Llr:F2}, decision {outcome.Decision}{(outcome.CandidateFault is null ? "" : $", fault: {outcome.CandidateFault}")}");
    }

    return 0;
}

async Task<int> BenchChampion()
{
    var (ctx, journal) = farm.Open(paths.PipelineNames().First());
    using (journal)
    {
        var hash = journal.ChampionHash() ?? throw new ConfigException("no champion");
        var opponents = await ctx.BuildBenchOpponentsAsync(hash, ct);
        if (opponents.Count == 0)
        {
            log.LogError("No opponent: banc.adversaires is empty and no former champion is scored (banc.anciens_champions)");
            return 1;
        }

        var build = await ctx.Builder.BuildAsync(journal.BotSource(hash)!, ct);
        var results = await ctx.PlayBenchAsync(hash, build.Executable!, opponents, null, log, ct);
        Console.WriteLine($"Champion {hash} against the bench:");
        foreach (var group in results.GroupBy(r => r.Key.Opponent))
        {
            var wins = group.Count(r => r.Value == CodinGame.Core.Arena.Results.Win);
            Console.WriteLine($"  {group.Key,-34} {wins,3}/{group.Count()} victoires ({100.0 * wins / group.Count():F0} %)");
        }
    }

    return 0;
}

static string Clip(string? s, int max) => s is null ? "" : s.Length <= max ? s : s[..max] + "…";

static int Usage()
{
    Console.Error.WriteLine("Usage: farm [servir | essai | verifier | bilan | duel <a> <b> [n] | rejuger <trial> | juger <source> <idea> [note] | banc | page <file.html>]");
    return 64;
}
