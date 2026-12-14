namespace MonocoBot.Replies;

/// <summary>
/// Why a reply was produced. Recorded against token usage so the cost of unprompted participation
/// can be separated from the cost of answering someone.
/// </summary>
public enum ReplyTrigger
{
    Addressed,
    Ambient
}
