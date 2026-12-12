using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using MonocoBot.Configuration;
using OpenAI.Chat;

namespace MonocoBot.Services;

public class ChatOptionsFactory : IChatOptionsFactory
{
    private readonly IAiToolRegistry _toolRegistry;
    private readonly BotOptions _options;

    public ChatOptionsFactory(IAiToolRegistry toolRegistry, IOptions<BotOptions> options)
    {
        _toolRegistry = toolRegistry;
        _options = options.Value;
    }

    public ChatOptions Create() => Build(_toolRegistry.GetTools());

    public ChatOptions CreateAmbient() => Build(_toolRegistry.GetAmbientTools());

    private ChatOptions Build(IReadOnlyList<AITool> tools)
    {
        var chatOptions = new ChatOptions
        {
            Tools = [.. tools],
            Temperature = _options.AiTemperature
        };

        // Reasoning models (gpt-5-mini and the o-series) reject Temperature outright and take
        // reasoning_effort in its place, so only one of the two is ever sent.
        if (string.IsNullOrWhiteSpace(_options.AiReasoningEffort))
            return chatOptions;

        chatOptions.Temperature = null;

        // reasoning_effort has no Microsoft.Extensions.AI equivalent, and values placed in
        // AdditionalProperties are silently dropped rather than forwarded — verified in
        // ReasoningEffortWireTests. Supplying the provider's own options object is the only
        // route that reaches the wire.
        //
        // OPENAI001: ReasoningEffortLevel is still an evaluation-only API. Suppressed here alone
        // so the experimental surface stays contained to this one assignment; the wire tests fail
        // loudly if a future SDK changes the behaviour.
#pragma warning disable OPENAI001
        chatOptions.RawRepresentationFactory = _ => new ChatCompletionOptions
        {
            ReasoningEffortLevel = new ChatReasoningEffortLevel(_options.AiReasoningEffort)
        };
#pragma warning restore OPENAI001

        return chatOptions;
    }
}
