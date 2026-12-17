namespace MonocoBot.Turns;

/// <summary>
/// What the requester's message did to what was waiting on them: what it released, if anything, the words whatever
/// it dropped was waiting on, the words of what it dropped because it was written before they had seen it all, and the
/// words of what it dropped because the answer was a reply to something they had already answered.
/// </summary>
public record ConfirmationAnswer(
    string? Outcome,
    IReadOnlyList<string> Dropped,
    IReadOnlyList<string> Early,
    IReadOnlyList<string> Misdirected);
