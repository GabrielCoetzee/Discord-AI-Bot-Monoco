using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using OpenAI;

namespace MonocoBot.Tests.Support;

/// <summary>
/// A fake HTTP transport for the OpenAI client. Captures each outgoing request body and replies
/// with scripted chat completions, so the real Microsoft.Extensions.AI mapping and the
/// function-invocation middleware can be exercised without a live endpoint.
/// </summary>
public sealed class ScriptedChatTransport : HttpMessageHandler
{
    private readonly Queue<string> _responses;

    public ScriptedChatTransport(params string[] responses)
    {
        if (responses.Length == 0)
            throw new ArgumentException("At least one scripted response is required.", nameof(responses));

        _responses = new Queue<string>(responses);
    }

    public List<string> RequestBodies { get; } = [];

    public string Body => RequestBodies.Count == 0 ? "" : RequestBodies[^1];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        // Recorded unconditionally so the request log can never drift out of step with the queue.
        RequestBodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken));

        // Running out is an error rather than a repeat of the last turn: repeating a tool call
        // would loop the middleware until its iteration cap instead of failing here, plainly.
        if (_responses.Count == 0)
            throw new InvalidOperationException(
                $"Request {RequestBodies.Count} had no scripted response; script every turn the test expects.");

        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(_responses.Dequeue(), Encoding.UTF8, "application/json")
        };
    }

    public static IChatClient CreateChatClient(ScriptedChatTransport transport, string model = "gpt-5-mini")
    {
        var openAiClient = new OpenAIClient(new ApiKeyCredential("fake-key"), new OpenAIClientOptions
        {
            Endpoint = new Uri("https://localhost/v1"),
            Transport = new HttpClientPipelineTransport(new HttpClient(transport))
        });

        return new ChatClientBuilder(openAiClient.GetChatClient(model).AsIChatClient())
            .UseFunctionInvocation()
            .Build();
    }

    // Built with the serializer rather than raw JSON strings: brace escaping in interpolated raw
    // literals is easy to get subtly wrong, and a malformed fixture fails in confusing ways.
    public static string Reply(string content = "ok", int promptTokens = 1, int completionTokens = 1)
        => JsonSerializer.Serialize(new
        {
            id = "x",
            @object = "chat.completion",
            created = 1,
            model = "gpt-5-mini",
            choices = new[]
            {
                new
                {
                    index = 0,
                    message = new { role = "assistant", content },
                    finish_reason = "stop"
                }
            },
            usage = Usage(promptTokens, completionTokens)
        });

    public static string ToolCall(string toolName, int promptTokens = 1, int completionTokens = 1)
        => JsonSerializer.Serialize(new
        {
            id = "x",
            @object = "chat.completion",
            created = 1,
            model = "gpt-5-mini",
            choices = new[]
            {
                new
                {
                    index = 0,
                    message = new
                    {
                        role = "assistant",
                        content = (string?)null,
                        tool_calls = new[]
                        {
                            new
                            {
                                id = "call_1",
                                type = "function",
                                function = new { name = toolName, arguments = "{}" }
                            }
                        }
                    },
                    finish_reason = "tool_calls"
                }
            },
            usage = Usage(promptTokens, completionTokens)
        });

    private static object Usage(int promptTokens, int completionTokens)
        => new
        {
            prompt_tokens = promptTokens,
            completion_tokens = completionTokens,
            total_tokens = promptTokens + completionTokens
        };
}
