using MonocoBot.Models;
using MonocoBot.Services;
using MonocoBot.Tools;
using NSubstitute;

namespace MonocoBot.Tests.Tools;

/// <summary>
/// The tool's own guards, which the resolver's tests cannot reach: what it refuses before
/// searching, and whether it reports honestly what the resolver told it.
/// </summary>
public class DirectoryToolsTests
{
    private const ulong RequesterId = 100;

    private readonly IChannelResolver _channels = Substitute.For<IChannelResolver>();
    private readonly IMessageContextAccessor _context = Substitute.For<IMessageContextAccessor>();

    private DirectoryTools Tools(bool unprompted = false)
    {
        _context.Require().Returns(new MessageContext(RequesterId, "Venom", ChannelId: 1, GuildId: 2, IsUnprompted: unprompted));

        return new DirectoryTools(Substitute.For<IUserResolver>(), _channels, _context);
    }

    private static ChannelSearchResult Found(bool truncated = false, int count = 1)
        => new([.. Enumerable.Range(0, count).Select(i => new ResolvedChannel((ulong)(10 + i), $"duels-{i}", 2, "The Side Quest", false))], truncated);

    /// <summary>
    /// Either name alone is enough; requiring both would refuse the query the tool exists for.
    /// </summary>
    [Theory]
    [InlineData("side quest", null)]
    [InlineData(null, "The Side Quest")]
    [InlineData("duels", "The Side Quest")]
    public void EitherNameAloneIsEnoughToSearch(string? channelName, string? serverName)
    {
        _channels.FindCandidates(RequesterId, channelName, serverName).Returns(Found());

        var answer = Tools().FindChannel(channelName, serverName);

        Assert.Contains("duels-0", answer);
    }

    [Fact]
    public void NamingNeitherRefusesWithoutSearching()
    {
        var answer = Tools().FindChannel(null, null);

        Assert.Contains("Name a channel, a server, or both", answer);
        _channels.DidNotReceive().FindCandidates(Arg.Any<ulong>(), Arg.Any<string>(), Arg.Any<string>());
    }

    /// <summary>
    /// The second of the two independent places this rule is enforced; the other is the ambient
    /// tool set. Neither may be the only one.
    /// </summary>
    [Fact]
    public void AnUnpromptedTurnIsRefusedEvenWhenTheToolIsReachable()
    {
        var answer = Tools(unprompted: true).FindChannel("duels", null);

        Assert.StartsWith("Refused:", answer);
        _channels.DidNotReceive().FindCandidates(Arg.Any<ulong>(), Arg.Any<string>(), Arg.Any<string>());
    }

    [Fact]
    public void ATruncatedListSaysSo()
    {
        _channels.FindCandidates(RequesterId, "duel", null).Returns(Found(truncated: true, count: 25));

        var answer = Tools().FindChannel("duel", null);

        Assert.Contains("More matched than are shown", answer);
    }

    [Fact]
    public void AnUntruncatedListDoesNotClaimThereIsMore()
    {
        _channels.FindCandidates(RequesterId, "duel", null).Returns(Found());

        var answer = Tools().FindChannel("duel", null);

        Assert.DoesNotContain("More matched", answer);
    }

    /// <summary>
    /// An unmatchable name must not be reported as a permission conclusion: the resolver refused
    /// before it looked at any channel, so it knows nothing about what is open to anyone.
    /// </summary>
    [Fact]
    public void AnUnmatchableNameIsReportedAsSuchAndNotAsAClosedDoor()
    {
        _channels.FindCandidates(RequesterId, "✦", null).Returns(ChannelSearchResult.Unmatchable);

        var answer = Tools().FindChannel("✦", null);

        Assert.Contains("all decoration", answer);
        Assert.DoesNotContain("can speak in", answer);
    }

    /// <summary>
    /// Finding nothing must not be stated as "no such channel": saying which would confirm that a
    /// hidden channel exists, which is what the permission filter prevents.
    /// </summary>
    [Fact]
    public void FindingNothingAdmitsItCannotTellAbsenceFromRefusal()
    {
        _channels.FindCandidates(RequesterId, "duels", null).Returns(ChannelSearchResult.Empty);

        var answer = Tools().FindChannel("duels", null);

        Assert.Contains("cannot tell which", answer);
    }
}
