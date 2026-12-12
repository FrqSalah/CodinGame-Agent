namespace CodinGame.Core;

/// <summary>
/// Locations of the farm, read from the environment:
/// <c>FARM_DATA</c> (live data, editable), <c>FARM_SEED</c> (pipelines shipped
/// with the application), <c>CODINGAME_TOKEN_FILE</c> (token, outside the repository).
/// </summary>
public sealed class FarmPaths
{
    public FarmPaths(string dataRoot, string seedRoot, string tokenFile, string? openRouterKeyFile = null)
    {
        DataRoot = Path.GetFullPath(dataRoot);
        SeedRoot = Path.GetFullPath(seedRoot);
        TokenFile = tokenFile;
        OpenRouterKeyFile = openRouterKeyFile ?? Path.Combine(Path.GetDirectoryName(tokenFile) ?? "", "openrouter_key");
    }

    public string DataRoot { get; }
    public string SeedRoot { get; }
    public string TokenFile { get; }

    /// <summary>The OpenRouter API key: read by the farm at each call, never by the agent or bot users.</summary>
    public string OpenRouterKeyFile { get; }

    public static FarmPaths FromEnvironment() => new(
        Environment.GetEnvironmentVariable("FARM_DATA") ?? Path.Combine(Environment.CurrentDirectory, "farm-data"),
        Environment.GetEnvironmentVariable("FARM_SEED") ?? Path.Combine(AppContext.BaseDirectory, "pipelines"),
        Environment.GetEnvironmentVariable("CODINGAME_TOKEN_FILE")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "codingame", "token"),
        Environment.GetEnvironmentVariable("OPENROUTER_KEY_FILE")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "openrouter", "key"));

    /// <summary>The shipped pipelines: one folder per game, holding a <c>pipeline.json</c>.</summary>
    public IEnumerable<string> PipelineNames() =>
        Directory.Exists(SeedRoot)
            ? Directory.EnumerateDirectories(SeedRoot)
                .Where(d => File.Exists(Path.Combine(d, "pipeline.json")))
                .Select(Path.GetFileName)
                .OfType<string>()
                .Order()
            : [];

    public PipelinePaths Pipeline(string name) => new(Path.Combine(SeedRoot, name), Path.Combine(DataRoot, "pipelines", name));
}

/// <summary>Files of a pipeline: the seed (read-only) and the data folder (live).</summary>
public sealed class PipelinePaths(string seedDir, string dataDir)
{
    public string SeedDir { get; } = seedDir;
    public string DataDir { get; } = dataDir;

    public string ConfigSeed => Path.Combine(SeedDir, "pipeline.json");
    public string ConfigData => Path.Combine(DataDir, "pipeline.json");
    public string Journal => Path.Combine(DataDir, "matches.db");
    public string Rules => Path.Combine(DataDir, "regles.md");

    /// <summary>What the agents must know of the game engine (shipped with the pipeline).</summary>
    public string EngineNotes => Path.Combine(SeedDir, "moteur.md");

    /// <summary>Techniques proven in this game, to guide the thinker (shipped with the pipeline).</summary>
    public string Strategy => Path.Combine(SeedDir, "strategie.md");
    public string Orientation => Path.Combine(DataDir, "orientation.md");
    public string Trials => Path.Combine(DataDir, "essais");
    public string BotCache => Path.Combine(DataDir, "cache", "bots");

    /// <summary>The current champion, kept in clear so that the user can read or submit it.</summary>
    public string ChampionFile(string botFile) => Path.Combine(DataDir, "champion" + Path.GetExtension(botFile));

    /// <summary>Starting bot shipped with the pipeline.</summary>
    public string SeedBot(string botFile) => Path.Combine(SeedDir, "bot", botFile);

    /// <summary>The user's guidelines: copied once into the data, then editable.</summary>
    public string UserGuidance()
    {
        var data = Path.Combine(DataDir, "consignes.md");
        var seed = Path.Combine(SeedDir, "consignes.md");
        if (!File.Exists(data) && File.Exists(seed))
        {
            Directory.CreateDirectory(DataDir);
            File.Copy(seed, data);
        }

        return data;
    }

    /// <summary>An agent prompt template: the data folder's version wins if it exists.</summary>
    public string Prompt(string role)
    {
        var data = Path.Combine(DataDir, "prompts", role + ".md");
        return File.Exists(data) ? data : Path.Combine(SeedDir, "prompts", role + ".md");
    }
}
