using Discord;
using MonocoBot.Models;

namespace MonocoBot.Services;

public interface IChannelHistoryProvider
{
    Task<IReadOnlyList<ChannelMessage>> GetRecentAsync(
        IMessageChannel channel,
        int count,
        ulong? beforeMessageId = null,
        CancellationToken cancellationToken = default);

    ChannelMessage Describe(IMessage message);
}
