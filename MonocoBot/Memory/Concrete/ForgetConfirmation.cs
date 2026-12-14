namespace MonocoBot.Memory;

/// <summary>
/// The reply to the forget command, which clears every user-scope fact, private ones included.
/// Outside a DM it must read the same however many were removed: a count, or any difference between
/// none and some, tells the channel how much was said in private.
/// </summary>
public static class ForgetConfirmation
{
    private const string Remainder = "The channel's own record remains, as it always will.";

    public static string Describe(int removed, bool isDirectMessage)
        => isDirectMessage
            ? $"\U0001f9f9 Struck {removed} memory(ies) of you from my mind. {Remainder}"
            : $"\U0001f9f9 Struck every memory of you from my mind. {Remainder}";
}
