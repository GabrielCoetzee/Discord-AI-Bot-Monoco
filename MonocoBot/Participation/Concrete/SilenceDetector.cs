namespace MonocoBot.Participation;

/// <summary>
/// Reads the one answer an unprompted turn is allowed to give instead of speaking.
/// </summary>
public static class SilenceDetector
{
    /// <summary>
    /// True when the model declined to say anything.
    /// </summary>
    /// <remarks>
    /// The sentinel must be the whole answer, trimmed. A reply that merely contains the token is
    /// still sent: a leaked sentinel is then a visible oddity to be fixed, rather than a silent
    /// swallowing of a real remark.
    /// <para>
    /// An empty answer counts as silence too. Nothing is owed to anyone on a turn nobody asked
    /// for, so failing quietly is both the right failure and the right choice.
    /// </para>
    /// </remarks>
    public static bool IsSilence(string? text)
        => string.IsNullOrWhiteSpace(text)
        || text.Trim().Equals(Constants.SilenceSentinel, StringComparison.OrdinalIgnoreCase);
}
