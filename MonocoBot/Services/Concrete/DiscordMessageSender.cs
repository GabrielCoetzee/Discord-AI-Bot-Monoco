using Discord;
using Discord.WebSocket;

namespace MonocoBot.Services;

public class DiscordMessageSender : IMessageSender
{
    public async Task SendResponseAsync(ISocketMessageChannel channel, string text, ulong? replyToId = null)
    {
        var chunks = MessageSplitter.Split(text);
        var isFirst = true;

        foreach (var chunk in chunks)
        {
            var reference = isFirst && replyToId is not null
                ? new MessageReference(replyToId.Value)
                : null;

            await channel.SendMessageAsync(chunk, messageReference: reference);

            isFirst = false;
        }
    }
}
