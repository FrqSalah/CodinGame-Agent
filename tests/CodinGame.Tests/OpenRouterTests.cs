using System.Net;
using System.Text.Json.Nodes;
using CodinGame.Core.Agents;
using CodinGame.Core.Config;
using Microsoft.Extensions.Logging.Abstractions;

namespace CodinGame.Tests;

public class OpenRouterTests
{
    [Theory]
    [InlineData("openrouter:deepseek/deepseek-v4.1-flash-1017", "deepseek/deepseek-v4.1-flash-1017", null)]
    [InlineData("openrouter:deepseek/deepseek-v4.1-flash-1017@max", "deepseek/deepseek-v4.1-flash-1017", "max")]
    [InlineData("openrouter:nvidia/nemotron-3-ultra-550b-a55b:free", "nvidia/nemotron-3-ultra-550b-a55b:free", null)]
    [InlineData("openrouter:meta/muse-ember-1.1:free@max", "meta/muse-ember-1.1:free", "max")]
    public void A_chain_entry_names_the_model_and_maybe_its_effort(string entry, string id, string? effort)
    {
        Assert.True(OpenRouterRunner.Handles(entry));
        Assert.Equal((id, effort), OpenRouterRunner.Parse(entry));
    }

    [Fact]
    public void An_Antigravity_model_is_not_sent_to_OpenRouter() =>
        Assert.False(OpenRouterRunner.Handles("gemini-4-hydrogen-xhigh"));

    [Theory]
    [InlineData(HttpStatusCode.PaymentRequired, """{"error":{"code":402,"message":"Insufficient credits"}}""")]
    [InlineData(HttpStatusCode.TooManyRequests, """{"error":{"code":429,"message":"Rate limit exceeded: free-models-per-day"}}""")]
    [InlineData(HttpStatusCode.NotFound, """{"error":{"code":404,"message":"No endpoints found matching your data policy"}}""")]
    public void A_refusal_or_a_limit_moves_the_chain_to_its_next_model_at_once(HttpStatusCode status, string body)
    {
        var outcome = OpenRouterRunner.Read(status, body);

        Assert.True(FallbackAgentRunner.IsExhausted(outcome.Error), outcome.Error);
        Assert.False(FallbackAgentRunner.IsTransient(outcome.Error), outcome.Error);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadGateway, "<html>bad gateway</html>")]
    [InlineData(HttpStatusCode.OK, """{"error":{"code":502,"message":"Provider returned error"}}""")]
    [InlineData(HttpStatusCode.OK, """{"choices":[{"finish_reason":"error","message":{"content":"half"}}]}""")]
    // Real answer of OpenRouter, 2026-12-08, that set DeepSeek aside for 5 hours.
    [InlineData(HttpStatusCode.OK, """{"error":{"code":502,"message":"Upstream error from Reka: Something wrong happened during your request! Please retry."}}""")]
    public void A_provider_error_is_asked_again_before_the_model_is_set_aside(HttpStatusCode status, string body)
    {
        var outcome = OpenRouterRunner.Read(status, body);

        Assert.True(FallbackAgentRunner.IsTransient(outcome.Error), outcome.Error);
        Assert.True(FallbackAgentRunner.IsExhausted(outcome.Error), outcome.Error);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, """{"choices":[{"finish_reason":"length","message":{"content":""}}],"usage":{"total_tokens":65536}}""")]
    [InlineData(HttpStatusCode.RequestTimeout, """{"error":{"code":408,"message":"Your request timed out"}}""")]
    public void A_cut_answer_is_asked_again_before_the_next_model(HttpStatusCode status, string body)
    {
        var outcome = OpenRouterRunner.Read(status, body);

        Assert.True(FallbackAgentRunner.IsOverrun(outcome.Error), outcome.Error);
        Assert.False(FallbackAgentRunner.IsExhausted(outcome.Error));
    }

    [Fact]
    public void A_complete_answer_gives_its_text_and_its_tokens()
    {
        var outcome = OpenRouterRunner.Read(HttpStatusCode.OK,
            """{"model":"deepseek/x","choices":[{"finish_reason":"stop","message":{"content":"IDEA: y","reasoning":"long thoughts"}}],"usage":{"total_tokens":1234}}""");

        Assert.Null(outcome.Error);
        Assert.Equal("IDEA: y", outcome.Content);
        Assert.Equal(1234, outcome.Tokens);
    }

    [Fact]
    public void File_blocks_are_taken_out_of_the_answer_without_their_fence()
    {
        var (answer, files) = OpenRouterRunner.SplitFiles("""
            <<<FILE Bot.cpp
            ```cpp
            int main() {}
            ```
            FILE>>>
            I bounded the search by the clock.
            """);

        Assert.Equal("I bounded the search by the clock.", answer);
        var file = Assert.Single(files);
        Assert.Equal(("Bot.cpp", "int main() {}\n"), file);
    }

    [Fact]
    public void Only_a_file_already_in_the_folder_may_be_written_and_never_the_task()
    {
        var dir = Directory.CreateTempSubdirectory("openrouter-").FullName;
        File.WriteAllText(Path.Combine(dir, "Bot.cpp"), "old");
        File.WriteAllText(Path.Combine(dir, "TASK.md"), "task");

        Assert.Equal(Path.Combine(dir, "Bot.cpp"), OpenRouterRunner.WritableFile(dir, "Bot.cpp"));
        Assert.Null(OpenRouterRunner.WritableFile(dir, "TASK.md"));
        Assert.Null(OpenRouterRunner.WritableFile(dir, "New.cpp"));
        Assert.Null(OpenRouterRunner.WritableFile(dir, "../Bot.cpp"));
        Assert.Null(OpenRouterRunner.WritableFile(dir, "sub/Bot.cpp"));
    }

    [Fact]
    public async Task A_call_sends_the_whole_prompt_and_writes_the_file_of_the_answer()
    {
        var dir = Directory.CreateTempSubdirectory("openrouter-").FullName;
        File.WriteAllText(Path.Combine(dir, "Bot.cpp"), "int main() { return 1; }\n");
        var keyFile = Path.Combine(dir, "key");
        File.WriteAllText(keyFile, "sk-or-test\n");
        var handler = new Answering("""
            {"choices":[{"finish_reason":"stop","message":{"content":"<<<FILE Bot.cpp\nint main() { return 0; }\nFILE>>>\nReturn 0."}}],"usage":{"total_tokens":42}}
            """);
        var runner = new OpenRouterRunner(new HttpClient(handler), keyFile, NullLogger<OpenRouterRunner>.Instance);
        var role = new AgentRole("agy", "openrouter:deepseek/deepseek-v4.1-flash-1017@high", 1, [], 65536);

        var result = await runner.RunAsync(new AgentRequest("codeur", role, dir, "Apply the note."), TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Error);
        Assert.Equal("Return 0.", result.Response);
        Assert.Equal(42, result.Tokens);
        Assert.Equal("int main() { return 0; }\n", File.ReadAllText(Path.Combine(dir, "Bot.cpp")));
        Assert.Equal("Bearer sk-or-test", handler.Authorization);
        var sent = JsonNode.Parse(handler.Body!)!;
        Assert.Equal("deepseek/deepseek-v4.1-flash-1017", (string?)sent["model"]);
        Assert.Equal(65536, (int?)sent["max_tokens"]);
        Assert.Equal("high", (string?)sent["reasoning"]?["effort"]);
        Assert.Equal("Apply the note.", (string?)sent["messages"]?[1]?["content"]);
    }

    [Fact]
    public async Task Without_a_key_nothing_is_called_and_no_model_is_set_aside()
    {
        // The key is often added after the deploy: the next trial must use it, not wait 5 hours.
        var handler = new Answering("{}");
        var runner = new OpenRouterRunner(new HttpClient(handler), Path.Combine(Path.GetTempPath(), $"absent-{Guid.NewGuid():N}"), NullLogger<OpenRouterRunner>.Instance);
        var role = new AgentRole("agy", "openrouter:deepseek/x", 1, [], 65536);

        var result = await runner.RunAsync(new AgentRequest("penseur", role, ".", "p"), TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Contains("aucune clé", result.Error);
        Assert.False(FallbackAgentRunner.IsExhausted(result.Error));
        Assert.Null(handler.Body);
    }

    [Fact]
    public void A_refused_key_sets_no_model_aside()
    {
        // Real answer of OpenRouter to a wrong key, 2026-12-05.
        var outcome = OpenRouterRunner.Read(HttpStatusCode.Unauthorized, """{"error":{"message":"Missing Authentication header","code":401}}""");

        Assert.Contains("clé refusée", outcome.Error);
        Assert.False(FallbackAgentRunner.IsExhausted(outcome.Error));
        Assert.False(FallbackAgentRunner.IsOverrun(outcome.Error));
    }

    [Fact]
    public async Task The_router_sends_each_model_to_its_tool()
    {
        var antigravity = new Recording();
        var openRouter = new Recording();
        var router = new AgentRouter(antigravity, openRouter);
        var ct = TestContext.Current.CancellationToken;

        await router.RunAsync(new AgentRequest("penseur", new AgentRole("agy", "gemini-4-hydrogen-xhigh", 1, [], 65536), ".", "p"), ct);
        await router.RunAsync(new AgentRequest("penseur", new AgentRole("agy", "openrouter:deepseek/x", 1, [], 65536), ".", "p"), ct);

        Assert.Equal(["gemini-4-hydrogen-xhigh"], antigravity.Models);
        Assert.Equal(["openrouter:deepseek/x"], openRouter.Models);
    }

    /// <summary>Answers every request with the same body, and keeps the last request.</summary>
    private sealed class Answering(string body) : HttpMessageHandler
    {
        public string? Body { get; private set; }

        public string? Authorization { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Body = await request.Content!.ReadAsStringAsync(ct);
            Authorization = request.Headers.Authorization?.ToString();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
        }
    }

    private sealed class Recording : IAgentRunner
    {
        public List<string> Models { get; } = [];

        public Task<AgentResult> RunAsync(AgentRequest request, CancellationToken ct)
        {
            Models.Add(request.Settings.Modele);
            return Task.FromResult(new AgentResult(true, "ok", null, 0, 0));
        }

        public Task<AgentStatus> CheckAsync(CancellationToken ct) => Task.FromResult(new AgentStatus(AgentAvailability.Ready, [], ""));

        public Task GrantAsync(string directory, CancellationToken ct) => Task.CompletedTask;
    }
}
