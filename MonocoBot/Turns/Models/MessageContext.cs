namespace MonocoBot.Turns;

public record MessageContext(
    ulong RequesterId,
    string RequesterDisplayName,
    ulong ChannelId,
    ulong? GuildId,
    bool IsUnprompted = false)
{
    public bool IsDirectMessage => GuildId is null;

    public TurnLinks Links { get; } = new();

    public TurnFollowUps FollowUps { get; } = new();
}
