namespace MonocoBot;

public static class Constants
{
    public const int DiscordMaxMessageLength = 2000;

    public const string BotUserAgent = "MonocoBot/1.0";

    public const string BrowserUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    /// <summary>
    /// What the model answers with on an unprompted turn when it has nothing worth saying.
    /// </summary>
    /// <remarks>
    /// Matched exactly, after trimming: a reply that merely contains the token is still sent, so a
    /// leaked sentinel shows up as a visible oddity rather than silently swallowing a real message.
    /// </remarks>
    public const string SilenceSentinel = "[silence]";
}
