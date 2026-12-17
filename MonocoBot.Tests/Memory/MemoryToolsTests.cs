using MonocoBot.Guilds;
using MonocoBot.Memory;
using MonocoBot.Turns;
using NSubstitute;
using MonocoBot.Tests.Support;

namespace MonocoBot.Tests.Memory;

public class MemoryToolsTests
{
    private const ulong RequesterId = 1001;
    private const ulong GuildId = 7777;
    private const ulong OtherUserId = 2002;

    private readonly IMemoryStore _store = Substitute.For<IMemoryStore>();
    private readonly IUserResolver _userResolver = Substitute.For<IUserResolver>();
    private readonly MessageContextAccessor _contextAccessor = new();
    private readonly MemoryTools _tools;

    public MemoryToolsTests()
    {
        _store.AddAsync(Arg.Any<MemoryEntry>(), Arg.Any<CancellationToken>())
            .Returns(new MemoryWriteResult(true, null));

        _tools = new MemoryTools(_store, _contextAccessor, _userResolver, new FixedTimeZone());
    }

    private void InDirectMessage() => _contextAccessor.Current = new MessageContext(RequesterId, "Venom", 500, null);

    private void InGuildChannel() => _contextAccessor.Current = new MessageContext(RequesterId, "Venom", 500, GuildId);

    private void Unprompted() => _contextAccessor.Current = new MessageContext(RequesterId, "Venom", 500, GuildId, IsUnprompted: true);

    /// <summary>
    /// An unprompted turn has no requester — the context names whoever merely happened to speak
    /// last. Nothing of theirs was offered, so nothing is kept. Enforced here as well as by
    /// withholding the tool, so the rule does not rest on which tool set a caller passed.
    /// </summary>
    [Fact]
    public async Task Remember_OnAnUnpromptedTurn_WritesNothing()
    {
        Unprompted();

        var result = await _tools.Remember("Duke", "never pays his share");

        await _store.DidNotReceive().AddAsync(Arg.Any<MemoryEntry>(), Arg.Any<CancellationToken>());
        Assert.StartsWith("Refused:", result);
    }

    [Fact]
    public async Task Remember_WhenAsked_StillGoesToTheSpeakersOwnScope()
    {
        InGuildChannel();
        MemoryEntry? captured = null;
        _store.AddAsync(Arg.Do<MemoryEntry>(e => captured = e), Arg.Any<CancellationToken>())
            .Returns(new MemoryWriteResult(true, null));

        await _tools.Remember("Venom", "plays Expedition 33");

        Assert.NotNull(captured);
        Assert.Equal(MemoryScope.User, captured!.Scope);
        Assert.Equal(RequesterId, captured.ScopeId);
    }

    [Fact]
    public async Task Remember_InDirectMessage_MarksFactPrivate()
    {
        InDirectMessage();
        MemoryEntry? captured = null;
        _store.AddAsync(Arg.Do<MemoryEntry>(e => captured = e), Arg.Any<CancellationToken>())
            .Returns(new MemoryWriteResult(true, null));

        await _tools.Remember("Venom", "is job hunting");

        Assert.NotNull(captured);
        Assert.True(captured!.IsPrivate);
    }

    [Fact]
    public async Task Remember_InGuildChannel_DoesNotMarkFactPrivate()
    {
        InGuildChannel();
        MemoryEntry? captured = null;
        _store.AddAsync(Arg.Do<MemoryEntry>(e => captured = e), Arg.Any<CancellationToken>())
            .Returns(new MemoryWriteResult(true, null));

        await _tools.Remember("Venom", "plays Counter-Strike 2");

        Assert.NotNull(captured);
        Assert.False(captured!.IsPrivate);
    }

    [Fact]
    public async Task Remember_SharedWithServer_StoresUnderGuildScope()
    {
        InGuildChannel();
        MemoryEntry? captured = null;
        _store.AddAsync(Arg.Do<MemoryEntry>(e => captured = e), Arg.Any<CancellationToken>())
            .Returns(new MemoryWriteResult(true, null));

        await _tools.Remember("the server", "game night is Friday", sharedWithServer: true);

        Assert.NotNull(captured);
        Assert.Equal(MemoryScope.Guild, captured!.Scope);
        Assert.Equal(GuildId, captured.ScopeId);
        Assert.False(captured.IsPrivate);
    }

    [Fact]
    public async Task Remember_SharedWithServerInDirectMessage_FallsBackToPrivateUserScope()
    {
        InDirectMessage();
        MemoryEntry? captured = null;
        _store.AddAsync(Arg.Do<MemoryEntry>(e => captured = e), Arg.Any<CancellationToken>())
            .Returns(new MemoryWriteResult(true, null));

        await _tools.Remember("the server", "game night is Friday", sharedWithServer: true);

        Assert.NotNull(captured);
        Assert.Equal(MemoryScope.User, captured!.Scope);
        Assert.Equal(RequesterId, captured.ScopeId);
        Assert.True(captured.IsPrivate);
    }

    [Fact]
    public async Task Recall_AnotherUser_HidesTheirPrivateFacts()
    {
        InGuildChannel();
        _userResolver.FindCandidates(RequesterId, "Duke")
            .Returns([new ResolvedUser(OtherUserId, "Duke", "duke", GuildId, "Test Server")]);
        _store.GetAsync(MemoryScope.User, OtherUserId, Arg.Any<CancellationToken>())
            .Returns(new List<MemoryEntry>
            {
                Entry(OtherUserId, "Duke", "plays Counter-Strike 2", isPrivate: false),
                Entry(OtherUserId, "Duke", "is moving house in secret", isPrivate: true)
            });

        var result = await _tools.Recall("Duke");

        Assert.Contains("plays Counter-Strike 2", result);
        Assert.DoesNotContain("moving house", result);
    }

    [Fact]
    public async Task Recall_SelfInDirectMessage_IncludesPrivateFacts()
    {
        InDirectMessage();
        _store.GetAsync(MemoryScope.User, RequesterId, Arg.Any<CancellationToken>())
            .Returns(new List<MemoryEntry>
            {
                Entry(RequesterId, "Venom", "is job hunting", isPrivate: true)
            });

        var result = await _tools.Recall("Venom");

        Assert.Contains("is job hunting", result);
    }

    /// <remarks>
    /// Recorded in UTC and read in the bot's zone: a fact kept at 23:30 UTC was kept after midnight in
    /// Johannesburg, and the UTC date put it a day early.
    /// </remarks>
    [Fact]
    public async Task Recall_DatesEachFactInTheBotsZone()
    {
        InGuildChannel();
        _store.GetAsync(MemoryScope.User, RequesterId, Arg.Any<CancellationToken>())
            .Returns(new List<MemoryEntry>
            {
                Entry(RequesterId, "Venom", "plays Expedition 33", isPrivate: false)
                    with { RecordedAt = new DateTimeOffset(2026, 12, 13, 23, 30, 0, TimeSpan.Zero) }
            });

        var result = await _tools.Recall("Venom");

        Assert.Contains("(recorded 2026-12-14)", result);
    }

    [Fact]
    public async Task Recall_SelfInGuildChannel_HidesOwnPrivateFacts()
    {
        InGuildChannel();
        _store.GetAsync(MemoryScope.User, RequesterId, Arg.Any<CancellationToken>())
            .Returns(new List<MemoryEntry>
            {
                Entry(RequesterId, "Venom", "is job hunting", isPrivate: true)
            });

        var result = await _tools.Recall("Venom");

        Assert.DoesNotContain("is job hunting", result);
    }

    [Fact]
    public async Task Forget_NoMatches_SaysNothingMatched()
    {
        InGuildChannel();
        _store.RemoveAsync(Arg.Any<MemoryScope>(), Arg.Any<ulong>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(0);

        var result = await _tools.Forget("something unknown");

        Assert.Contains("Nothing remembered matches", result);
    }

    [Fact]
    public async Task Remember_RejectedDuplicate_DoesNotClaimToHaveStoredIt()
    {
        InGuildChannel();
        _store.AddAsync(Arg.Any<MemoryEntry>(), Arg.Any<CancellationToken>())
            .Returns(new MemoryWriteResult(Stored: false, EvictedFact: null));

        var result = await _tools.Remember("Venom", "plays Counter-Strike 2");

        Assert.Contains("Already remembered", result);
        Assert.DoesNotContain("Committed to", result);
    }

    [Fact]
    public async Task Recall_Server_HidesPrivateGuildScopeEntries()
    {
        InGuildChannel();
        _store.GetAsync(MemoryScope.Guild, GuildId, Arg.Any<CancellationToken>())
            .Returns(new List<MemoryEntry>
            {
                new(Guid.NewGuid().ToString("n"), MemoryScope.Guild, GuildId, "server", "game night is Friday", false, RequesterId, DateTimeOffset.UtcNow),
                new(Guid.NewGuid().ToString("n"), MemoryScope.Guild, GuildId, "server", "GUILD-PRIVATE-FACT", true, RequesterId, DateTimeOffset.UtcNow)
            });

        var result = await _tools.Recall("server");

        Assert.Contains("game night is Friday", result);
        Assert.DoesNotContain("GUILD-PRIVATE-FACT", result);
    }

    [Fact]
    public async Task Recall_UnconfiguredStore_ReportsFailureInsteadOfThrowing()
    {
        InGuildChannel();
        var tools = new MemoryTools(new UnconfiguredMemoryStore(), _contextAccessor, _userResolver, new FixedTimeZone());

        var result = await tools.Recall("Venom");

        Assert.Contains("not configured", result);
    }

    [Fact]
    public async Task Remember_UnconfiguredStore_ReportsFailureInsteadOfThrowing()
    {
        InGuildChannel();
        var tools = new MemoryTools(new UnconfiguredMemoryStore(), _contextAccessor, _userResolver, new FixedTimeZone());

        var result = await tools.Remember("Venom", "plays Counter-Strike 2");

        Assert.Contains("not configured", result);
    }

    private static MemoryEntry Entry(ulong scopeId, string subject, string fact, bool isPrivate)
        => new(Guid.NewGuid().ToString("n"), MemoryScope.User, scopeId, subject, fact, isPrivate, scopeId, DateTimeOffset.UtcNow);
}
