using Anthropic;
using Anthropic.Helpers.Beta;
using Anthropic.Models.Beta.Messages;
using Microsoft.Extensions.Options;

namespace Grab.Api.Services;

/// <summary>
/// The assistant on Claude, through the Messages API tool runner: the SDK calls the model, runs the tools it asks for
/// (database lookups in this process) and repeats until it answers. Credentials are read the SDK's usual way:
/// ANTHROPIC_API_KEY, or the profile that `ant auth login` saved.
/// </summary>
public sealed class ClaudeAssistantModel(IOptions<AssistantSettings> options) : IAssistantModel
{
    // Created on first use so the API starts without credentials; a missing credential fails the call, not startup.
    // PublicationOnly: a failure is not cached, so signing in later works without a restart.
    private readonly Lazy<AnthropicClient> client = new(() => new AnthropicClient(), LazyThreadSafetyMode.PublicationOnly);

    public string Name => options.Value.Model;

    public async Task<AssistantModelReply> Reply(string system, IReadOnlyList<AssistantTurn> turns, IReadOnlyList<AssistantTool> tools, CancellationToken ct)
    {
        var settings = options.Value;
        var runnable = tools.Select(tool => new BetaRunnableTool
        {
            Name = tool.Name,
            Definition = new BetaTool
            {
                Name = tool.Name,
                Description = tool.Description,
                InputSchema = new InputSchema { Properties = tool.Properties, Required = tool.Required },
            },
            Run = async (use, token) => (BetaToolResultBlockParamContent)await tool.Run(use.Input, token),
        }).ToList();
        var parameters = new MessageCreateParams
        {
            Model = settings.Model,
            MaxTokens = settings.MaxTokens,
            System = system,
            // Thinking is always on for this model; effort sets how much it does.
            OutputConfig = new BetaOutputConfig { Effort = ParseEffort(settings.Effort) },
            // If a safety classifier declines, the API retries on its recommended fallback model in the same call.
            Betas = ["server-side-fallback-2026-07-01"],
            Fallbacks = new Default(),
            Messages = turns.Select(t => t.Role == "user"
                ? (BetaMessageParam)new BetaUserMessageParam { Content = t.Text }
                : new BetaAssistantMessageParam { Content = t.Text }).ToList(),
        };
        var runner = client.Value.Beta.Messages.ToolRunner(parameters, runnable, maxIterations: settings.MaxIterations);
        var final = await runner.RunUntilDoneAsync(ct);
        if (final.StopReason?.Raw() == "refusal") return new("", true);
        var text = string.Join("\n\n", final.Content.Select(b => b.TryPickText(out var t) ? t.Text : null).Where(t => !string.IsNullOrWhiteSpace(t)));
        return new(text, false);
    }

    private static Effort ParseEffort(string value) => value.ToLowerInvariant() switch
    {
        "medium" => Effort.Medium,
        "high" => Effort.High,
        "xhigh" => Effort.Xhigh,
        "max" => Effort.Max,
        _ => Effort.Low,
    };
}
