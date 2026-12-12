using Discord;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MonocoBot.Configuration;
using MonocoBot.Models;
using MonocoBot.Models.Memory;
using MonocoBot.Services;
using MonocoBot.Tests.Support;
using NSubstitute;

namespace MonocoBot.Tests.Services;

/// <summary>
/// Mention syntax reaches the model through live context and nowhere else. Anything written into
/// the transcript is replayed to it as its own prior words and comes back imitated, which is how
/// "@venom2409 (Discord mention: &lt;@id&gt;)" ended up in its answers.
/// </summary>
public class ConversationContextTests
{
    private const ulong RequesterId = 1001;
    private const ulong DukeId = 2002;
    private const ulong GuildId = 7777;

    private readonly IMemoryStore _store = Substitute.For<IMemoryStore>();
    private readonly IChannelHistoryProvider _history = Substitute.For<IChannelHistoryProvider>();

    private ConversationBuilder Create()
    {
        var prompt = Substitute.For<ISystemPromptProvider>();
        prompt.GetSystemPrompt().Returns("STABLE PROMPT");

        _history.GetRecentAsync(Arg.Any<IMessageChannel>(), Arg.Any<int>(), Arg.Any<ulong?>(), Arg.Any<CancellationToken>())
            .Returns(new List<ChannelMessage>
            {
                new(1, RequesterId, "Venom", false, "hey @Duke, look at this", DateTimeOffset.UtcNow,
                    [new ChannelParticipant(DukeId, "Duke")]),
                new(2, 99, "Monoco", true, "Owowow! A fine sight.", DateTimeOffset.UtcNow, [])
            });

        _history.Describe(Arg.Any<IMessage>())
            .Returns(new ChannelMessage(3, RequesterId, "Venom", false, "and another", DateTimeOffset.UtcNow, []));

        _store.GetAsync(Arg.Any<MemoryScope>(), Arg.Any<ulong>(), Arg.Any<CancellationToken>())
            .Returns(new List<MemoryEntry>());

        return new ConversationBuilder(
            prompt,
            _history,
            _store,
            new StubImageLoader(),
            NullLogger<ConversationBuilder>.Instance,
            Options.Create(new BotOptions { ChannelHistoryWindow = 15 }));
    }

    private static MessageContext Context()
        => new(RequesterId, "Venom", ChannelId: 500, GuildId: GuildId);

    private static string LiveContext(List<ChatMessage> messages)
        => messages.First(m => m.Role == ChatRole.System && m.Text!.Contains("Live context")).Text!;

    private async Task<List<ChatMessage>> AddressedAsync()
        => await Create().BuildAddressedAsync(Context(), Substitute.For<IMessageChannel>(), Substitute.For<IMessage>());

    private async Task<List<ChatMessage>> AmbientAsync()
        => await Create().BuildAmbientAsync(Context(), Substitute.For<IMessageChannel>(), Substitute.For<IMessage>());

    [Fact]
    public async Task Roster_ListsEveryoneSeenWithTheirMentionSyntax()
    {
        var liveContext = LiveContext(await AddressedAsync());

        Assert.Contains($"Venom — <@{RequesterId}>", liveContext);
        Assert.Contains($"Duke — <@{DukeId}>", liveContext);
    }

    [Fact]
    public async Task Roster_IncludesSomeoneOnlyEverMentioned()
    {
        var liveContext = LiveContext(await AddressedAsync());

        Assert.Contains("Duke", liveContext);
    }

    /// <summary>
    /// The author prefix used to carry "| Mention: &lt;@id&gt;", which put mention syntax in front
    /// of the model as part of a transcript line. It must stay out of the transcript entirely.
    /// </summary>
    [Fact]
    public async Task Transcript_CarriesNoMentionSyntax()
    {
        var messages = await AddressedAsync();

        foreach (var message in messages.Where(m => m.Role != ChatRole.System))
            Assert.DoesNotContain("<@", message.Text);
    }

    [Fact]
    public async Task OwnMessages_AreReplayedAsAssistantTurns()
    {
        var messages = await AddressedAsync();

        Assert.Contains(messages, m => m.Role == ChatRole.Assistant && m.Text == "Owowow! A fine sight.");
    }

    [Fact]
    public async Task AmbientTurn_IsToldItMayStaySilent()
    {
        var liveContext = LiveContext(await AmbientAsync());

        Assert.Contains(MonocoBot.Constants.SilenceSentinel, liveContext);
        Assert.Contains("Nobody addressed you", liveContext);
    }

    /// <summary>
    /// Someone who asked a question is owed an answer, so the sentinel must never be offered on an
    /// addressed turn — it would give the model a licence to ignore them.
    /// </summary>
    [Fact]
    public async Task AddressedTurn_IsNeverOfferedSilence()
    {
        var liveContext = LiveContext(await AddressedAsync());

        Assert.DoesNotContain(MonocoBot.Constants.SilenceSentinel, liveContext);
        Assert.DoesNotContain("Nobody addressed you", liveContext);
    }

    [Fact]
    public async Task StablePromptStaysSeparateFromLiveContext()
    {
        var messages = await AmbientAsync();

        Assert.Equal("STABLE PROMPT", messages[0].Text);
        Assert.Contains("Live context", messages[1].Text);
    }
}
