using Discord;
using MonocoBot.Services;
using NSubstitute;

namespace MonocoBot.Tests.Services;

/// <summary>
/// This resolver had no coverage at all while it depended on the concrete socket client, despite
/// owning the bot exclusion that the "shared guild required" guardrail relies on.
/// </summary>
public class UserResolverTests
{
    private const ulong RequesterId = 100;

    private readonly IGuildDirectory _directory = Substitute.For<IGuildDirectory>();

    private static IGuildUser Member(ulong id, string displayName, string username, bool isBot = false, ulong guildId = 1, string guildName = "The Side Quest")
    {
        var guild = Substitute.For<IGuild>();
        guild.Id.Returns(guildId);
        guild.Name.Returns(guildName);

        var member = Substitute.For<IGuildUser>();
        member.Id.Returns(id);
        member.DisplayName.Returns(displayName);
        member.Username.Returns(username);
        member.IsBot.Returns(isBot);
        member.Guild.Returns(guild);

        return member;
    }

    private DiscordUserResolver Resolver(params IGuildUser[] members)
    {
        _directory.MembersSharingGuildsWith(RequesterId).Returns(members);

        return new DiscordUserResolver(_directory);
    }

    /// <summary>
    /// Guards the DM rule that the bot never approaches another bot: excluding them at name
    /// resolution is what stops that being sidestepped by asking for one by name.
    /// </summary>
    [Fact]
    public void BotsAreNeverCandidates()
    {
        var resolver = Resolver(
            Member(1, "DukeMonday", "dukemonday"),
            Member(2, "DukeBot", "dukebot", isBot: true));

        var found = resolver.FindCandidates(RequesterId, "duke");

        Assert.Equal([1ul], found.Select(c => c.Id));
    }

    [Fact]
    public void ExactMatchOutranksStartsWithAndContains()
    {
        var resolver = Resolver(
            Member(1, "TheDukeMonday", "a"),
            Member(2, "DukeMondayTheSecond", "b"),
            Member(3, "DukeMonday", "c"));

        var found = resolver.FindCandidates(RequesterId, "DukeMonday");

        Assert.Equal([3ul, 2ul, 1ul], found.Select(c => c.Id));
    }

    [Fact]
    public void AUserIdQueryOutranksEveryNameMatch()
    {
        // The competitor matches the query by name, so ranking the id last genuinely changes
        // the answer; against a member no name rule matches, it could not.
        var resolver = Resolver(
            Member(7, "1234", "exactly-twelve-thirty-four"),
            Member(1234, "Unrelated", "unrelated"));

        var found = resolver.FindCandidates(RequesterId, "1234");

        Assert.Equal(1234ul, found[0].Id);
    }

    [Fact]
    public void ALeadingAtSignIsIgnored()
    {
        var resolver = Resolver(Member(1, "Venom", "venom2409"));

        var found = resolver.FindCandidates(RequesterId, "@Venom");

        Assert.Single(found);
    }

    /// <summary>
    /// Enough distinct people to reach the cap, with duplicates among them.
    /// </summary>
    /// <remarks>
    /// Two entries and no cap pressure cannot tell de-duplication from truncation: taking the
    /// first five before de-duplicating returns fewer than five distinct people and still passes.
    /// </remarks>
    [Fact]
    public void SomeoneInSeveralSharedGuildsIsReturnedOnceAndDoesNotCostAnotherTheirPlace()
    {
        var members = new List<IGuildUser>
        {
            Member(1, "DukeA", "a", guildId: 1),
            Member(1, "DukeA", "a", guildId: 2),
            Member(1, "DukeA", "a", guildId: 3),
            Member(2, "DukeB", "b", guildId: 1),
            Member(2, "DukeB", "b", guildId: 2),
            Member(3, "DukeC", "c", guildId: 1),
            Member(4, "DukeD", "d", guildId: 1),
            Member(5, "DukeE", "e", guildId: 1),
            Member(6, "DukeF", "f", guildId: 1)
        };

        var found = Resolver([.. members]).FindCandidates(RequesterId, "duke");

        Assert.Equal([1ul, 2ul, 3ul, 4ul, 5ul], found.Select(c => c.Id));
    }

    [Fact]
    public void NoMoreThanFiveCandidatesAreReturned()
    {
        var members = Enumerable.Range(1, 9)
            .Select(i => Member((ulong)i, $"Duke{i}", $"duke{i}"))
            .ToArray();

        var found = Resolver(members).FindCandidates(RequesterId, "duke");

        Assert.Equal(5, found.Count);
    }

    /// <summary>
    /// The tie-break is display name, and an exact match is always a prefix of the names that
    /// start with it, so a rank collapse hides behind alphabetical order unless the better match
    /// sorts later.
    /// </summary>
    [Fact]
    public void AnExactMatchWinsEvenWhenAWeakerMatchSortsFirst()
    {
        var resolver = Resolver(
            Member(1, "AAA", "dukemondayextra"),
            Member(2, "DukeMonday", "zzz"));

        var found = resolver.FindCandidates(RequesterId, "DukeMonday");

        Assert.Equal([2ul, 1ul], found.Select(c => c.Id));
    }

    /// <summary>
    /// Usernames are ranked too, not only display names — the two diverging is the documented
    /// reason display-name resolution exists at all.
    /// </summary>
    [Fact]
    public void SomeoneIsFoundByUsernameWhenTheirDisplayNameDiffers()
    {
        var found = Resolver(Member(1, "Venom", "venom2409")).FindCandidates(RequesterId, "venom2409");

        Assert.Equal([1ul], found.Select(c => c.Id));
    }

    [Fact]
    public void ABlankQueryMatchesNobody()
    {
        var found = Resolver(Member(1, "Venom", "venom2409")).FindCandidates(RequesterId, "   ");

        Assert.Empty(found);
    }

    [Fact]
    public void SharesGuildWithIsTrueOnlyForMembersOfASharedGuild()
    {
        var resolver = Resolver(Member(1, "DukeMonday", "dukemonday"));

        Assert.True(resolver.SharesGuildWith(RequesterId, 1));
        Assert.False(resolver.SharesGuildWith(RequesterId, 999));
    }
}
