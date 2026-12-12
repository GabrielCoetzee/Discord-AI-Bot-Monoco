using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MonocoBot.Configuration;
using MonocoBot.Services;
using Xunit;

namespace MonocoBot.Tests.Services;

/// <summary>
/// Times anyone names are theirs, not the server's.
/// </summary>
/// <remarks>
/// Asked to "remind me at 22:00" the bot was shown the time in UTC, wrote the timestamp in UTC,
/// and the reminder arrived at midnight. App Service runs in UTC, so trusting the host clock is
/// the same bug in different clothes.
/// </remarks>
public class BotTimeZoneTests
{
    private static BotTimeZone Zone(string id = "Africa/Johannesburg")
        => new(Options.Create(new BotOptions { TimeZone = id }), NullLogger<BotTimeZone>.Instance);

    [Fact]
    public void ABareTimestampIsReadInTheConfiguredZone()
        => Assert.Equal(
            new DateTimeOffset(2026, 12, 13, 20, 0, 0, TimeSpan.Zero),
            Zone().Read("2026-12-13T22:00:00")!.Value.ToUniversalTime());

    [Fact]
    public void ABareTimestampWithNoSecondsIsReadToo()
        => Assert.Equal(
            new DateTimeOffset(2026, 12, 13, 20, 0, 0, TimeSpan.Zero),
            Zone().Read("2026-12-13 22:00")!.Value.ToUniversalTime());

    /// <remarks>
    /// The only way to serve anybody outside the configured zone, so it must be obeyed exactly.
    /// </remarks>
    [Theory]
    [InlineData("2026-12-13T22:00:00Z", 22)]
    [InlineData("2026-12-13T22:00:00+00:00", 22)]
    [InlineData("2026-12-13T22:00:00+05:30", 16)]
    [InlineData("2026-12-13T22:00:00-03:00", 1)]
    public void AStatedOffsetIsHonouredAsWritten(string written, int expectedUtcHour)
        => Assert.Equal(expectedUtcHour, Zone().Read(written)!.Value.ToUniversalTime().Hour);

    /// <summary>
    /// A stated offset fixes the instant, so the configured zone cannot change the answer.
    /// </summary>
    /// <remarks>
    /// Asserted across two zones rather than against a literal, because reading an offset through
    /// the host clock and then reapplying the configured one is lossless on a host that happens to
    /// sit in that zone — so a literal would pass on this machine and fail in App Service.
    /// </remarks>
    [Theory]
    [InlineData("2026-12-13T22:00:00Z")]
    [InlineData("2026-12-13T22:00:00+05:30")]
    [InlineData("2026-12-13T22:00:00-03:00")]
    public void AStatedOffsetMeansTheSameInstantWhateverZoneIsConfigured(string written)
        => Assert.Equal(Zone("Asia/Kolkata").Read(written), Zone("America/New_York").Read(written));

    /// <remarks>
    /// The mirror of the above: a bare hour must move with the configured zone, or the setting is
    /// doing nothing.
    /// </remarks>
    [Fact]
    public void ABareTimestampMovesWithTheConfiguredZone()
        => Assert.NotEqual(Zone("Asia/Kolkata").Read("2026-12-13T22:00:00"), Zone("America/New_York").Read("2026-12-13T22:00:00"));

    /// <remarks>
    /// A pattern test read "-2026" as an offset and missed the legal hour-only "+02", and both
    /// wrong answers fell through to the host clock — the bug this exists to remove. The parser
    /// reports the distinction, so nothing matches the text any more.
    /// </remarks>
    [Fact]
    public void ADateWhoseYearLooksLikeAnOffsetIsStillReadInTheZone()
        => Assert.Equal(
            new DateTimeOffset(2026, 12, 11, 22, 0, 0, TimeSpan.Zero),
            Zone().Read("12-12-2026")!.Value.ToUniversalTime());

    [Fact]
    public void AnHourOnlyOffsetIsRecognisedAsAnOffset()
        => Assert.Equal(Zone("Asia/Kolkata").Read("2026-12-13T22:00:00+02"), Zone("America/New_York").Read("2026-12-13T22:00:00+02"));

    /// <remarks>
    /// Applying the offset to a year-1 timestamp throws out of range, on a path that runs after
    /// the hourly permit is spent. Unreadable is the honest answer, and the tool already says so.
    /// </remarks>
    [Theory]
    [InlineData("Africa/Johannesburg", "0001-01-01T00:00:00")]
    [InlineData("America/New_York", "9999-12-31T23:59:59")]
    public void ATimestampTooFarOutToRepresentIsRefusedRatherThanThrown(string id, string written)
        => Assert.Null(Zone(id).Read(written));

    [Theory]
    [InlineData("tomorrow at eight")]
    [InlineData("")]
    [InlineData("   ")]
    public void SomethingThatIsNotATimestampIsRefused(string written)
        => Assert.Null(Zone().Read(written));

    /// <remarks>
    /// A bad setting must not take the bot off Discord, and falling back silently would leave the
    /// original bug in place with nothing in the log to explain it.
    /// </remarks>
    [Fact]
    public void AnUnknownZoneFallsBackToUtc()
        => Assert.Equal(TimeZoneInfo.Utc, Zone("Middle/Earth").Zone);

    [Fact]
    public void TheCurrentTimeIsReportedInTheConfiguredZone()
        => Assert.Equal(TimeSpan.FromHours(2), Zone().Now.Offset);
}
