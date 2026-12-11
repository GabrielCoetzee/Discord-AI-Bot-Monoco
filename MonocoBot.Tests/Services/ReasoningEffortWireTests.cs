using System.ClientModel;
using System.ClientModel.Primitives;
using System.ComponentModel;
using System.Text;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using MonocoBot.Configuration;
using MonocoBot.Services;
using NSubstitute;
using OpenAI;

namespace MonocoBot.Tests.Services;

/// <summary>
/// Drives the real Microsoft.Extensions.AI to OpenAI mapping against a fake transport so the
/// outgoing request body can be inspected. These assertions pin down framework behaviour that
/// cannot be confirmed by reading ChatOptionsFactory alone: reasoning_effort has no
/// Microsoft.Extensions.AI equivalent, so it has to travel via RawRepresentationFactory, and that
/// route must not clobber the tool definitions.
/// </summary>
public class ReasoningEffortWireTests
{
    private const string CannedResponse = """
        {"id":"x","object":"chat.completion","created":1,"model":"gpt-5-mini",
         "choices":[{"index":0,"message":{"role":"assistant","content":"ok"},"finish_reason":"stop"}],
         "usage":{"prompt_tokens":1,"completion_tokens":1,"total_tokens":2}}
        """;

    private sealed class CapturingHandler : HttpMessageHandler
    {
        public string Body { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Content is not null)
                Body = await request.Content.ReadAsStringAsync(cancellationToken);

            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(CannedResponse, Encoding.UTF8, "application/json")
            };
        }
    }

    [Description("A tool used only to prove tool definitions survive RawRepresentationFactory.")]
    private static string SampleTool() => "ok";

    private static (IChatClient Client, CapturingHandler Handler) CreateClient()
    {
        var handler = new CapturingHandler();

        var openAiClient = new OpenAIClient(new ApiKeyCredential("fake-key"), new OpenAIClientOptions
        {
            Endpoint = new Uri("https://localhost/v1"),
            Transport = new HttpClientPipelineTransport(new HttpClient(handler))
        });

        var chatClient = new ChatClientBuilder(openAiClient.GetChatClient("gpt-5-mini").AsIChatClient())
            .UseFunctionInvocation()
            .Build();

        return (chatClient, handler);
    }

    private static ChatOptions CreateOptions(string reasoningEffort, float? temperature = null)
    {
        var registry = Substitute.For<IAiToolRegistry>();
        registry.GetTools().Returns([AIFunctionFactory.Create(SampleTool)]);

        var factory = new ChatOptionsFactory(registry, Options.Create(new BotOptions
        {
            AiReasoningEffort = reasoningEffort,
            AiTemperature = temperature
        }));

        return factory.Create();
    }

    [Fact]
    public async Task ChatOptionsFactory_SendsReasoningEffortToTheWire()
    {
        var (client, handler) = CreateClient();

        await client.GetResponseAsync([new ChatMessage(ChatRole.User, "hello")], CreateOptions("low"));

        Assert.Contains("\"reasoning_effort\":\"low\"", handler.Body);
    }

    [Fact]
    public async Task ChatOptionsFactory_ReasoningEffortDoesNotClobberTools()
    {
        var (client, handler) = CreateClient();

        await client.GetResponseAsync([new ChatMessage(ChatRole.User, "hello")], CreateOptions("low"));

        Assert.Contains("SampleTool", handler.Body);
    }

    [Fact]
    public async Task ChatOptionsFactory_ReasoningEffortSuppressesTemperature()
    {
        var (client, handler) = CreateClient();

        await client.GetResponseAsync([new ChatMessage(ChatRole.User, "hello")], CreateOptions("low", temperature: 0.7f));

        Assert.DoesNotContain("temperature", handler.Body);
    }

    [Fact]
    public async Task ChatOptionsFactory_WithoutReasoningEffort_SendsTemperature()
    {
        var (client, handler) = CreateClient();

        await client.GetResponseAsync([new ChatMessage(ChatRole.User, "hello")], CreateOptions("", temperature: 0.7f));

        Assert.Contains("\"temperature\":0.7", handler.Body);
        Assert.DoesNotContain("reasoning_effort", handler.Body);
    }

    [Fact]
    public async Task ChatOptionsFactory_SendsReasoningEffort_OnTheAzureClientToo()
    {
        var handler = new CapturingHandler();

        var azureClient = new Azure.AI.OpenAI.AzureOpenAIClient(
            new Uri("https://fake.openai.azure.com/"),
            new ApiKeyCredential("fake-key"),
            new Azure.AI.OpenAI.AzureOpenAIClientOptions
            {
                Transport = new HttpClientPipelineTransport(new HttpClient(handler))
            });

        var client = new ChatClientBuilder(azureClient.GetChatClient("gpt-5-mini").AsIChatClient())
            .UseFunctionInvocation()
            .Build();

        await client.GetResponseAsync([new ChatMessage(ChatRole.User, "hello")], CreateOptions("low"));

        Assert.Contains("\"reasoning_effort\":\"low\"", handler.Body);
        Assert.Contains("SampleTool", handler.Body);
    }

    [Fact]
    public async Task AdditionalProperties_AreSilentlyDropped_SoDoNotUseThemForReasoningEffort()
    {
        var (client, handler) = CreateClient();

        await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "hello")],
            new ChatOptions
            {
                AdditionalProperties = new AdditionalPropertiesDictionary { ["reasoning_effort"] = "low" }
            });

        Assert.DoesNotContain("reasoning_effort", handler.Body);
    }
}
