using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace CodinGame.Core.Agents;

/// <summary>
/// Calls a model through the OpenRouter chat completions API: a model of a chain written
/// <c>openrouter:&lt;id&gt;</c>, or <c>openrouter:&lt;id&gt;@&lt;effort&gt;</c> to set the reasoning effort.
/// There is no agent and no tool: the model gets the whole prompt (the task and every document)
/// in one call, and a file it must write comes back in its answer, in a block. Only a file already
/// in the work folder is written, never TASK.md. The farm makes the call itself, so the key is read
/// by the farm only, never by the agent or bot users. A limit or a refusal moves the chain to its
/// next model (<see cref="FallbackAgentRunner"/>) and sets the model aside; an unfinished answer or a
/// provider error is asked again first. A missing or refused key sets nothing aside: the call fails,
/// and the key is used as soon as it is fixed.
/// </summary>
public sealed partial class OpenRouterRunner(HttpClient http, string keyFile, ILogger<OpenRouterRunner> log) : IAgentRunner
{
    public const string Prefix = "openrouter:";
    private const string Endpoint = "https://openrouter.ai/api/v1/chat/completions";

    /// <summary>Told to the model before its task: it can only answer, files included.</summary>
    internal const string Rules = """
        You have no tools: you cannot read, write or run anything. Every document you need is in the message below.
        If your task asks you to write a file, give its complete new content in your answer, between a line
        `<<<FILE name` and a line `FILE>>>`, for example:

        <<<FILE Bot.cpp
        ...the whole file, not only the changed lines...
        FILE>>>

        Write each file once, in full. Outside these blocks, answer exactly as your task asks.
        """;

    public static bool Handles(string model) => model.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>The OpenRouter model id and the optional reasoning effort of a chain entry.</summary>
    internal static (string Id, string? Effort) Parse(string model)
    {
        var name = model[Prefix.Length..];
        var at = name.LastIndexOf('@');
        return at > 0 ? (name[..at], name[(at + 1)..]) : (name, null);
    }

    public async Task<AgentResult> RunAsync(AgentRequest request, CancellationToken ct)
    {
        var (id, effort) = Parse(request.Settings.Modele);
        var key = ReadKey();
        if (key is null)
        {
            return new AgentResult(false, "", $"OpenRouter : aucune clé dans {keyFile}", 0, 0);
        }

        var body = new JsonObject
        {
            ["model"] = id,
            ["max_tokens"] = request.Settings.JetonsMax,
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "system", ["content"] = Rules },
                new JsonObject { ["role"] = "user", ["content"] = request.Prompt },
            },
        };
        if (effort is not null)
        {
            body["reasoning"] = new JsonObject { ["effort"] = effort };
        }

        using var activity = Telemetry.Source.StartActivity($"agent.{request.Role}");
        activity?.SetTag("agent.role", request.Role);
        activity?.SetTag("agent.modele", request.Settings.Modele);

        var started = Stopwatch.StartNew();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(request.Settings.MinutesMax));
        string text;
        HttpStatusCode status;
        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, Endpoint)
            {
                Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
            };
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            using var response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            status = response.StatusCode;
            text = await response.Content.ReadAsStringAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new AgentResult(false, "", $"durée maximale dépassée ({request.Settings.MinutesMax} min) : appel OpenRouter abandonné",
                started.Elapsed.TotalSeconds, 0);
        }
        catch (HttpRequestException ex)
        {
            return new AgentResult(false, "", $"OpenRouter unavailable : {ex.Message}", started.Elapsed.TotalSeconds, 0);
        }

        var seconds = started.Elapsed.TotalSeconds;
        Telemetry.AgentSeconds.Record(seconds, new KeyValuePair<string, object?>("role", request.Role));
        var outcome = Read(status, text);
        Telemetry.AgentTokens.Add(outcome.Tokens, new KeyValuePair<string, object?>("role", request.Role));
        activity?.SetTag("agent.tokens", outcome.Tokens);
        if (outcome.Error is not null)
        {
            return new AgentResult(false, "", outcome.Error, seconds, outcome.Tokens, outcome.Diagnostic);
        }

        var (answer, files) = SplitFiles(outcome.Content);
        foreach (var (name, content) in files)
        {
            if (WritableFile(request.WorkDirectory, name) is { } path)
            {
                await File.WriteAllTextAsync(path, content, ct);
            }
            else
            {
                log.LogWarning("Agent {Role} ({Modele}) : fichier « {Fichier} » ignoré, seul un fichier déjà présent dans son dossier peut être écrit",
                    request.Role, request.Settings.Modele, name);
            }
        }

        return new AgentResult(true, answer, null, seconds, outcome.Tokens, outcome.Diagnostic);
    }

    /// <summary>OpenRouter needs no login: the farm checks the key at each call.</summary>
    public Task<AgentStatus> CheckAsync(CancellationToken ct) =>
        Task.FromResult(new AgentStatus(AgentAvailability.Ready, [], "OpenRouter"));

    /// <summary>The farm writes the files itself: nothing to grant.</summary>
    public Task GrantAsync(string directory, CancellationToken ct) => Task.CompletedTask;

    private string? ReadKey()
    {
        try
        {
            return File.Exists(keyFile) && File.ReadAllText(keyFile).Trim() is { Length: > 0 } key ? key : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal sealed record Outcome(string Content, string? Error, long Tokens, string Diagnostic);

    /// <summary>
    /// Reads an OpenRouter answer. Errors are worded so that the fallback runner recognizes them:
    /// a limit or a refusal moves to the next model, a cut answer is asked again first.
    /// </summary>
    internal static Outcome Read(HttpStatusCode status, string text)
    {
        JsonObject? json = null;
        try
        {
            json = JsonNode.Parse(text) as JsonObject;
        }
        catch (JsonException)
        {
            // Not JSON: reported below with the HTTP status.
        }

        var tokens = (long?)json?["usage"]?["total_tokens"] ?? 0;
        var choice = json?["choices"]?[0];
        var finish = (string?)choice?["finish_reason"];
        var diagnostic = new JsonObject
        {
            ["status"] = (int)status,
            ["model"] = (string?)json?["model"],
            ["provider"] = (string?)json?["provider"],
            ["finish_reason"] = finish,
            ["usage"] = json?["usage"]?.DeepClone(),
        }.ToJsonString();

        var error = json?["error"] ?? choice?["error"];
        if (status == HttpStatusCode.RequestTimeout)
        {
            return new Outcome("", "durée maximale dépassée : OpenRouter a abandonné la requête (408)", tokens, diagnostic);
        }

        if (!IsSuccess(status) || error is not null || finish == "error")
        {
            var message = (string?)error?["message"] ?? (json is null ? Clip(text) : "erreur sans message");
            // A server error, or an error inside a 200 answer, comes from the provider of the model
            // and often passes: the fallback runner asks again once before setting the model aside.
            var kind = (int)status switch
            {
                401 => "clé refusée",
                402 => "credits",
                429 => "rate limit",
                >= 500 or < 300 => "unavailable, provider error",
                _ => "unavailable",
            };
            return new Outcome("", $"OpenRouter {(int)status} ({kind}) : {message}", tokens, diagnostic);
        }

        if (finish == "length")
        {
            return new Outcome("", "réponse coupée à la limite de jetons (output token limit, max_tokens)", tokens, diagnostic);
        }

        var content = (string?)choice?["message"]?["content"] ?? "";
        return new Outcome(content, null, tokens, diagnostic);
    }

    /// <summary>The answer without its file blocks, and the files, by name.</summary>
    internal static (string Answer, IReadOnlyList<(string Name, string Content)> Files) SplitFiles(string content)
    {
        var files = new List<(string, string)>();
        var answer = FileBlock().Replace(content, m =>
        {
            files.Add((m.Groups["name"].Value.Trim(), Unfence(m.Groups["body"].Value)));
            return "";
        });
        return (answer.Trim(), files);
    }

    /// <summary>The full path of a file the model may write: one already in the folder, other than TASK.md.</summary>
    internal static string? WritableFile(string directory, string name)
    {
        if (name.Length == 0 || Path.GetFileName(name) != name || name is "." or ".." || name.Equals("TASK.md", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var path = Path.Combine(directory, name);
        return File.Exists(path) ? path : null;
    }

    /// <summary>A model often wraps the file in a Markdown fence as well: the fence is not part of it.</summary>
    private static string Unfence(string body)
    {
        var lines = body.Replace("\r\n", "\n").Split('\n').ToList();
        if (lines.Count >= 2 && lines[0].TrimStart().StartsWith("```", StringComparison.Ordinal)
            && lines[^1].Trim().StartsWith("```", StringComparison.Ordinal))
        {
            lines = lines[1..^1];
        }

        return string.Join('\n', lines).TrimEnd('\n') + "\n";
    }

    private static bool IsSuccess(HttpStatusCode status) => (int)status is >= 200 and < 300;

    private static string Clip(string s) => s.Length <= 300 ? s.Trim() : s[..300].Trim() + "…";

    [GeneratedRegex(@"^<<<FILE[ \t]+(?<name>[^\r\n]+?)[ \t]*\r?\n(?<body>.*?)\r?\n?^FILE>>>[ \t]*$",
        RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex FileBlock();
}
