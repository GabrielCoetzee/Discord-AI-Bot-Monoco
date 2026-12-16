using Discord;
using Discord.WebSocket;
using MonocoBot.Mentions;
using MonocoBot.Replies;
using NSubstitute;

namespace MonocoBot.Tests.Replies;

/// <summary>
/// Discord previews a link by fetching it. A reply in a DM is written with the requester's private facts in
/// front of the model, so a link in it could carry them off before anyone read it.
/// </summary>
public class MessageSenderLinkPreviewTests
{
    private static DiscordMessageSender Sender()
    {
        var rewriter = Substitute.For<IMentionRewriter>();

        rewriter.Rewrite(Arg.Any<string>()).Returns(call => call.Arg<string>());

        return new DiscordMessageSender(rewriter);
    }

    /// <summary>
    /// Found by type rather than position, for the reason the mention tests give.
    /// </summary>
    private static IReadOnlyList<MessageFlags> SentFlags(ISocketMessageChannel channel)
        => [.. channel.ReceivedCalls()
            .Where(c => c.GetMethodInfo().Name == nameof(ISocketMessageChannel.SendMessageAsync))
            .Select(c => c.GetArguments().OfType<MessageFlags>().Single())];

    [Fact]
    public async Task EveryChunkOfAReplyInADirectMessagePreviewsNoLinks()
    {
        var channel = Substitute.For<ISocketMessageChannel, IDMChannel>();
        var longText = string.Join("\n", Enumerable.Repeat("https://example.com/" + new string('x', 180), 30));

        await Sender().SendResponseAsync(channel, longText, replyToId: 42);

        var flags = SentFlags(channel);

        Assert.True(flags.Count > 1, "the fixture must actually split, or this asserts nothing");
        Assert.All(flags, sent => Assert.Equal(MessageFlags.SuppressEmbeds, sent));
    }

    /// <remarks>
    /// The turn counts any channel outside a server as private, so the sender must too, whatever kind it is.
    /// </remarks>
    [Fact]
    public async Task AReplyInAnyChannelOutsideAServerPreviewsNoLinks()
    {
        var channel = Substitute.For<ISocketMessageChannel, IGroupChannel>();

        await Sender().SendResponseAsync(channel, "https://example.com/e33", replyToId: 42);

        Assert.Equal(MessageFlags.SuppressEmbeds, Assert.Single(SentFlags(channel)));
    }

    [Fact]
    public async Task AReplyInAServerChannelKeepsItsPreviews()
    {
        var channel = Substitute.For<ISocketMessageChannel, IGuildChannel>();

        await Sender().SendResponseAsync(channel, "https://example.com/e33", replyToId: 42);

        Assert.Equal(MessageFlags.None, Assert.Single(SentFlags(channel)));
    }
}
