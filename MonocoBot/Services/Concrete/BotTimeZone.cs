using System.Globalization;
using Microsoft.Extensions.Options;
using MonocoBot.Configuration;

namespace MonocoBot.Services;

public class BotTimeZone : IBotTimeZone
{
    private readonly ILogger<BotTimeZone> _logger;

    public BotTimeZone(IOptions<BotOptions> options, ILogger<BotTimeZone> logger)
    {
        _logger = logger;
        Zone = Resolve(options.Value.TimeZone);
    }

    public TimeZoneInfo Zone { get; }

    public DateTimeOffset Now => Local(DateTimeOffset.UtcNow);

    public DateTimeOffset Local(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, Zone);

    /// <remarks>
    /// **Whether an offset was stated is decided by the parser, not by matching the text.** A
    /// pattern test got it wrong both ways and both wrong answers fell through to the host clock,
    /// which is the bug this exists to remove: "12-12-2026" read "-2026" as an offset, and the
    /// legal hour-only form "+02" was not recognised as one at all.
    /// <para>
    /// <c>RoundtripKind</c> reports exactly the distinction needed — <c>Unspecified</c> for a bare
    /// timestamp, <c>Utc</c> for a trailing Z, and <c>Local</c> when an offset was stated and the
    /// parser converted it. Invariant culture throughout, so an ambiguous date like 03/04 does not
    /// swap day and month between machines.
    /// </para>
    /// </remarks>
    public DateTimeOffset? Read(string timestamp)
    {
        if (string.IsNullOrWhiteSpace(timestamp))
            return null;

        if (!DateTime.TryParse(timestamp.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
            return null;

        // An hour this far from the present cannot be represented once an offset is applied, and
        // ScheduleMessage would refuse it anyway. Unreadable is the honest answer.
        try
        {
            return parsed.Kind is DateTimeKind.Unspecified
                ? new DateTimeOffset(parsed, Zone.GetUtcOffset(parsed))
                : new DateTimeOffset(parsed).ToUniversalTime();
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    /// <remarks>
    /// An unknown id falls back to UTC with a warning rather than refusing to start: a bad setting
    /// must not take the bot off Discord, and silence would leave the original bug in place with
    /// nothing to explain it.
    /// </remarks>
    private TimeZoneInfo Resolve(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return TimeZoneInfo.Utc;

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            _logger.LogWarning(exception, "Unknown time zone {TimeZone}; reckoning in UTC instead.", id);

            return TimeZoneInfo.Utc;
        }
    }
}
