using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace CodinGame.Core.Config;

/// <param name="Modele">The strongest model, used as long as it answers.</param>
/// <param name="Secours">The next models, strongest first, taken when the ones before are at their limit.</param>
/// <param name="JetonsMax">
/// Output cap of a call through OpenRouter (reasoning included): a whole bot file plus the model's
/// reasoning must fit. Antigravity sets its own.
/// </param>
public sealed record AgentRole(string Outil, string Modele, int MinutesMax, IReadOnlyList<string> Secours, int JetonsMax)
{
    /// <summary>The whole chain, strongest first.</summary>
    public IReadOnlyList<string> Chain() => [Modele, .. Secours.Where(s => s != Modele)];
}

/// <param name="BlocageMinutes">How long a model at its limit is set aside before it is tried again.</param>
public sealed record AgentRoles(AgentRole Penseur, AgentRole Codeur, AgentRole RegardNeuf, int BlocageMinutes);

public sealed record BotSettings(string Fichier, string Compilation);

/// <param name="PartiesProlongation">Second round: a duel that reaches <paramref name="PartiesMax"/> games without a verdict goes on up to this many games...</param>
/// <param name="LlrProlongation">... when the second round's test already leans that way (its log-likelihood ratio at least this)...</param>
/// <param name="Elo1Prolongation">... judged with this lower bar: small gains need more games to be proven.</param>
public sealed record ArenaSettings(
    string Arbitre,
    int Parallele,
    int PremierTourMs,
    int TourMs,
    double ToleranceTemps,
    int PartiesMin,
    int PartiesMax,
    double Elo0,
    double Elo1,
    double Alpha,
    double Beta,
    int PartiesProlongation,
    double LlrProlongation,
    double Elo1Prolongation)
{
    /// <summary>The time limits of a local game's turns, tolerance included.</summary>
    public Arena.TurnLimits Limits() =>
        new(TimeSpan.FromMilliseconds(PremierTourMs * ToleranceTemps), TimeSpan.FromMilliseconds(TourMs * ToleranceTemps));
}

/// <param name="PartiesConfirmation">Confirmation games per opponent, for the candidate as for the champion.</param>
/// <param name="Adversaire">Confirmation opponent when <paramref name="ConfirmationJoueurs"/> is 0.</param>
/// <param name="ConfirmationJoueurs">Number of real players, ranked above us, to confirm against (0: <paramref name="Adversaire"/> alone).</param>
/// <param name="ConfirmationRangsAuDessus">These players are taken at most this many ranks above ours.</param>
/// <param name="RetourSiBaisse">
/// Rollback: once a champion's submission is fully ranked, if its score is below the best recent
/// champion's (<paramref name="RetourJours"/>) by more than this many points, that champion is
/// restored and resubmitted. 0 disables it.
/// </param>
/// <param name="ConfirmationAlpha">
/// A candidate is rejected by the real players only when it does clearly worse than the champion:
/// a candidate as good would lose that many more of the games they split at most this often (sign test).
/// </param>
/// <param name="RetourJours">
/// The rollback compares with the best of the previous champion and of those promoted in this many
/// days before it (0: the previous champion only). Older scores are left out: the leaderboard drifts.
/// </param>
public sealed record ApiSettings(
    int PartiesConfirmation, string Adversaire, int ConfirmationJoueurs, int ConfirmationRangsAuDessus,
    bool SoumettreChampions, int ReleveClassementMinutes, double RetourSiBaisse, double ConfirmationAlpha,
    int RetourJours)
{
    /// <summary>Test games a candidate's confirmation costs, champion included.</summary>
    public int ConfirmationCost => 2 * PartiesConfirmation * Math.Max(1, ConfirmationJoueurs);
}

public sealed record LoopSettings(
    bool Actif,
    int EssaisParJour,
    int RejetsAvantRegardNeuf,
    int CorrectionsCompilationMax,
    int RelancesReponseVide,
    int PauseMinutesSiEchecAgent,
    int PauseMinutesSiInactif,
    int MotsNoteMax);

public sealed record ContextSettings(int EssaisResumes, int IdeesRejetees);

/// <summary>
/// Coder's lab: after each version, quick games against the champion. A fault or a win rate
/// below <paramref name="SeuilRevision"/> sends the result back to the coder, up to
/// <paramref name="RevisionsMax"/> times, before the judge. <paramref name="Parties"/> = 0 disables it.
/// </summary>
public sealed record LabSettings(int Parties, int RevisionsMax, double SeuilRevision);

/// <summary>
/// Loss analysis (2026-11-19). <paramref name="SeuilChoc"/>: distance between a pod's next state
/// and its no-collision prediction above which it collided. A lost game is "blocking" when our
/// runner was hit at least <paramref name="EcartChocs"/> times more than theirs, "speed" when it
/// took at least <paramref name="EcartCadence"/> more turns per checkpoint on collision-free
/// stretches, "finish" when lost by at most <paramref name="ArriveeSerree"/> checkpoints.
/// <paramref name="PartiesClasseesParReleve"/>: ranked games read at each ranking (0: none).
/// </summary>
public sealed record AnalysisSettings(double SeuilChoc, int EcartChocs, double EcartCadence, int ArriveeSerree, int PartiesClasseesParReleve);

/// <summary>
/// Local bench: candidate and champion play the same races against these opponents and are compared
/// race by race. <paramref name="Adversaires"/>: sources of bots published by other players, built with
/// <paramref name="Compilation"/>. <paramref name="AnciensChampions"/>: the former champions with the
/// best real scores join them, taken from the journal (0: none). <paramref name="Alpha"/>: a candidate
/// is rejected only when it does clearly worse than the champion (sign test). No opponent: no bench.
/// </summary>
public sealed record BenchSettings(IReadOnlyList<string> Adversaires, int PartiesParAdversaire, string Compilation, int AnciensChampions, double Alpha);

/// <summary>
/// Settings of a pipeline (<c>pipeline.json</c>). Read again at the start of each trial:
/// editing the file is enough, without rebuilding or restarting.
/// </summary>
public sealed record PipelineConfig(
    string Jeu,
    string Langage,
    IReadOnlyList<string> Ligues,
    BotSettings Bot,
    AgentRoles Agents,
    ArenaSettings Arene,
    ApiSettings Api,
    LoopSettings Boucle,
    ContextSettings Contexte,
    BenchSettings Banc,
    LabSettings Laboratoire,
    AnalysisSettings Analyse)
{
    /// <summary>Supported AI tools.</summary>
    public static readonly string[] SupportedTools = ["agy"];

    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = true,
    };

    /// <summary>Rules the JSON format cannot express. Each error names its field.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        void Check(bool ok, string field, string message)
        {
            if (!ok)
            {
                errors.Add($"{field}: {message}");
            }
        }

        Check(!string.IsNullOrWhiteSpace(Jeu), "jeu", "required");
        Check(!string.IsNullOrWhiteSpace(Langage), "langage", "obligatoire");
        Check(Ligues is { Count: > 0 }, "ligues", "at least one league covered by the engine");
        Check(!string.IsNullOrWhiteSpace(Bot.Fichier), "bot.fichier", "required");
        Check(Bot.Compilation.Contains("{source}") && Bot.Compilation.Contains("{sortie}"),
            "bot.compilation", "must contain {source} and {sortie}");

        foreach (var (name, role) in new[] { ("penseur", Agents.Penseur), ("codeur", Agents.Codeur), ("regard_neuf", Agents.RegardNeuf) })
        {
            Check(SupportedTools.Contains(role.Outil), $"agents.{name}.outil", $"\"{role.Outil}\" unknown; possible values: {string.Join(", ", SupportedTools)}");
            Check(!string.IsNullOrWhiteSpace(role.Modele), $"agents.{name}.modele", "required");
            Check(role.MinutesMax is >= 1 and <= 120, $"agents.{name}.minutes_max", "between 1 and 120");
            Check(role.Secours.All(s => !string.IsNullOrWhiteSpace(s)), $"agents.{name}.secours", "model names not empty");
            Check(role.JetonsMax is >= 1_000 and <= 1_000_000, $"agents.{name}.jetons_max", "between 1,000 and 1,000,000");
        }

        Check(!string.IsNullOrWhiteSpace(Arene.Arbitre), "arene.arbitre", "engine command required");
        Check(Agents.BlocageMinutes >= 1, "agents.blocage_minutes", "at least 1");
        Check(Arene.Parallele is >= 1 and <= 64, "arene.parallele", "between 1 and 64");
        Check(Arene.PremierTourMs > 0 && Arene.TourMs > 0, "arene.premier_tour_ms / tour_ms", "must be positive");
        Check(Arene.ToleranceTemps >= 1, "arene.tolerance_temps", "at least 1");
        Check(Arene.PartiesMin >= 2 && Arene.PartiesMax >= Arene.PartiesMin, "arene.parties_min / parties_max", "needs 2 ≤ min ≤ max");
        Check(Arene.Elo1 > Arene.Elo0, "arene.elo1", "must be above arene.elo0");
        Check(Arene.PartiesProlongation >= Arene.PartiesMax, "arene.parties_prolongation", "at least arene.parties_max (equal = never a second round)");
        Check(Arene.LlrProlongation >= 0, "arene.llr_prolongation", "zero or more");
        Check(Arene.Elo1Prolongation > Arene.Elo0 && Arene.Elo1Prolongation <= Arene.Elo1, "arene.elo1_prolongation", "between arene.elo0 (excluded) and arene.elo1");
        Check(Arene.Alpha is > 0 and < 0.5 && Arene.Beta is > 0 and < 0.5, "arene.alpha / beta", "between 0 and 0.5");
        Check(Api.PartiesConfirmation >= 0, "api.parties_confirmation", "zero or more");
        Check(!string.IsNullOrWhiteSpace(Api.Adversaire), "api.adversaire", "required (\"boss\" or an agent_id)");
        Check(Api.ConfirmationJoueurs >= 0, "api.confirmation_joueurs", "zero or more");
        Check(Api.RetourSiBaisse >= 0, "api.retour_si_baisse", "zero or more (0: never roll back)");
        Check(Api.ConfirmationAlpha is > 0 and < 1, "api.confirmation_alpha", "between 0 and 1, both excluded");
        Check(Api.RetourJours >= 0, "api.retour_jours", "zero or more (0: the previous champion only)");
        Check(Laboratoire.Parties >= 0, "laboratoire.parties", "zero or more (0: no lab)");
        Check(Laboratoire.RevisionsMax >= 0, "laboratoire.revisions_max", "zero or more");
        Check(Laboratoire.SeuilRevision is >= 0 and <= 1, "laboratoire.seuil_revision", "between 0 and 1");
        Check(Analyse.SeuilChoc > 0, "analyse.seuil_choc", "positif");
        Check(Analyse.EcartChocs >= 1, "analyse.ecart_chocs", "at least 1");
        Check(Analyse.EcartCadence > 0, "analyse.ecart_cadence", "positif");
        Check(Analyse.ArriveeSerree >= 0, "analyse.arrivee_serree", "zero or more");
        Check(Analyse.PartiesClasseesParReleve >= 0, "analyse.parties_classees_par_releve", "zero or more (0: none)");
        Check(Api.ConfirmationJoueurs == 0 || Api.ConfirmationRangsAuDessus >= Api.ConfirmationJoueurs,
            "api.confirmation_rangs_au_dessus", "at least api.confirmation_joueurs");
        Check(Boucle.EssaisParJour >= 0, "boucle.essais_par_jour", "zero or more");
        Check(Boucle.RejetsAvantRegardNeuf >= 1, "boucle.rejets_avant_regard_neuf", "at least 1");
        Check(Boucle.CorrectionsCompilationMax >= 0, "boucle.corrections_compilation_max", "zero or more");
        Check(Boucle.RelancesReponseVide is >= 0 and <= 5, "boucle.relances_reponse_vide", "between 0 and 5");
        Check(Boucle.MotsNoteMax >= 50, "boucle.mots_note_max", "at least 50");
        Check(Boucle.PauseMinutesSiEchecAgent >= 1 && Boucle.PauseMinutesSiInactif >= 1, "boucle.pause_minutes_*", "at least 1");
        Check(Contexte.EssaisResumes >= 1, "contexte.essais_resumes", "at least 1");
        Check(Contexte.IdeesRejetees >= 1, "contexte.idees_rejetees", "at least 1");
        Check(Banc.Compilation.Contains("{source}") && Banc.Compilation.Contains("{sortie}"), "banc.compilation", "must contain {source} and {sortie}");
        Check(Banc.PartiesParAdversaire >= 2 && Banc.PartiesParAdversaire % 2 == 0, "banc.parties_par_adversaire", "even, at least 2 (each track is played from both seats)");
        Check(Banc.AnciensChampions >= 0, "banc.anciens_champions", "zero or more (0: no former champion)");
        Check(Banc.Alpha is > 0 and < 1, "banc.alpha", "between 0 and 1, both excluded");
        return errors;
    }
}

public sealed class ConfigException(string message) : Exception(message);

/// <summary>
/// Loads the configuration: the one shipped with the application (seed), overridden by the one
/// in the data folder, which the user edits. At the first read, the seed is
/// copied into the data folder; after that, only new keys are added to it.
/// </summary>
/// <summary>
/// The live configuration is the shipped one (the seed) overlaid by the user's values. A value never
/// changed by hand follows the seed: the seed last applied is kept next to the live file
/// (<see cref="DefaultsPath"/>), and a live value still equal to it takes the new default.
/// </summary>
public static class ConfigLoader
{
    /// <summary>The seed that the live file <paramref name="dataPath"/> was last brought up to.</summary>
    public static string DefaultsPath(string dataPath) =>
        Path.Combine(Path.GetDirectoryName(dataPath)!, Path.GetFileNameWithoutExtension(dataPath) + ".defauts.json");

    public static PipelineConfig Load(string seedPath, string dataPath, List<string>? notes = null)
    {
        var seed = ParseObject(seedPath);
        var defaultsPath = DefaultsPath(dataPath);
        if (!File.Exists(dataPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dataPath)!);
            File.WriteAllText(dataPath, seed.ToJsonString(PipelineConfig.Json));
            notes?.Add($"configuration created: {dataPath}");
        }

        // Without the seed last applied (first start), every live value counts as set by hand.
        var user = ParseObject(dataPath);
        var previous = File.Exists(defaultsPath) ? ParseObject(defaultsPath) : null;
        var added = new List<string>();
        var followed = new List<string>();
        var merged = Merge((JsonObject)seed.DeepClone(), user, previous, "", added, followed);
        if (added.Count > 0 || followed.Count > 0)
        {
            File.WriteAllText(dataPath, merged.ToJsonString(PipelineConfig.Json));
        }

        if (added.Count > 0)
        {
            notes?.Add($"new keys added to {dataPath}: {string.Join(", ", added)}");
        }

        if (followed.Count > 0)
        {
            notes?.Add($"settings still at their default, moved to the new default: {string.Join(", ", followed)}");
        }

        if (previous is null || !JsonNode.DeepEquals(previous, seed))
        {
            File.WriteAllText(defaultsPath, seed.ToJsonString(PipelineConfig.Json));
        }

        PipelineConfig? config;
        try
        {
            config = merged.Deserialize<PipelineConfig>(PipelineConfig.Json);
        }
        catch (JsonException ex)
        {
            throw new ConfigException($"{dataPath}: {ex.Message}");
        }

        if (config is null)
        {
            throw new ConfigException($"{dataPath}: empty configuration");
        }

        var errors = config.Validate();
        return errors.Count == 0 ? config : throw new ConfigException($"{dataPath}: " + string.Join("; ", errors));
    }

    private static JsonObject ParseObject(string path)
    {
        try
        {
            return JsonNode.Parse(File.ReadAllText(path)) as JsonObject
                   ?? throw new ConfigException($"{path}: a JSON object is expected");
        }
        catch (JsonException ex)
        {
            throw new ConfigException($"{path}: invalid JSON ({ex.Message})");
        }
    }

    /// <summary>
    /// Overlays <paramref name="target"/> (the seed) with <paramref name="user"/>; notes the keys the
    /// user lacks, and the user values still equal to the <paramref name="previous"/> seed that the
    /// new seed changes (those take the new value).
    /// </summary>
    private static JsonObject Merge(JsonObject target, JsonObject user, JsonObject? previous, string prefix, List<string> added, List<string> followed)
    {
        foreach (var (key, value) in target.ToList())
        {
            if (!user.ContainsKey(key))
            {
                added.Add(prefix + key);
            }
            else if (value is JsonObject seedChild && user[key] is JsonObject userChild)
            {
                target[key] = Merge((JsonObject)seedChild.DeepClone(), userChild, previous?[key] as JsonObject, prefix + key + ".", added, followed);
            }
            else if (previous is not null && previous.ContainsKey(key) && JsonNode.DeepEquals(user[key], previous[key]) && !JsonNode.DeepEquals(user[key], value))
            {
                followed.Add($"{prefix}{key} ({user[key]?.ToJsonString() ?? "null"} → {value?.ToJsonString() ?? "null"})");
            }
            else
            {
                target[key] = user[key]?.DeepClone();
            }
        }

        foreach (var (key, value) in user)
        {
            if (!target.ContainsKey(key))
            {
                target[key] = value?.DeepClone();
            }
        }

        return target;
    }
}
