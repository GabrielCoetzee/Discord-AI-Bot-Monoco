using MonocoBot.Models;

namespace MonocoBot.Services;

public interface IChannelResolver
{
    ChannelSearchResult FindCandidates(ulong requesterId, string? channelName, string? serverName);
}
