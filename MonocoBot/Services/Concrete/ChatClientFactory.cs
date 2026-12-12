using System.ClientModel;
using Microsoft.Extensions.AI;
using Microsoft.SemanticKernel;
using MonocoBot.Configuration;
using OpenAI;

namespace MonocoBot.Services;

public static class ChatClientFactory
{
    private static readonly Dictionary<string, Action<IKernelBuilder, BotOptions>> Providers =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["azure"] = AddAzureOpenAi,
            ["ollama"] = AddOllama,
            ["openai"] = AddOpenAi
        };

    public static IChatClient Create(BotOptions options)
    {
        var kernelBuilder = Kernel.CreateBuilder();
        var configureProvider = Providers.GetValueOrDefault(options.AiProvider, AddOpenAi);

        configureProvider(kernelBuilder, options);

        var kernel = kernelBuilder.Build();
        var chatClient = kernel.GetRequiredService<IChatClient>();

        return new ChatClientBuilder(chatClient)
            .UseFunctionInvocation()
            .Build();
    }

    private static void AddAzureOpenAi(IKernelBuilder builder, BotOptions options)
        => builder.AddAzureOpenAIChatClient(
            deploymentName: options.AiModel,
            endpoint: options.AiEndpoint,
            apiKey: options.AiApiKey);

    private static void AddOllama(IKernelBuilder builder, BotOptions options)
    {
        var ollamaClient = new OpenAIClient(
            new ApiKeyCredential("not-needed"),
            new OpenAIClientOptions { Endpoint = new Uri(options.AiEndpoint) });

        builder.AddOpenAIChatClient(options.AiModel, ollamaClient);
    }

    private static void AddOpenAi(IKernelBuilder builder, BotOptions options)
        => builder.AddOpenAIChatClient(options.AiModel, options.AiApiKey);
}
