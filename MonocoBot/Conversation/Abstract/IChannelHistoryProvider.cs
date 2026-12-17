using Discord;

namespace MonocoBot.Conversation;

public interface IChannelHistoryProvider
{
    Task<IReadOnlyList<ChannelMessage>> GetRecentAsync(
        IMessageChannel channel,
        int count,
        ulong? beforeMessageId = null,
        CancellationToken cancellationToken = default);

    ChannelMessage Describe(IMessage message);
}
