namespace MonocoBot.Models;

public record MessageContext(
    ulong RequesterId,
    string RequesterDisplayName,
    ulong ChannelId,
    ulong? GuildId)
{
    public bool IsDirectMessage => GuildId is null;
}
