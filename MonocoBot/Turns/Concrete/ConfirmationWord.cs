namespace MonocoBot.Turns;

public static class ConfirmationWord
{
    /// <summary>
    /// Whether a message says the word and nothing else. Its case, the space around it and a closing full stop or
    /// exclamation mark make no difference, so "Send." does what "send" does; any other word does not.
    /// </summary>
    public static bool IsSaidIn(string content, string word)
        => string.Equals(content.Trim().TrimEnd('.', '!').TrimEnd(), word, StringComparison.OrdinalIgnoreCase);
}
