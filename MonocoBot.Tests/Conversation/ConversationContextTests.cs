using Discord;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MonocoBot.Configuration;
using MonocoBot.Conversation;
using MonocoBot.Guilds;
using MonocoBot.Memory;
using MonocoBot.Tests.Support;
using MonocoBot.Turns;
using NSubstitute;

namespace MonocoBot.Tests.Conversation;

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
    private readonly IGuildDirectory _guilds = Substitute.For<IGuildDirectory>();

    /// <summary>
    /// A fixed instant, so the transcript stamp can be checked against the configured zone.
    /// </summary>
    private static readonly DateTimeOffset StampedAt = new(2026, 12, 13, 18, 30, 0, TimeSpan.Zero);

    private ConversationBuilder Create()
    {
        var prompt = Substitute.For<ISystemPromptProvider>();
        prompt.GetSystemPrompt().Returns("STABLE PROMPT");

        _history.GetRecentAsync(Arg.Any<IMessageChannel>(), Arg.Any<int>(), Arg.Any<ulong?>(), Arg.Any<CancellationToken>())
            .Returns(new List<ChannelMessage>
            {
                new(1, RequesterId, "Venom", false, "hey @Duke, look at this", StampedAt,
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
            _guilds,
            new FixedTimeZone(),
            NullLogger<ConversationBuilder>.Instance,
            Options.Create(new BotOptions { ChannelHistoryWindow = 15 }));
    }

    private static MessageContext Context()
        => new(RequesterId, "Venom", ChannelId: 500, GuildId: GuildId);

    /// <remarks>
    /// The guild stubs are built before the outer Returns is configured: NSubstitute treats a
    /// substitute configured inside the argument as the call being configured, and throws.
    /// </remarks>
    private void SharedServers(params (ulong Id, string Name)[] servers)
    {
        var stubs = new List<IGuild>();

        foreach (var (id, name) in servers)
        {
            var guild = Substitute.For<IGuild>();

            guild.Id.Returns(id);
            guild.Name.Returns(name);

            stubs.Add(guild);
        }

        _guilds.GuildsSharedWith(RequesterId).Returns(stubs);
    }

    private static string LiveContext(List<ChatMessage> messages)
        => messages.First(m => m.Role == ChatRole.System && m.Text!.Contains("Live context")).Text!;

    private async Task<List<ChatMessage>> AddressedAsync()
        => await Create().BuildAddressedAsync(Context(), Substitute.For<IMessageChannel>(), Substitute.For<IMessage>());

    private async Task<List<ChatMessage>> AmbientAsync()
        => await Create().BuildAmbientAsync(Context(), Substitute.For<IMessageChannel>(), Substitute.For<IMessage>());

    private async Task<string> AddressedFromDirectMessageAsync()
    {
        var context = new MessageContext(RequesterId, "Venom", ChannelId: 500, GuildId: null);

        return LiveContext(await Create().BuildAddressedAsync(
            context, Substitute.For<IMessageChannel>(), Substitute.For<IMessage>()));
    }

    /// <summary>
    /// In a DM, <c>ReadWebPage</c> opens only the links the turn admitted: those the people here wrote, never
    /// one the bot wrote, since the model wrote it and could have put anything in it.
    /// </summary>
    [Fact]
    public async Task LinksThePeopleHereWroteAreAdmittedAndTheBotsAreNot()
    {
        var builder = Create();
        var context = new MessageContext(RequesterId, "Venom", ChannelId: 500, GuildId: null);

        _history.GetRecentAsync(Arg.Any<IMessageChannel>(), Arg.Any<int>(), Arg.Any<ulong?>(), Arg.Any<CancellationToken>())
            .Returns(new List<ChannelMessage>
            {
                new(1, RequesterId, "Venom", false, "what do you make of https://example.com/mine?", StampedAt, []),
                new(2, 99, "Monoco", true, "Try https://example.com/written-by-the-model", StampedAt, [])
            });

        _history.Describe(Arg.Any<IMessage>())
            .Returns(new ChannelMessage(3, RequesterId, "Venom", false, "and https://example.com/just-now", StampedAt, []));

        await builder.BuildAddressedAsync(context, Substitute.For<IMessageChannel>(), Substitute.For<IMessage>());

        Assert.True(context.Links.Allows("https://example.com/mine"));
        Assert.True(context.Links.Allows("https://example.com/just-now"));
        Assert.False(context.Links.Allows("https://example.com/written-by-the-model"));
    }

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

    /// <summary>
    /// Asked from a direct message to speak in another server, the bot answered that its paws
    /// were bound to this hall — twice, with prose in this very context block already telling it
    /// otherwise. The servers are named here so the claim becomes a fact to read rather than an
    /// assurance to skip.
    /// </summary>
    [Fact]
    public async Task AddressedTurn_NamesTheServersTheRequesterSharesWithTheBot()
    {
        SharedServers((4242, "The Side Quest"));

        var liveContext = LiveContext(await AddressedAsync());

        // Asserted positively as well as by name: three other tests check only that the heading
        // is absent, and a rename would leave every one of them passing vacuously.
        Assert.Contains("## Servers you can reach", liveContext);
        Assert.Contains("The Side Quest", liveContext);
    }

    /// <summary>
    /// The setting the bug was reported in, and the one with no guild to resolve anything from.
    /// Gating the section on a guild channel, or marking a server "where you are now" when there
    /// is no server to be in, would both pass every other test here.
    /// </summary>
    [Fact]
    public async Task InADirectMessage_TheServersAreStillNamed()
    {
        SharedServers((4242, "The Side Quest"));

        var liveContext = await AddressedFromDirectMessageAsync();

        Assert.Contains("The Side Quest", liveContext);
        Assert.DoesNotContain("where you are now", liveContext);
    }

    /// <summary>
    /// The guard above catches a cache that resolved nothing. A cache that resolved only some of
    /// the guilds renders a confident list with a real server missing, which is the same reach
    /// lie with data behind it — so the list must say on its face that it is not exhaustive.
    /// </summary>
    [Fact]
    public async Task Reach_DoesNotPresentItselfAsACompleteCensus()
    {
        SharedServers((4242, "The Side Quest"));

        var liveContext = LiveContext(await AddressedAsync());

        Assert.Contains("not a complete census", liveContext);
    }

    [Fact]
    public async Task Reach_MarksTheServerTheConversationIsAlreadyIn()
    {
        SharedServers((GuildId, "This Hall"), (4242, "The Side Quest"));

        var liveContext = LiveContext(await AddressedAsync());

        Assert.Contains("This Hall — where you are now", liveContext);
        Assert.DoesNotContain("The Side Quest — where you are now", liveContext);
    }

    /// <summary>
    /// Withheld for the reason FindChannel is: it lists one person's servers on a turn that
    /// person did not ask for, keyed on whoever merely spoke last.
    /// </summary>
    [Fact]
    public async Task AmbientTurn_IsToldNothingOfWhereItCouldReach()
    {
        SharedServers((4242, "The Side Quest"));

        var liveContext = LiveContext(await AmbientAsync());

        Assert.DoesNotContain("The Side Quest", liveContext);
        Assert.DoesNotContain("Servers you can reach", liveContext);
    }

    /// <summary>
    /// The member cache fills asynchronously after GUILD_CREATE, so nothing resolving may mean
    /// the cache is cold rather than that the requester shares no server. An empty list would
    /// state, as fact, the very limit this section exists to disprove.
    /// </summary>
    [Fact]
    public async Task Reach_WhenNothingResolves_SaysNothingRatherThanNowhere()
    {
        SharedServers();

        var liveContext = LiveContext(await AddressedAsync());

        Assert.DoesNotContain("Servers you can reach", liveContext);
    }

    [Fact]
    public async Task StablePromptStaysSeparateFromLiveContext()
    {
        var messages = await AmbientAsync();

        Assert.Equal("STABLE PROMPT", messages[0].Text);
        Assert.Contains("Live context", messages[1].Text);
    }

    /// <summary>
    /// Transcript stamps are in the same zone as the clock at the top of the prompt.
    /// </summary>
    /// <remarks>
    /// Two clocks in one prompt is worse than one wrong clock: "remind me an hour after his last
    /// message" straddles both, and at low reasoning effort either may win. The live-context line
    /// and every line it describes have to agree.
    /// </remarks>
    [Fact]
    public async Task TheTranscriptIsStampedInTheConfiguredZone()
    {
        var messages = await AddressedAsync();

        // 18:30Z is 20:30 where the bot reckons it is; stamping it 18:30 would contradict the clock.
        Assert.Contains(messages, m => m.Text?.Contains("2026-12-13 20:30") == true);
        Assert.DoesNotContain(messages, m => m.Text?.Contains("UTC") == true);
    }
}
