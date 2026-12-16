namespace MonocoBot.Replies;

/// <summary>
/// What the bot says to an addressed message before the model is asked, if anything, and whether that answers it.
/// </summary>
public record CommandReply(string? Text, bool IsAnswered)
{
    public static readonly CommandReply Nothing = new(null, false);

    public static CommandReply Answer(string text) => new(text, true);

    /// <summary>
    /// Said in passing, with the model still answering the message.
    /// </summary>
    public static CommandReply Aside(string text) => new(text, false);
}
