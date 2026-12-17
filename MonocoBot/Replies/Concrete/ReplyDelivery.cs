using Discord;
using MonocoBot.Turns;

namespace MonocoBot.Replies;

public class ReplyDelivery : IReplyDelivery
{
    private readonly IMessageSender _messageSender;

    public ReplyDelivery(IMessageSender messageSender)
    {
        _messageSender = messageSender;
    }

    /// <remarks>
    /// What the turn left goes after the reply, never before it. A reply that fails takes them with it, so nothing is
    /// held on a question the requester was not shown. They are told the reply's last message, since anything they
    /// hold may only be answered by a message written after it.
    /// </remarks>
    public async Task DeliverAsync(IMessageChannel channel, string reply, ulong replyToId, MessageContext context)
    {
        var lastShown = await _messageSender.SendResponseAsync(channel, reply, replyToId);

        await context.FollowUps.RunAsync(lastShown);
    }
}
