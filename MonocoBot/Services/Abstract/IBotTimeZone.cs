namespace MonocoBot.Services;

/// <summary>
/// The timezone the bot reads and writes times in.
/// </summary>
/// <remarks>
/// Discord tells us nothing about where anybody is, so there is no per-person answer to resolve:
/// a configured zone is the only thing available. Asked to "remind me at 22:00" the bot was told
/// the time in UTC, wrote the timestamp in UTC, and the reminder arrived at midnight — two hours
/// late for the person who asked and for everyone they talk to.
/// <para>
/// Someone in another zone can still be accommodated, but only by saying so: a remembered fact
/// reaches live context and the model can reckon from it. The setting is what stops the common
/// case being wrong by default.
/// </para>
/// </remarks>
public interface IBotTimeZone
{
    TimeZoneInfo Zone { get; }

    /// <summary>
    /// The current time where the bot reckons it is.
    /// </summary>
    DateTimeOffset Now { get; }

    /// <summary>
    /// An instant as a wall clock where the bot reckons it is.
    /// </summary>
    /// <remarks>
    /// Needed wherever a time is shown back to someone. Confirming an errand as "20:00 UTC" to a
    /// person who said 22:00 reads as a mistake, and the model relays the confirmation verbatim.
    /// </remarks>
    DateTimeOffset Local(DateTimeOffset instant);

    /// <summary>
    /// Reads a timestamp the model wrote, as an instant.
    /// </summary>
    /// <remarks>
    /// A timestamp carrying its own offset is honoured as written; one without is read in
    /// <see cref="Zone"/> rather than in UTC or in whatever the host happens to be set to.
    /// </remarks>
    DateTimeOffset? Read(string timestamp);
}
