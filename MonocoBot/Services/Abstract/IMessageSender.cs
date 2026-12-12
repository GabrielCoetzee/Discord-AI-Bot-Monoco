using Discord.WebSocket;

namespace MonocoBot.Services;

public interface IMessageSender
{
    /// <summary>
    /// Sends a reply, splitting it if it exceeds Discord's limit. With no <paramref name="replyToId"/>
    /// the message stands on its own, which is how an unprompted remark should arrive.
    /// </summary>
    Task SendResponseAsync(ISocketMessageChannel channel, string text, ulong? replyToId = null);
}
