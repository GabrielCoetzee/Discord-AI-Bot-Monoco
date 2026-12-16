using Discord;

namespace MonocoBot.Replies;

public interface IMessageSender
{
    /// <summary>
    /// Sends a reply, splitting it if it exceeds Discord's limit, and returns the id of the last message sent. With
    /// no <paramref name="replyToId"/> the message stands on its own, which is how an unprompted remark should arrive.
    /// </summary>
    Task<ulong> SendResponseAsync(IMessageChannel channel, string text, ulong? replyToId = null);
}
