using Discord;
using MonocoBot.Mentions;
using MonocoBot.Replies;
using NSubstitute;

namespace MonocoBot.Tests.Replies;

/// <summary>
/// The sender says which message it sent last, since what the turn holds may only be answered by a message written
/// after it.
/// </summary>
public class MessageSenderTests
{
    [Fact]
    public async Task ItSaysWhichMessageOfASplitReplyWentLast()
    {
        var channel = Substitute.For<IMessageChannel>();
        var rewriter = Substitute.For<IMentionRewriter>();
        var first = Substitute.For<IUserMessage>();
        var last = Substitute.For<IUserMessage>();

        rewriter.Rewrite(Arg.Any<string>()).Returns(call => call.Arg<string>());
        first.Id.Returns(10UL);
        last.Id.Returns(20UL);
        channel.SendMessageAsync(
                Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<Embed>(), Arg.Any<RequestOptions>(), Arg.Any<AllowedMentions>(),
                Arg.Any<MessageReference>(), Arg.Any<MessageComponent>(), Arg.Any<ISticker[]>(), Arg.Any<Embed[]>(),
                Arg.Any<MessageFlags>(), Arg.Any<PollProperties>())
            .Returns(Task.FromResult(first), Task.FromResult(last));

        var lastSent = await new DiscordMessageSender(rewriter).SendResponseAsync(channel, new string('a', 1500) + "\n" + new string('b', 1500));

        Assert.Equal(20UL, lastSent);
    }
}
