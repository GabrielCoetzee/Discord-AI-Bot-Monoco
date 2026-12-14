using Discord;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MonocoBot.Configuration;
using MonocoBot.Participation;
using MonocoBot.Tests.Support;
using NSubstitute;

namespace MonocoBot.Tests.Participation;

public class BotAddressDetectorTests
{
    private const ulong SelfId = 42;

    private static BotAddressDetector Detector(string name = "Monoco")
        => new(Options.Create(new BotOptions { Name = name }), NullLogger<BotAddressDetector>.Instance);

    private readonly BotAddressDetector _detector = Detector();

    private static IUserMessage Message(string content, bool isDm = false, params ulong[] mentionedIds)
    {
        var message = Substitute.For<IUserMessage>();

        message.Content.Returns(content);
        message.MentionedUserIds.Returns(mentionedIds);
        message.Channel.Returns(isDm
            ? Substitute.For<IDMChannel>()
            : Substitute.For<IMessageChannel>());

        return message;
    }

    private static IUserMessage ReplyTo(ulong repliedAuthorId, string content = "look at this")
    {
        var author = Substitute.For<IUser>();

        author.Id.Returns(repliedAuthorId);

        var replied = Substitute.For<IUserMessage>();

        replied.Author.Returns(author);

        var message = Message(content);

        message.ReferencedMessage.Returns(replied);

        return message;
    }

    [Fact]
    public void Mention_IsAddressed()
    {
        Assert.True(_detector.IsAddressed(Message("hello there", mentionedIds: SelfId), SelfId));
    }

    [Fact]
    public void DirectMessage_IsAddressedEvenWithoutTheName()
    {
        Assert.True(_detector.IsAddressed(Message("what's the weather", isDm: true), SelfId));
    }

    /// <summary>
    /// The ping toggle on a reply chooses whether a notification is sent, not who is being spoken
    /// to. With it off the bot is absent from MentionedUserIds, and a direct reply used to fall
    /// through to the ambient gate, where the message threshold usually swallowed it.
    /// </summary>
    [Fact]
    public void ReplyToTheBot_IsAddressedWithoutAMentionOrTheName()
    {
        Assert.True(_detector.IsAddressed(ReplyTo(SelfId), SelfId));
    }

    [Fact]
    public void ReplyToSomeoneElse_IsNotAddressed()
    {
        Assert.False(_detector.IsAddressed(ReplyTo(repliedAuthorId: 99), SelfId));
    }

    /// <summary>
    /// A reply still carries its own text, so naming the bot inside one reaches it however the
    /// reply itself was aimed.
    /// </summary>
    [Fact]
    public void ReplyToSomeoneElse_StillReachesTheBotWhenItNamesHim()
    {
        Assert.True(_detector.IsAddressed(ReplyTo(repliedAuthorId: 99, content: "Monoco, settle this"), SelfId));
    }

    [Fact]
    public void MessageThatIsNotAReply_IsJudgedOnItsTextAlone()
    {
        Assert.False(_detector.IsAddressed(Message("nothing to do with anyone"), SelfId));
    }

    [Theory]
    [InlineData("Monoco, what's the weather?")]
    [InlineData("hey monoco")]
    [InlineData("I asked MONOCO yesterday")]
    [InlineData("**Monoco** is right")]
    [InlineData("who here likes Monoco?")]
    [InlineData("I was speaking to Monoco.")]
    [InlineData("well...Monoco would know")]
    [InlineData("Monoco-style, naturally")]
    [InlineData("@monoco are you there")]
    [InlineData("Monoco: what's the weather?")]
    [InlineData("_Monoco_ help me")]
    [InlineData("__Monoco__ what now")]
    [InlineData("~~Monoco~~ never mind")]
    [InlineData("(Monoco) would know")]
    [InlineData("Hey Monoco/Esquie which is better")]
    [InlineData("\"Monoco\", he said")]
    [InlineData("_Monoco_: what now")]
    [InlineData("__Monoco__: thoughts?")]
    [InlineData("_Monoco_'s take")]
    [InlineData("||_Monoco_||")]
    [InlineData("_Monoco_-ish")]
    [InlineData("_Monoco_/Esquie")]
    [InlineData("Monoco/Esquie: who wins")]
    public void NameSpokenPlainly_IsAddressed(string content)
    {
        Assert.True(_detector.IsAddressed(Message(content), SelfId));
    }

    /// <summary>
    /// The name has to stand on its own as a word someone said. Matching inside a longer word
    /// would have him answering whenever a username merely contained it.
    /// </summary>
    [Theory]
    [InlineData("monocobot is down again")]
    [InlineData("supermonoco wins")]
    [InlineData("monoco2 is the test account")]
    public void NameInsideALongerWord_IsNotAddressed(string content)
    {
        Assert.False(_detector.IsAddressed(Message(content), SelfId));
    }

    /// <summary>
    /// A link, a path, an identifier or an emoji named after him is not someone talking to him.
    /// Each of these used to be a full addressed turn: the whole tool set, a threaded reply, and
    /// no participation gate in front of it.
    /// </summary>
    [Theory]
    [InlineData("check monoco.example.com")]
    [InlineData("check monoco-bot.example.com for status")]
    [InlineData("see https://github.com/monoco/repo")]
    [InlineData("the file is at /srv/monoco/log")]
    [InlineData("open monoco.txt")]
    [InlineData("<:monoco:12345>")]
    [InlineData("look at :monoco: emoji")]
    [InlineData("MONOCO_API_KEY is unset")]
    [InlineData("email monoco@example.com")]
    [InlineData("run `monoco --help`")]
    [InlineData("<:monoco:12345>!")]
    [InlineData("lol <:monoco:12345>.")]
    [InlineData(":monoco:!")]
    [InlineData("docker run monoco:latest")]
    [InlineData("monoco:8080 is the health port")]
    [InlineData("set monoco_token=abc")]
    [InlineData("the monoco_api_key is unset")]
    [InlineData("self._monoco_client.Run()")]
    public void NameInsideMarkupOrAnIdentifier_IsNotAddressed(string content)
    {
        Assert.False(_detector.IsAddressed(Message(content), SelfId));
    }

    [Fact]
    public void UnrelatedChannelChatter_IsNotAddressed()
    {
        Assert.False(_detector.IsAddressed(Message("anyone up for a game later?"), SelfId));
    }

    [Fact]
    public void MentionOfSomeoneElse_IsNotAddressed()
    {
        Assert.False(_detector.IsAddressed(Message("hey there", mentionedIds: 999), SelfId));
    }

    [Fact]
    public void NameIsTakenFromConfiguration_NotHardcoded()
    {
        var detector = Detector("Esquie");

        Assert.True(detector.IsAddressed(Message("Esquie!"), SelfId));
        Assert.False(detector.IsAddressed(Message("Monoco!"), SelfId));
    }

    /// <summary>
    /// Regex.Escape("") is "", which leaves a pattern of nothing but lookarounds that matches the
    /// empty string between almost any two characters. Unguarded, a blank name made ordinary
    /// chatter read as addressed — full tool set, no gate — which is unbounded inference spend.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void BlankConfiguredName_MatchesNothing(string name)
    {
        var detector = Detector(name);

        Assert.False(detector.IsAddressed(Message("anyone up for a game later?"), SelfId));
        Assert.False(detector.IsAddressed(Message("ok."), SelfId));
        Assert.False(detector.IsAddressed(Message("hey, you"), SelfId));
    }

    /// <summary>
    /// A fenced block is a paste, not speech. Someone dropping the bot's own logs into a dev
    /// channel should not make it answer every line.
    /// </summary>
    [Fact]
    public void NameInsideAFencedCodeBlock_IsNotAddressed()
    {
        Assert.False(_detector.IsAddressed(Message("```\n[INFO] monoco connected\n```"), SelfId));
    }

    /// <summary>
    /// The second case is the one that bites: a greedy fence match would swallow the text
    /// between two blocks and silently eat the address sitting in it.
    /// </summary>
    [Theory]
    [InlineData("Monoco, look at this:\n```\nsome log\n```")]
    [InlineData("```\nfirst\n``` Monoco ```\nsecond\n```")]
    public void NameOutsideAFencedBlockStillCounts(string content)
    {
        Assert.True(_detector.IsAddressed(Message(content), SelfId));
    }

    /// <summary>
    /// A name the stripper itself removes can never be matched, and would fail as silently as a
    /// blank one.
    /// </summary>
    /// <remarks>
    /// Asserting only that such a name matches nothing proves nothing: it already matched
    /// nothing before the guard existed, because the stripper removes the name from the message
    /// too. The warning is the guard's only observable effect, so the warning is what is pinned.
    /// </remarks>
    [Theory]
    [InlineData("Monoco_Bot")]
    [InlineData("Monoco.ai")]
    [InlineData("Monoco!")]
    public void ConfiguredNameThatCannotBeMatched_WarnsAndDisablesItself(string name)
    {
        var logger = new RecordingLogger<BotAddressDetector>();
        var detector = new BotAddressDetector(Options.Create(new BotOptions { Name = name }), logger);

        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Warning);
        Assert.False(detector.IsAddressed(Message($"hey {name} are you there"), SelfId));
    }

    [Fact]
    public void AnOrdinaryConfiguredName_WarnsAboutNothing()
    {
        var logger = new RecordingLogger<BotAddressDetector>();

        _ = new BotAddressDetector(Options.Create(new BotOptions { Name = "Monoco" }), logger);

        Assert.Empty(logger.Entries);
    }

    [Fact]
    public void MultiWordName_IsStillMatched()
    {
        var detector = Detector("Monoco Bot");

        Assert.True(detector.IsAddressed(Message("hey Monoco Bot what's up"), SelfId));
    }

    [Fact]
    public void BlankConfiguredName_StillAnswersMentionsAndDirectMessages()
    {
        var detector = Detector("");

        Assert.True(detector.IsAddressed(Message("hello", mentionedIds: SelfId), SelfId));
        Assert.True(detector.IsAddressed(Message("hello", isDm: true), SelfId));
    }
}
