namespace CodinGame.Core.Agents;

/// <summary>
/// Sends each call to the tool of its model: a model written <c>openrouter:…</c> goes to
/// OpenRouter, any other to Antigravity. One chain can then mix both, Antigravity first.
/// Login checks and folder rights concern Antigravity only.
/// </summary>
public sealed class AgentRouter(IAgentRunner antigravity, IAgentRunner openRouter) : IAgentRunner
{
    public Task<AgentResult> RunAsync(AgentRequest request, CancellationToken ct) =>
        OpenRouterRunner.Handles(request.Settings.Modele) ? openRouter.RunAsync(request, ct) : antigravity.RunAsync(request, ct);

    public Task<AgentStatus> CheckAsync(CancellationToken ct) => antigravity.CheckAsync(ct);

    public Task GrantAsync(string directory, CancellationToken ct) => antigravity.GrantAsync(directory, ct);
}
