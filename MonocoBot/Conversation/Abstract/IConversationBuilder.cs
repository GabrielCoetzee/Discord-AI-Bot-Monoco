using Discord;
using Microsoft.Extensions.AI;
using MonocoBot.Replies;

namespace MonocoBot.Conversation;

public interface IConversationBuilder
{
    /// <summary>Builds the prompt for a turn where someone spoke to the bot.</summary>
    Task<List<ChatMessage>> BuildAddressedAsync(
        MessageContext context,
        IMessageChannel channel,
        IMessage triggeringMessage,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Builds the prompt for a turn nobody asked for, where staying silent is a valid answer.
    /// </summary>
    Task<List<ChatMessage>> BuildAmbientAsync(
        MessageContext context,
        IMessageChannel channel,
        IMessage triggeringMessage,
        CancellationToken cancellationToken = default);
}
