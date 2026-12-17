using MonocoBot.Turns;

namespace MonocoBot.Replies;

/// <summary>
/// Addressed messages the bot answers itself, without the model: the forget command, the answer to its question,
/// and saying what became of anything held that the message did not release.
/// </summary>
public interface IAddressedCommands
{
    Task<CommandReply> TryHandleAsync(MessageContext context, ulong messageId, string content, ulong? repliesTo = null);
}
