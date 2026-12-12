namespace MonocoBot.Models;

public record ChannelMessage(
    ulong Id,
    ulong AuthorId,
    string AuthorDisplayName,
    bool IsSelf,
    string Content,
    DateTimeOffset TimestampUtc,
    IReadOnlyList<ChannelParticipant> Mentioned);
