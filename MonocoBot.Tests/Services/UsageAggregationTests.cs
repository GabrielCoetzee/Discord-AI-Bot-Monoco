using System.ComponentModel;
using Microsoft.Extensions.AI;
using MonocoBot.Configuration;
using MonocoBot.Services;
using MonocoBot.Tests.Support;

namespace MonocoBot.Tests.Services;

/// <summary>
/// Pins down how usage is reported when a reply takes several model round-trips, which decides how
/// the logged numbers must be read. A tool call means the whole prompt is sent again, so if usage
/// were only the final call's, the logs would understate real consumption by roughly half on every
/// tool-using reply — and cost estimates built on them would be wrong in the same direction.
/// </summary>
public class UsageAggregationTests
{
    [Description("A tool that exists only so the middleware performs a second round-trip.")]
    private static string Ping() => "pong";

    private static ChatOptions WithTool()
        => new() { Tools = [AIFunctionFactory.Create(Ping)] };

    [Fact]
    public async Task Usage_IsSummedAcrossToolRoundTrips()
    {
        var transport = new ScriptedChatTransport(
            ScriptedChatTransport.ToolCall(nameof(Ping), promptTokens: 1000, completionTokens: 50),
            ScriptedChatTransport.Reply("done", promptTokens: 1200, completionTokens: 80));

        var client = ScriptedChatTransport.CreateChatClient(transport);

        var response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "hello")], WithTool());

        Assert.Equal(2, transport.RequestBodies.Count);
        Assert.NotNull(response.Usage);
        Assert.Equal(2200, response.Usage!.InputTokenCount);
        Assert.Equal(130, response.Usage.OutputTokenCount);
    }

    [Fact]
    public void ProductionPipelineIncludesAFunctionInvokingClient()
    {
        // Usage is only summed when a function-invoking client sits in the chain, so this asserts
        // that structure holds for the client production actually builds. It would fail if the
        // factory were changed to hand back a bare provider client.
        //
        // What it deliberately does NOT claim: that ChatClientFactory's own UseFunctionInvocation
        // call is what provides it. Semantic Kernel's provider registration already contributes a
        // KernelFunctionInvokingChatClient, so this passes with that call removed — measured, not
        // assumed. Proving which layer does the work needs a transport injected through the
        // factory, which it has no seam for.
        var client = ChatClientFactory.Create(new BotOptions
        {
            AiProvider = "openai",
            AiModel = "gpt-5-mini",
            AiApiKey = "fake-key"
        });

        Assert.NotNull(client.GetService(typeof(FunctionInvokingChatClient)));
    }

    [Fact]
    public async Task Usage_SingleRoundTripReportsThatCallAlone()
    {
        var transport = new ScriptedChatTransport(
            ScriptedChatTransport.Reply("done", promptTokens: 1200, completionTokens: 80));

        var client = ScriptedChatTransport.CreateChatClient(transport);

        var response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "hello")], WithTool());

        Assert.Single(transport.RequestBodies);
        Assert.Equal(1200, response.Usage!.InputTokenCount);
        Assert.Equal(80, response.Usage.OutputTokenCount);
    }
}
