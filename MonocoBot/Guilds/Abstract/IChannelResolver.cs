namespace MonocoBot.Guilds;

public interface IChannelResolver
{
    ChannelSearchResult FindCandidates(ulong requesterId, string? channelName, string? serverName);
}
