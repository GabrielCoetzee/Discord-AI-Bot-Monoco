using Discord;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MonocoBot.Configuration;
using MonocoBot.Conversation;
using MonocoBot.Guilds;
using MonocoBot.Memory;
using MonocoBot.Replies;
using MonocoBot.Tests.Support;
using NSubstitute;

namespace MonocoBot.Tests.Memory;

/// <summary>
/// The stated invariant is that a private fact never reaches a public channel. Guild-scope entries
/// are written non-private, so these drive the read path with a private guild entry the write path
/// would not produce — the filter has to hold on its own, not because of how the data got there.
/// </summary>
public class MemoryVisibilityTests
{
    private const ulong RequesterId = 1001;
    private const ulong GuildId = 7777;
    private const string GuildSecret = "GUILD-PRIVATE-FACT";
    private const string UserSecret = "USER-PRIVATE-FACT";

    private readonly IMemoryStore _store = Substitute.For<IMemoryStore>();
    private readonly IChannelHistoryProvider _history = Substitute.For<IChannelHistoryProvider>();
    private readonly IGuildDirectory _guilds = Substitute.For<IGuildDirectory>();

    private ConversationBuilder Create()
    {
        var prompt = Substitute.For<ISystemPromptProvider>();
        prompt.GetSystemPrompt().Returns("STABLE PROMPT");

        _history.GetRecentAsync(Arg.Any<IMessageChannel>(), Arg.Any<int>(), Arg.Any<ulong?>(), Arg.Any<CancellationToken>())
            .Returns([]);
        _history.Describe(Arg.Any<IMessage>())
            .Returns(new ChannelMessage(9, RequesterId, "Venom", false, "hello", DateTimeOffset.UtcNow, []));

        _store.GetAsync(MemoryScope.User, RequesterId, Arg.Any<CancellationToken>())
            .Returns(new List<MemoryEntry> { Entry(MemoryScope.User, RequesterId, "Venom", UserSecret, isPrivate: true) });
        _store.GetAsync(MemoryScope.Guild, GuildId, Arg.Any<CancellationToken>())
            .Returns(new List<MemoryEntry> { Entry(MemoryScope.Guild, GuildId, "server", GuildSecret, isPrivate: true) });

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

    private static async Task<string> LiveContextAsync(ConversationBuilder builder, ulong? guildId)
    {
        var context = new MessageContext(RequesterId, "Venom", ChannelId: 500, GuildId: guildId);
        var messages = await builder.BuildAddressedAsync(context, Substitute.For<IMessageChannel>(), Substitute.For<IMessage>());

        return messages.First(m => m.Role == ChatRole.System && m.Text!.Contains("Live context")).Text!;
    }

    [Fact]
    public async Task PublicChannel_DoesNotLeakPrivateGuildScopeFacts()
    {
        var liveContext = await LiveContextAsync(Create(), GuildId);

        Assert.DoesNotContain(GuildSecret, liveContext);
    }

    [Fact]
    public async Task PublicChannel_DoesNotLeakPrivateUserScopeFacts()
    {
        var liveContext = await LiveContextAsync(Create(), GuildId);

        Assert.DoesNotContain(UserSecret, liveContext);
    }

    [Fact]
    public async Task DirectMessage_SurfacesTheSpeakersOwnPrivateFacts()
    {
        var liveContext = await LiveContextAsync(Create(), guildId: null);

        Assert.Contains(UserSecret, liveContext);
        Assert.Contains("in confidence", liveContext);
    }

    [Fact]
    public async Task StableSystemPromptIsSeparateFromLiveContext()
    {
        // Prompt caching depends on the large prompt staying byte-identical across calls.
        var messages = await Create().BuildAddressedAsync(
            new MessageContext(RequesterId, "Venom", 500, GuildId),
            Substitute.For<IMessageChannel>(),
            Substitute.For<IMessage>());

        Assert.Equal("STABLE PROMPT", messages[0].Text);
        Assert.Contains("Live context", messages[1].Text);
    }

    [Fact]
    public async Task MemoryStoreFailureDoesNotBreakTheReply()
    {
        var builder = Create();
        _store.GetAsync(MemoryScope.User, RequesterId, Arg.Any<CancellationToken>())
            .Returns<IReadOnlyList<MemoryEntry>>(_ => throw new InvalidOperationException("not configured"));

        var liveContext = await LiveContextAsync(builder, GuildId);

        // Must still carry the live facts the reply depends on, not merely avoid throwing.
        Assert.Contains("Live context", liveContext);
        Assert.Contains("Speaking with: Venom", liveContext);
        Assert.DoesNotContain("What you remember", liveContext);
    }

    private static MemoryEntry Entry(MemoryScope scope, ulong scopeId, string subject, string fact, bool isPrivate)
        => new(Guid.NewGuid().ToString("n"), scope, scopeId, subject, fact, isPrivate, RequesterId, DateTimeOffset.UtcNow);
}
