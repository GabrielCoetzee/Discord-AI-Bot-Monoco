using System.ClientModel;
using System.ClientModel.Primitives;
using System.ComponentModel;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using MonocoBot.Configuration;
using MonocoBot.Services;
using MonocoBot.Tests.Support;
using NSubstitute;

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
    [Description("A tool used only to prove tool definitions survive RawRepresentationFactory.")]
    private static string SampleTool() => "ok";

    [Description("Stands in for a tool an unprompted turn is not allowed to reach.")]
    private static string WithheldTool() => "ok";

    private static (IChatClient Client, ScriptedChatTransport Transport) CreateClient()
    {
        var transport = new ScriptedChatTransport(ScriptedChatTransport.Reply());

        return (ScriptedChatTransport.CreateChatClient(transport), transport);
    }

    private static ChatOptions CreateOptions(string reasoningEffort, float? temperature = null)
        => Factory(reasoningEffort, temperature).Create();

    private static ChatOptionsFactory Factory(string reasoningEffort, float? temperature = null)
    {
        var registry = Substitute.For<IAiToolRegistry>();
        // Deliberately different: stubbing both with the same function made the ambient
        // assertion below unable to tell the two sets apart.
        registry.GetTools().Returns([AIFunctionFactory.Create(SampleTool), AIFunctionFactory.Create(WithheldTool)]);
        registry.GetAmbientTools().Returns([AIFunctionFactory.Create(SampleTool)]);

        return new ChatOptionsFactory(registry, Options.Create(new BotOptions
        {
            AiReasoningEffort = reasoningEffort,
            AiTemperature = temperature
        }));
    }

    /// <summary>
    /// There are two routes to the wire now. An unprompted turn builds its own ChatOptions, and
    /// if that path ever grows its own construction these tests would not notice the regression
    /// they exist to catch.
    /// </summary>
    [Fact]
    public async Task AmbientOptions_AlsoSendReasoningEffortToTheWire()
    {
        var (client, transport) = CreateClient();

        await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "hello")],
            Factory("low").CreateAmbient());

        Assert.Contains("\"reasoning_effort\":\"low\"", transport.Body);
    }

    [Fact]
    public async Task AmbientOptions_SendTheRestrictedToolSetToTheWire()
    {
        var (client, transport) = CreateClient();

        await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "hello")],
            Factory("low").CreateAmbient());

        Assert.Contains("SampleTool", transport.Body);
        Assert.DoesNotContain("WithheldTool", transport.Body);
    }

    [Fact]
    public async Task ChatOptionsFactory_SendsReasoningEffortToTheWire()
    {
        var (client, transport) = CreateClient();

        await client.GetResponseAsync([new ChatMessage(ChatRole.User, "hello")], CreateOptions("low"));

        Assert.Contains("\"reasoning_effort\":\"low\"", transport.Body);
    }

    [Fact]
    public async Task ChatOptionsFactory_ReasoningEffortDoesNotClobberTools()
    {
        var (client, transport) = CreateClient();

        await client.GetResponseAsync([new ChatMessage(ChatRole.User, "hello")], CreateOptions("low"));

        Assert.Contains("SampleTool", transport.Body);
    }

    [Fact]
    public async Task ChatOptionsFactory_ReasoningEffortSuppressesTemperature()
    {
        var (client, transport) = CreateClient();

        await client.GetResponseAsync([new ChatMessage(ChatRole.User, "hello")], CreateOptions("low", temperature: 0.7f));

        Assert.DoesNotContain("temperature", transport.Body);
    }

    [Fact]
    public async Task ChatOptionsFactory_WithoutReasoningEffort_SendsTemperature()
    {
        var (client, transport) = CreateClient();

        await client.GetResponseAsync([new ChatMessage(ChatRole.User, "hello")], CreateOptions("", temperature: 0.7f));

        Assert.Contains("\"temperature\":0.7", transport.Body);
        Assert.DoesNotContain("reasoning_effort", transport.Body);
    }

    [Fact]
    public async Task ChatOptionsFactory_SendsReasoningEffort_OnTheAzureClientToo()
    {
        var transport = new ScriptedChatTransport(ScriptedChatTransport.Reply());

        var azureClient = new Azure.AI.OpenAI.AzureOpenAIClient(
            new Uri("https://fake.openai.azure.com/"),
            new ApiKeyCredential("fake-key"),
            new Azure.AI.OpenAI.AzureOpenAIClientOptions
            {
                Transport = new HttpClientPipelineTransport(new HttpClient(transport))
            });

        var client = new ChatClientBuilder(azureClient.GetChatClient("gpt-5-mini").AsIChatClient())
            .UseFunctionInvocation()
            .Build();

        await client.GetResponseAsync([new ChatMessage(ChatRole.User, "hello")], CreateOptions("low"));

        Assert.Contains("\"reasoning_effort\":\"low\"", transport.Body);
        Assert.Contains("SampleTool", transport.Body);
    }

    [Fact]
    public async Task AdditionalProperties_AreSilentlyDropped_SoDoNotUseThemForReasoningEffort()
    {
        var (client, transport) = CreateClient();

        await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "hello")],
            new ChatOptions
            {
                AdditionalProperties = new AdditionalPropertiesDictionary { ["reasoning_effort"] = "low" }
            });

        Assert.DoesNotContain("reasoning_effort", transport.Body);
    }
}
