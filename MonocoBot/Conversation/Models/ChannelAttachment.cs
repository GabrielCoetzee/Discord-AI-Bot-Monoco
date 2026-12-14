namespace MonocoBot.Conversation;

/// <summary>
/// A file hung off a channel message, carried as data rather than baked into the message text.
/// </summary>
/// <remarks>
/// Only the consumer knows what it can do with a file: the conversation builder can show the
/// model an image it managed to fetch, while a tool returning plain text can never show one at
/// all. Describing the attachment in <see cref="ChannelMessage.Content"/> would force one wording
/// on both, and the wrong one would tell the model it cannot see a picture it is looking at.
/// </remarks>
public record ChannelAttachment(
    ulong Id,
    string Filename,
    string? ContentType,
    string Url,
    int SizeBytes);
