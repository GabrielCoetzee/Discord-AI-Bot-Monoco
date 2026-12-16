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
    /// What the turn left goes after the reply, never before it. A held errand's preview is one, and the model
    /// writes its reply after every tool call, so a preview shown first could be followed by a reply imitating it,
    /// and the last thing the requester read before answering would be the model's account of what goes. A reply
    /// that fails takes them with it, so nothing is held that the requester was not shown. They are told the reply's
    /// last message, since anything they hold may only be answered by a message written after it.
    /// </remarks>
    public async Task DeliverAsync(IMessageChannel channel, string reply, ulong replyToId, MessageContext context)
    {
        var lastShown = await _messageSender.SendResponseAsync(channel, reply, replyToId);

        await context.FollowUps.RunAsync(lastShown);
    }
}
