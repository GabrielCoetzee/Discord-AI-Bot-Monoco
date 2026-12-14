namespace MonocoBot.Conversation;

public record ChannelMessage(
    ulong Id,
    ulong AuthorId,
    string AuthorDisplayName,
    bool IsSelf,
    string Content,
    DateTimeOffset TimestampUtc,
    IReadOnlyList<ChannelParticipant> Mentioned,
    IReadOnlyList<ChannelAttachment>? Attachments = null)
{
    public IReadOnlyList<ChannelAttachment> Attachments { get; init; } = Attachments ?? [];
}
