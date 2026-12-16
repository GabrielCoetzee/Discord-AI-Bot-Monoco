using MonocoBot.Turns;

namespace MonocoBot.Replies;

/// <summary>
/// Addressed messages the bot answers itself, without the model: a word that releases something held for the
/// requester, the forget command, and saying what became of a held errand the message did not release.
/// </summary>
public interface IAddressedCommands
{
    Task<CommandReply> TryHandleAsync(MessageContext context, ulong messageId, string content, ulong? repliesTo = null);
}
