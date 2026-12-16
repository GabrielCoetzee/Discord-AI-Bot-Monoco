namespace MonocoBot.Errands;

/// <summary>
/// An errand waiting on the requester's word: where it would go, the text that would go there, and what sends it.
/// </summary>
public record HeldErrand(Passage Destination, Passage Content, Func<Task<string>> Release);
