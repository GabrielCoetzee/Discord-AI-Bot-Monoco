namespace MonocoBot.Memory;

/// <summary>
/// What the forget command says: the question it asks first, and what it struck once answered. It clears the
/// facts filed in the requester's own scope, private ones included. Outside a DM both must read the same however
/// many there were: a count, or any difference between none and some, tells the channel how much was said in
/// private.
/// </summary>
public static class ForgetConfirmation
{
    public const string Word = "forget me";

    private const string Remainder =
        "What was shared with a whole server stays there, and the channel's own record remains, as it always will.";

    /// <remarks>
    /// Outside a DM only a message addressed to the bot answers, and a reply to this one is, so that is what it asks
    /// for: a bare "forget me" typed into a server channel would reach nothing.
    /// </remarks>
    public static string Ask(TimeSpan window, bool isDirectMessage)
        => $"\U0001f9f9 {(isDirectMessage ? "Answer" : "Reply to this with")} `{Word}` within {window.TotalMinutes:0} minutes and I will strike from my mind everything you entrusted to me. "
         + $"Say anything else to me and nothing is struck. {Remainder}";

    public static string Describe(int removed, bool isDirectMessage)
        => isDirectMessage
            ? $"\U0001f9f9 Struck the {removed} memory(ies) you entrusted to me from my mind. {Remainder}"
            : $"\U0001f9f9 Struck what you entrusted to me from my mind. {Remainder}";
}
