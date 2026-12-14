namespace MonocoBot.Replies;

public record MessageContext(
    ulong RequesterId,
    string RequesterDisplayName,
    ulong ChannelId,
    ulong? GuildId,
    bool IsUnprompted = false)
{
    public bool IsDirectMessage => GuildId is null;
}
