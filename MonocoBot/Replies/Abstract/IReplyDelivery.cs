using Discord;
using MonocoBot.Turns;

namespace MonocoBot.Replies;

/// <summary>
/// Sends the answer to an addressed turn, the model's or a command's, then whatever the turn left to follow it.
/// </summary>
public interface IReplyDelivery
{
    Task DeliverAsync(IMessageChannel channel, string reply, ulong replyToId, MessageContext context);
}
