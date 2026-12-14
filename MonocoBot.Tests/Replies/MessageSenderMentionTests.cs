using Discord;
using Discord.WebSocket;
using MonocoBot.Mentions;
using MonocoBot.Replies;
using NSubstitute;

namespace MonocoBot.Tests.Replies;

/// <summary>
/// The reply path carries model-authored text, so it is the easiest route to the @everyone
/// escalation the outbound guardrails exist to refuse.
/// </summary>
/// <remarks>
/// Suppressing those pings must not cost the reply its own notification: supplying allowed
/// mentions at all changes the default for <c>MentionRepliedUser</c>, so answering someone would
/// silently stop notifying them.
/// </remarks>
public class MessageSenderMentionTests
{
    private readonly ISocketMessageChannel _channel = Substitute.For<ISocketMessageChannel>();

    /// <summary>
    /// Arguments are found by type, not position: Discord.Net's parameter list is long and keeps
    /// growing, and an index would quietly start inspecting the wrong one.
    /// </summary>
    private IReadOnlyList<AllowedMentions> SentMentions()
        => [.. _channel.ReceivedCalls()
            .Where(c => c.GetMethodInfo().Name == nameof(ISocketMessageChannel.SendMessageAsync))
            .Select(c => c.GetArguments().OfType<AllowedMentions>().Single())];

    private IReadOnlyList<MessageReference?> SentReferences()
        => [.. _channel.ReceivedCalls()
            .Where(c => c.GetMethodInfo().Name == nameof(ISocketMessageChannel.SendMessageAsync))
            .Select(c => c.GetArguments().OfType<MessageReference>().SingleOrDefault())];

    private static void AssertUsersOnly(AllowedMentions mentions)
    {
        Assert.NotNull(mentions.AllowedTypes);

        Assert.True(mentions.AllowedTypes!.Value.HasFlag(AllowedMentionTypes.Users));
        Assert.False(mentions.AllowedTypes!.Value.HasFlag(AllowedMentionTypes.Everyone));
        Assert.False(mentions.AllowedTypes!.Value.HasFlag(AllowedMentionTypes.Roles));
    }

    /// <summary>
    /// The sender actually puts the reply through the rewriter.
    /// </summary>
    /// <remarks>
    /// Its own tests prove the rewriter works; nothing but this proves it is reached. Dropping the
    /// call passes every one of them, and that mutant is the bug itself: the model writes "@Duke",
    /// nobody is notified, and the reply reads as though somebody was.
    /// </remarks>
    [Fact]
    public async Task TheReplyIsRewrittenBeforeItIsSent()
    {
        var rewriter = Substitute.For<IMentionRewriter>();

        rewriter.Rewrite("@DukeMonday is a coward").Returns("<@3003> is a coward");

        await new DiscordMessageSender(rewriter).SendResponseAsync(_channel, "@DukeMonday is a coward");

        Assert.Equal("<@3003> is a coward", SentText().Single());
    }

    /// <remarks>
    /// Before the split, so a tag long enough to straddle the 2000-character boundary is never cut
    /// in half — a severed mention notifies nobody and shows the raw id.
    /// </remarks>
    [Fact]
    public async Task TheRewriteHappensBeforeTheMessageIsSplit()
    {
        var rewriter = Substitute.For<IMentionRewriter>();
        var written = new string('x', 1995) + "\n@DukeMonday";

        rewriter.Rewrite(written).Returns(new string('x', 1995) + "\n<@3003>");

        await new DiscordMessageSender(rewriter).SendResponseAsync(_channel, written);

        Assert.Equal("<@3003>", SentText().Last());
    }

    private IReadOnlyList<string> SentText()
        => [.. _channel.ReceivedCalls()
            .Where(c => c.GetMethodInfo().Name == nameof(ISocketMessageChannel.SendMessageAsync))
            .Select(c => (string)c.GetArguments()[0]!)];

    /// <remarks>
    /// A rewriter that changes nothing: these tests are about which mentions Discord is allowed to
    /// act on, not about turning dead tags into live ones.
    /// </remarks>
    private static DiscordMessageSender Sender()
    {
        var rewriter = Substitute.For<IMentionRewriter>();

        rewriter.Rewrite(Arg.Any<string>()).Returns(call => call.Arg<string>());

        return new DiscordMessageSender(rewriter);
    }

    [Fact]
    public async Task AReplySuppressesEveryoneAndRolePings()
    {
        await Sender().SendResponseAsync(_channel, "@everyone assemble", replyToId: 42);

        AssertUsersOnly(Assert.Single(SentMentions()));
    }

    [Fact]
    public async Task AnUnpromptedRemarkSuppressesEveryoneAndRolePings()
    {
        await Sender().SendResponseAsync(_channel, "@everyone assemble");

        AssertUsersOnly(Assert.Single(SentMentions()));
    }

    [Fact]
    public async Task TheRepliedUserIsStillNotified()
    {
        await Sender().SendResponseAsync(_channel, "a fine question", replyToId: 42);

        Assert.True(Assert.Single(SentMentions()).MentionRepliedUser);
    }

    [Fact]
    public async Task EveryChunkOfASplitReplyCarriesTheRestriction()
    {
        var longText = string.Join("\n", Enumerable.Repeat(new string('x', 200), 30));

        await Sender().SendResponseAsync(_channel, longText, replyToId: 42);

        var mentions = SentMentions();

        Assert.True(mentions.Count > 1, "the fixture must actually split, or this asserts nothing");

        foreach (var sent in mentions)
            AssertUsersOnly(sent);
    }

    [Fact]
    public async Task OnlyTheFirstChunkRepliesToTheTriggeringMessage()
    {
        var longText = string.Join("\n", Enumerable.Repeat(new string('x', 200), 30));

        await Sender().SendResponseAsync(_channel, longText, replyToId: 42);

        var references = SentReferences();

        Assert.True(references.Count > 1, "the fixture must actually split, or this asserts nothing");

        Assert.Equal(42ul, references[0]!.MessageId.Value);
        Assert.All(references.Skip(1), Assert.Null);
    }
}
