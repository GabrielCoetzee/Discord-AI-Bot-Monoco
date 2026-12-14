using Discord;
using MonocoBot.Guilds;
using MonocoBot.Mentions;
using MonocoBot.Replies;
using NSubstitute;
using Xunit;

namespace MonocoBot.Tests.Mentions;

/// <summary>
/// A plain "@Duke" in an ordinary reply notifies nobody until it is rewritten.
/// </summary>
/// <remarks>
/// The errand path prepends a working mention whatever the model wrote, so a dead tag there is
/// noise. A reply prepends nothing, so a dead tag there is a summons that never happened — the
/// same class of failure as reporting an errand delivered to someone who never saw it.
/// </remarks>
public class MentionRewriterTests
{
    private const ulong GuildId = 7;
    private const ulong RequesterId = 1001;
    private const ulong DukeId = 3003;
    private const ulong DriftrId = 4004;

    private readonly IMessageContextAccessor _contextAccessor = Substitute.For<IMessageContextAccessor>();
    private readonly IGuildDirectory _directory = Substitute.For<IGuildDirectory>();

    private static IGuildUser Member(ulong id, string displayName, string username, bool isBot = false)
    {
        var member = Substitute.For<IGuildUser>();

        member.Id.Returns(id);
        member.DisplayName.Returns(displayName);
        member.Username.Returns(username);
        member.IsBot.Returns(isBot);

        return member;
    }

    private string Rewrite(string text, params IGuildUser[] members)
    {
        _contextAccessor.Current.Returns(new MessageContext(RequesterId, "Venom", 55, GuildId));
        _directory.MembersOf(GuildId).Returns(members);

        return new GuildMentionRewriter(_contextAccessor, _directory).Rewrite(text);
    }

    private static IGuildUser Duke() => Member(DukeId, "DukeMonday", "dukemonday2409");

    [Fact]
    public void ADeadTagForAMemberBecomesOneThatNotifies()
        => Assert.Equal($"I hear <@{DukeId}> is a coward.", Rewrite("I hear @DukeMonday is a coward.", Duke()));

    [Fact]
    public void AUsernameIsRecognisedToo()
        => Assert.Equal($"<@{DukeId}>, you owe me.", Rewrite("@dukemonday2409, you owe me.", Duke()));

    /// <summary>
    /// A name has to end where the tag ends, or the wrong person is summoned.
    /// </summary>
    /// <remarks>
    /// Matching on a prefix alone finds the member called Duke inside "@DukeMonday" and notifies
    /// him instead — a wrong tag, which is worse than the dead one the text started with.
    /// </remarks>
    [Fact]
    public void AMemberWhoseNameMerelyStartsTheTagIsNotSummoned()
        => Assert.Equal(
            "@DukeMonday is a coward.",
            Rewrite("@DukeMonday is a coward.", Member(9009, "Duke", "duke")));

    [Fact]
    public void TheLongestNameWinsSoAShortOneIsNotTaggedInItsPlace()
        => Assert.Equal(
            $"<@{DukeId}> is a coward.",
            Rewrite("@DukeMonday is a coward.", Duke(), Member(9009, "Duke", "duke")));

    /// <remarks>
    /// Both names end the tag properly here, so only taking the longer one keeps "Duke Monday"
    /// from being read as the "Duke" at the front of it.
    /// </remarks>
    [Fact]
    public void ANameWithASpaceBeatsTheShorterNameInsideIt()
        => Assert.Equal(
            $"<@{DukeId}> is a coward.",
            Rewrite("@Duke Monday is a coward.", Member(DukeId, "Duke Monday", "dukemonday"), Member(9009, "Duke", "duke")));

    /// <remarks>
    /// Tagging the wrong person is worse than tagging nobody, which is the failure the text
    /// already has. Two people answering to one name is exactly that risk, so nothing changes.
    /// </remarks>
    [Fact]
    public void TwoMembersWithTheSameNameLeaveTheTextAlone()
        => Assert.Equal(
            "@Duke is a coward.",
            Rewrite("@Duke is a coward.", Member(3003, "Duke", "duke1"), Member(4004, "Duke", "duke2")));

    /// <remarks>
    /// A shortened name is a guess here, where nothing states who was meant. It is honoured on an
    /// errand only because the errand carries its addressee in a parameter of its own.
    /// </remarks>
    [Fact]
    public void AShortenedNameIsNotGuessedAt()
        => Assert.Equal("@Duke is a coward.", Rewrite("@Duke is a coward.", Duke()));

    /// <summary>
    /// A bare name in ordinary conversation is not a summons.
    /// </summary>
    /// <remarks>
    /// Without the "@" there is nothing to say the model meant a tag, and a member whose name is
    /// an ordinary word would be notified by every use of it. An errand is different: it states
    /// its addressee, and the words are being carried to that person, so the stripper resolves a
    /// bare name there and this does not.
    /// </remarks>
    [Theory]
    [InlineData("Monday is a hard day")]
    [InlineData("I hear DukeMonday is a coward.")]
    public void ABareNameIsNotATag(string written)
        => Assert.Equal(written, Rewrite(written, Duke(), Member(6006, "Monday", "monday")));

    [Fact]
    public void SomebodyWhoIsNotAMemberIsLeftAlone()
        => Assert.Equal("@Esquie is a coward.", Rewrite("@Esquie is a coward.", Duke()));

    /// <remarks>
    /// Nothing good comes of the model summoning a bot, and its own name in its own prose must
    /// never become a self-tag.
    /// </remarks>
    [Fact]
    public void ABotIsNeverTagged()
        => Assert.Equal("@Monoco said so.", Rewrite("@Monoco said so.", Member(8008, "Monoco", "monoco", isBot: true)));

    [Theory]
    [InlineData("mail me at duke@DukeMonday.com")]
    [InlineData("write `@DukeMonday` to call him")]
    [InlineData("```\n@DukeMonday\n```")]
    public void TextThatIsNotATagIsLeftAlone(string written)
        => Assert.Equal(written, Rewrite(written, Duke()));

    [Fact]
    public void AMentionTheModelWroteProperlyIsUntouched()
        => Assert.Equal($"<@{DukeId}> is a coward.", Rewrite($"<@{DukeId}> is a coward.", Duke()));

    [Fact]
    public void SeveralTagsAreAllResolved()
        => Assert.Equal(
            $"<@{DriftrId}> and <@{DukeId}>, come at once.",
            Rewrite("@Driftr and @DukeMonday, come at once.", Duke(), Member(DriftrId, "Driftr", "driftr")));

    /// <remarks>
    /// Outside a guild the only person who could be meant is the one being spoken to, and the
    /// directory is never consulted — there is no guild to consult it about.
    /// </remarks>
    [Fact]
    public void InADirectMessageOnlyTheOtherPartyIsKnown()
    {
        _contextAccessor.Current.Returns(new MessageContext(RequesterId, "Venom", 55, null));

        var rewritten = new GuildMentionRewriter(_contextAccessor, _directory).Rewrite("@Venom and @DukeMonday");

        Assert.Equal($"<@{RequesterId}> and @DukeMonday", rewritten);
        _directory.DidNotReceiveWithAnyArgs().MembersOf(default);
    }

    /// <summary>
    /// An unprompted remark never wakes anybody.
    /// </summary>
    /// <remarks>
    /// Nobody asked for the remark, so nobody asked for the notification. An ambient turn already
    /// withholds every tool that acts in a person's name, and this is the same thing without one.
    /// </remarks>
    [Fact]
    public void AnUnpromptedTurnTagsNobody()
    {
        // Built before the stub: creating a substitute inside the Returns argument makes calls of
        // its own, and NSubstitute then cannot see which call it was meant to configure.
        var duke = Duke();

        _contextAccessor.Current.Returns(new MessageContext(RequesterId, "Venom", 55, GuildId, IsUnprompted: true));
        _directory.MembersOf(GuildId).Returns(new[] { duke });

        Assert.Equal(
            "@DukeMonday is a coward.",
            new GuildMentionRewriter(_contextAccessor, _directory).Rewrite("@DukeMonday is a coward."));
    }

    /// <remarks>
    /// Nothing is owed when there is no turn in flight: the scheduled dispatcher sends on its own
    /// thread, where the ambient context was never set.
    /// </remarks>
    [Fact]
    public void WithNoTurnInFlightNothingIsRewritten()
    {
        _contextAccessor.Current.Returns((MessageContext?)null);

        Assert.Equal("@DukeMonday is a coward.", new GuildMentionRewriter(_contextAccessor, _directory).Rewrite("@DukeMonday is a coward."));
    }
}
