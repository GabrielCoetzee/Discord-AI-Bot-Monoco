namespace MonocoBot.Turns;

/// <summary>
/// What a turn leaves waiting on the requester's word: an action that runs only if their next message to the bot in
/// the same channel, written once they had been asked, says that word before <see cref="Window"/> passes.
/// </summary>
public interface IPendingConfirmations
{
    TimeSpan Window { get; }

    /// <summary>
    /// Holds <paramref name="action"/> until the requester answers. <paramref name="askedIn"/> is the last message
    /// that showed them what the word would do, and only a message written after it can release what is held.
    /// </summary>
    void Hold(MessageContext context, string word, ulong askedIn, Func<Task<string>> action);

    /// <summary>
    /// Reads the requester's next message to the bot in a channel against what is held for them there: the word
    /// runs what was held under it, and drops everything else held there. A message written before they had been
    /// shown all of what it answers drops that too, whatever it says, and so does one written as a reply to
    /// <paramref name="repliesTo"/>, a message no later than their last answer there.
    /// </summary>
    Task<ConfirmationAnswer> AnswerAsync(MessageContext context, ulong messageId, string content, ulong? repliesTo = null);
}
