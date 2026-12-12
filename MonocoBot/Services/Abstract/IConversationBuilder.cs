using Discord;
using Microsoft.Extensions.AI;
using MonocoBot.Models;

namespace MonocoBot.Services;

public interface IConversationBuilder
{
    Task<List<ChatMessage>> BuildAsync(
        MessageContext context,
        IMessageChannel channel,
        IMessage triggeringMessage,
        CancellationToken cancellationToken = default);
}
