using MonocoBot.Services;

namespace MonocoBot.Tests.Support;

/// <summary>
/// A fixed zone and a fixed instant, so a test that is not about time does not depend on the clock.
/// </summary>
public class FixedTimeZone(TimeZoneInfo? zone = null, DateTimeOffset? now = null) : IBotTimeZone
{
    public static readonly TimeZoneInfo Johannesburg =
        TimeZoneInfo.CreateCustomTimeZone("Africa/Johannesburg", TimeSpan.FromHours(2), "Africa/Johannesburg", "SAST");

    public TimeZoneInfo Zone { get; } = zone ?? Johannesburg;

    public DateTimeOffset Now { get; } = now ?? new DateTimeOffset(2026, 12, 13, 21, 45, 0, TimeSpan.FromHours(2));

    public DateTimeOffset Local(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, Zone);

    public DateTimeOffset? Read(string timestamp)
        => new BotTimeZone(
            Microsoft.Extensions.Options.Options.Create(new MonocoBot.Configuration.BotOptions { TimeZone = Zone.Id }),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<BotTimeZone>.Instance).Read(timestamp);
}
