using Discord;
using MonocoBot.Services;
using NSubstitute;

namespace MonocoBot.Tests.Services;

/// <summary>
/// The permission filter here decides which channel names are disclosed, so it is the reason the
/// resolver depends on <see cref="IGuildDirectory"/> rather than the socket client.
/// </summary>
/// <remarks>
/// A channel name is itself information: a private #moderators must not surface through a lookup
/// even though posting to it would be refused further down.
/// </remarks>
public class ChannelResolverTests
{
    private const ulong RequesterId = 100;
    private const ulong SideQuestId = 1;
    private const ulong OtherGuildId = 2;

    private readonly IGuildDirectory _directory = Substitute.For<IGuildDirectory>();

    private static IGuild Guild(ulong id, string name, ulong? systemChannelId = null)
    {
        var guild = Substitute.For<IGuild>();

        guild.Id.Returns(id);
        guild.Name.Returns(name);
        guild.SystemChannelId.Returns(systemChannelId);

        return guild;
    }

    private static ITextChannel Text(ulong id, string name, IGuild guild, int position = 0)
    {
        var channel = Substitute.For<ITextChannel>();

        channel.Id.Returns(id);
        channel.Name.Returns(name);
        channel.Guild.Returns(guild);
        channel.Position.Returns(position);

        return channel;
    }

    private void Cache(IGuildUser requester, params IGuildChannel[] channels)
    {
        _directory.ChannelsSharingGuildsWith(RequesterId).Returns(channels);

        foreach (var guildId in channels.Select(c => c.Guild.Id).Distinct())
            _directory.MemberOf(guildId, RequesterId).Returns(requester);
    }

    private static IGuildUser Allowing(params IGuildChannel[] open)
    {
        var requester = Substitute.For<IGuildUser>();

        foreach (var channel in open)
            requester.GetPermissions(channel).Returns(new ChannelPermissions(viewChannel: true, sendMessages: true));

        return requester;
    }

    private DiscordChannelResolver Resolver() => new(_directory);

    [Fact]
    public void ChannelTheRequesterCannotView_IsNotDisclosed()
    {
        var guild = Guild(SideQuestId, "The Side Quest");
        var open = Text(10, "general", guild);
        var hidden = Text(11, "moderators", guild);

        // View denied by an overwrite while Send Messages stays granted at role level: the real
        // shape of a hidden channel, and the only one that fails if the ViewChannel half of the
        // check is dropped.
        var requester = Allowing(open);
        requester.GetPermissions(hidden).Returns(new ChannelPermissions(viewChannel: false, sendMessages: true));

        Cache(requester, open, hidden);

        var found = Resolver().FindCandidates(RequesterId, null, "side quest");

        Assert.Equal(["general"], found.Candidates.Select(c => c.Name));
    }

    [Fact]
    public void ChannelTheRequesterCanReadButNotPostIn_IsNotDisclosed()
    {
        var guild = Guild(SideQuestId, "The Side Quest");
        var open = Text(10, "general", guild);
        var readOnly = Text(11, "rules", guild);

        var requester = Allowing(open);
        requester.GetPermissions(readOnly).Returns(new ChannelPermissions(viewChannel: true, sendMessages: false));

        Cache(requester, open, readOnly);

        var found = Resolver().FindCandidates(RequesterId, null, "side quest");

        Assert.Equal(["general"], found.Candidates.Select(c => c.Name));
    }

    /// <summary>
    /// A name that simply matched nothing is a different answer from one that could not be
    /// matched at all; the tool reports them differently and must be able to tell.
    /// </summary>
    [Fact]
    public void AMatchableNameThatFindsNothingIsNotReportedAsUnmatchable()
    {
        var guild = Guild(SideQuestId, "The Side Quest");
        var channel = Text(10, "general", guild);

        Cache(Allowing(channel), channel);

        var found = Resolver().FindCandidates(RequesterId, "nothing-like-this", null);

        Assert.Empty(found.Candidates);
        Assert.False(found.NameWasUnmatchable);
    }

    /// <summary>
    /// Two guilds can each hold a channel at the same position, so without the name tie-break the
    /// order of a cross-server result is arbitrary.
    /// </summary>
    [Fact]
    public void EquallyRankedChannelsAtTheSamePositionAreOrderedByName()
    {
        var sideQuest = Guild(SideQuestId, "The Side Quest");
        var elsewhere = Guild(OtherGuildId, "Gestral Village");

        var zulu = Text(10, "zulu-duels", sideQuest, position: 1);
        var alpha = Text(20, "alpha-duels", elsewhere, position: 1);

        Cache(Allowing(zulu, alpha), zulu, alpha);

        var found = Resolver().FindCandidates(RequesterId, "duels", null);

        Assert.Equal(["alpha-duels", "zulu-duels"], found.Candidates.Select(c => c.Name));
    }

    [Fact]
    public void ChannelInAGuildTheRequesterHasLeft_IsNotDisclosed()
    {
        var guild = Guild(SideQuestId, "The Side Quest");
        var channel = Text(10, "general", guild);

        _directory.ChannelsSharingGuildsWith(RequesterId).Returns([channel]);
        _directory.MemberOf(SideQuestId, RequesterId).Returns((IGuildUser?)null);

        var found = Resolver().FindCandidates(RequesterId, "general", null);

        Assert.Empty(found.Candidates);
    }

    [Theory]
    [InlineData("side quest")]
    [InlineData("Side Quest")]
    [InlineData("#side-quest")]
    [InlineData("sidequest")]
    [InlineData("SIDE-QUEST")]
    public void HyphenatedChannelName_IsFoundHoweverItIsTyped(string query)
    {
        var guild = Guild(SideQuestId, "The Side Quest");
        var channel = Text(10, "side-quest", guild);

        Cache(Allowing(channel), channel);

        var found = Resolver().FindCandidates(RequesterId, query, null);

        Assert.Equal(["side-quest"], found.Candidates.Select(c => c.Name));
    }

    [Fact]
    public void PartialServerName_MatchesTheFullGuildName()
    {
        var sideQuest = Guild(SideQuestId, "The Side Quest");
        var elsewhere = Guild(OtherGuildId, "Gestral Village");

        var wanted = Text(10, "general", sideQuest);
        var other = Text(20, "general", elsewhere);

        Cache(Allowing(wanted, other), wanted, other);

        var found = Resolver().FindCandidates(RequesterId, "general", "side quest");

        Assert.Equal([SideQuestId], found.Candidates.Select(c => c.GuildId));
    }

    [Fact]
    public void WithoutAServerName_TheSameChannelNameInEveryGuildIsReturned()
    {
        var sideQuest = Guild(SideQuestId, "The Side Quest");
        var elsewhere = Guild(OtherGuildId, "Gestral Village");

        var first = Text(10, "general", sideQuest);
        var second = Text(20, "general", elsewhere);

        Cache(Allowing(first, second), first, second);

        var found = Resolver().FindCandidates(RequesterId, "general", null);

        Assert.Equal(2, found.Candidates.Count);
    }

    [Fact]
    public void ServerNameAlone_ListsThatServersChannelsInPositionOrder()
    {
        var guild = Guild(SideQuestId, "The Side Quest");
        var elsewhere = Guild(OtherGuildId, "Gestral Village");

        // Position order deliberately contradicts alphabetical order: when they agree, deleting
        // either sort leaves the other covering for it and both mutants survive.
        var first = Text(11, "duels", guild, position: 1);
        var second = Text(10, "announcements-chat", guild, position: 2);
        var unrelated = Text(20, "general", elsewhere);

        Cache(Allowing(first, second, unrelated), second, first, unrelated);

        var found = Resolver().FindCandidates(RequesterId, null, "The Side Quest");

        Assert.Equal(["duels", "announcements-chat"], found.Candidates.Select(c => c.Name));
    }

    [Fact]
    public void ThreadsVoiceChatsAndAnnouncementChannels_AreExcluded()
    {
        var guild = Guild(SideQuestId, "The Side Quest");

        var text = Text(10, "duel-talk", guild);

        var thread = Substitute.For<IThreadChannel>();
        thread.Id.Returns(11ul);
        thread.Name.Returns("duel-talk-thread");
        thread.Guild.Returns(guild);

        var voice = Substitute.For<IVoiceChannel>();
        voice.Id.Returns(12ul);
        voice.Name.Returns("duel-voice");
        voice.Guild.Returns(guild);

        var news = Substitute.For<INewsChannel>();
        news.Id.Returns(13ul);
        news.Name.Returns("duel-news");
        news.Guild.Returns(guild);

        Cache(Allowing(text, thread, voice, news), text, thread, voice, news);

        var found = Resolver().FindCandidates(RequesterId, "duel", null);

        Assert.Equal(["duel-talk"], found.Candidates.Select(c => c.Name));
    }

    [Fact]
    public void ExactMatchOutranksStartsWithAndContains()
    {
        var guild = Guild(SideQuestId, "The Side Quest");

        var contains = Text(10, "the-duel-hall", guild, position: 1);
        var startsWith = Text(11, "duel-hall", guild, position: 2);
        var exact = Text(12, "duel", guild, position: 3);

        Cache(Allowing(contains, startsWith, exact), contains, startsWith, exact);

        var found = Resolver().FindCandidates(RequesterId, "duel", null);

        Assert.Equal(["duel", "duel-hall", "the-duel-hall"], found.Candidates.Select(c => c.Name));
    }

    [Fact]
    public void SystemChannel_IsMarkedAsSuch()
    {
        var guild = Guild(SideQuestId, "The Side Quest", systemChannelId: 10);

        var systemChannel = Text(10, "general", guild, position: 1);
        var ordinary = Text(11, "general-two", guild, position: 2);

        Cache(Allowing(systemChannel, ordinary), systemChannel, ordinary);

        var found = Resolver().FindCandidates(RequesterId, "general", null);

        Assert.True(found.Candidates.Single(c => c.Id == 10).IsSystemChannel);
        Assert.False(found.Candidates.Single(c => c.Id == 11).IsSystemChannel);
    }

    /// <summary>
    /// A list cut short without saying so is how the model comes to state that a channel does not
    /// exist, which the prompt forbids absolutely.
    /// </summary>
    [Fact]
    public void MoreMatchesThanTheCap_AreReportedAsTruncated()
    {
        var guild = Guild(SideQuestId, "The Side Quest");

        var channels = Enumerable.Range(0, 30)
            .Select(i => Text((ulong)(100 + i), $"duel-{i:00}", guild, position: i))
            .ToArray();

        Cache(Allowing([.. channels]), [.. channels]);

        var found = Resolver().FindCandidates(RequesterId, "duel", null);

        Assert.Equal(25, found.Candidates.Count);
        Assert.True(found.WasTruncated);
    }

    [Fact]
    public void ExactlyTheCapIsNotReportedAsTruncated()
    {
        var guild = Guild(SideQuestId, "The Side Quest");

        var channels = Enumerable.Range(0, 25)
            .Select(i => Text((ulong)(100 + i), $"duel-{i:00}", guild, position: i))
            .ToArray();

        Cache(Allowing([.. channels]), [.. channels]);

        var found = Resolver().FindCandidates(RequesterId, "duel", null);

        Assert.Equal(25, found.Candidates.Count);
        Assert.False(found.WasTruncated);
    }

    [Fact]
    public void MatchesWithinTheCap_AreNotReportedAsTruncated()
    {
        var guild = Guild(SideQuestId, "The Side Quest");
        var channel = Text(10, "duels", guild);

        Cache(Allowing(channel), channel);

        var found = Resolver().FindCandidates(RequesterId, "duel", null);

        Assert.False(found.WasTruncated);
    }

    /// <summary>
    /// A name made only of decoration normalises away to nothing, which must not be read as "no
    /// name was given".
    /// </summary>
    /// <remarks>
    /// Treating it as absent widens the search instead of narrowing it: an emoji-only server name
    /// dropped the server filter altogether and returned channels from every shared guild, which
    /// the tool then labelled as belonging to the server that was asked for.
    /// </remarks>
    [Fact]
    public void AnUnmatchableServerNameDoesNotFallBackToEveryGuild()
    {
        var sideQuest = Guild(SideQuestId, "The Side Quest");
        var elsewhere = Guild(OtherGuildId, "Gestral Village");

        var here = Text(10, "general", sideQuest);
        var there = Text(20, "general", elsewhere);

        Cache(Allowing(here, there), here, there);

        var found = Resolver().FindCandidates(RequesterId, "general", "!!!");

        Assert.Empty(found.Candidates);
        Assert.True(found.NameWasUnmatchable);
    }

    [Fact]
    public void AnUnmatchableChannelNameDoesNotFallBackToEveryChannel()
    {
        var guild = Guild(SideQuestId, "The Side Quest");

        var first = Text(10, "general", guild);
        var second = Text(11, "duels", guild);

        Cache(Allowing(first, second), first, second);

        var found = Resolver().FindCandidates(RequesterId, "\U0001F3B2", "The Side Quest");

        Assert.Empty(found.Candidates);
        Assert.True(found.NameWasUnmatchable);
    }

    [Fact]
    public void AChannelNamedOnlyWithDecorationIsStillListedWhenTheServerIsNamed()
    {
        var guild = Guild(SideQuestId, "The Side Quest");
        var decorative = Text(10, "\U0001F3B2", guild);

        Cache(Allowing(decorative), decorative);

        var found = Resolver().FindCandidates(RequesterId, null, "The Side Quest");

        Assert.Single(found.Candidates);
    }

    [Fact]
    public void NeitherChannelNorServerNamed_ReturnsNothing()
    {
        var guild = Guild(SideQuestId, "The Side Quest");
        var channel = Text(10, "general", guild);

        Cache(Allowing(channel), channel);

        var found = Resolver().FindCandidates(RequesterId, "   ", null);

        Assert.Empty(found.Candidates);
        _directory.DidNotReceive().ChannelsSharingGuildsWith(Arg.Any<ulong>());
    }
}
