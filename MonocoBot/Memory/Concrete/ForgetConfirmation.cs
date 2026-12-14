namespace MonocoBot.Memory;

/// <summary>
/// The reply to the forget command, which clears the facts filed in the requester's own scope, private
/// ones included. Outside a DM it must read the same however many were removed: a count, or any
/// difference between none and some, tells the channel how much was said in private.
/// </summary>
public static class ForgetConfirmation
{
    private const string Remainder =
        "What was shared with a whole server stays there, and the channel's own record remains, as it always will.";

    public static string Describe(int removed, bool isDirectMessage)
        => isDirectMessage
            ? $"\U0001f9f9 Struck the {removed} memory(ies) you entrusted to me from my mind. {Remainder}"
            : $"\U0001f9f9 Struck what you entrusted to me from my mind. {Remainder}";
}
