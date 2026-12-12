using MonocoBot.Models;
using MonocoBot.Services;
using MonocoBot.Tools;
using NSubstitute;

using MonocoBot.Tests.Support;

namespace MonocoBot.Tests.Tools;

public class MessengerToolsTests
{
    private readonly IOutboundMessenger _messenger = Substitute.For<IOutboundMessenger>();
    private readonly MessageContextAccessor _contextAccessor = new();
    private readonly MessengerTools _tools;

    private DateTimeOffset _captured;

    public MessengerToolsTests()
    {
        _contextAccessor.Current = new MessageContext(1001, "Venom", ChannelId: 500, GuildId: 7777);

        _messenger.ScheduleAsync(
                Arg.Any<MessageContext>(),
                Arg.Any<string?>(),
                Arg.Any<string>(),
                Arg.Do<DateTimeOffset>(d => _captured = d),
                Arg.Any<ulong?>(),
                Arg.Any<CancellationToken>())
            .Returns("scheduled");

        _tools = new MessengerTools(_messenger, _contextAccessor, new FixedTimeZone());
    }

    /// <summary>
    /// The facade must actually hand the addressee on, not merely accept one.
    /// </summary>
    /// <remarks>
    /// Everything about addressing is enforced in <c>DiscordOutboundMessenger</c> and tested
    /// there, which leaves the wire from the model to the messenger untested: replacing both
    /// forwarded arguments with <c>null</c> passed the entire suite, and that mutant is the
    /// original bug exactly — the model names someone, nobody is pinged, and the errand reports
    /// itself delivered. Same shape as the ambient tool split, where asserting on the registry
    /// alone left the restriction unenforced.
    /// </remarks>
    [Fact]
    public async Task SendChannelMessage_PassesTheAddresseeToTheMessenger()
    {
        await _tools.SendChannelMessage(500, "hello", 3003);

        await _messenger.Received().SendChannelMessageAsync(
            Arg.Any<MessageContext>(),
            500,
            "hello",
            Arg.Is<ulong?>(id => id == 3003),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ScheduleMessage_PassesTheAddresseeToTheMessenger()
    {
        var when = DateTimeOffset.UtcNow.AddDays(1).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");

        await _tools.ScheduleMessage(when, "the hour has come", toUser: null, addressUserId: 3003);

        await _messenger.Received().ScheduleAsync(
            Arg.Any<MessageContext>(),
            Arg.Any<string?>(),
            "the hour has come",
            Arg.Any<DateTimeOffset>(),
            Arg.Is<ulong?>(id => id == 3003),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ScheduleMessage_TimestampWithoutZone_IsReadInTheBotsOwnZone()
    {
        // Assuming UTC is what made "remind me at 22:00" arrive at midnight. A bare hour is the
        // hour the person said, in the zone live context names to the model.
        var date = DateTimeOffset.UtcNow.AddDays(30).UtcDateTime.Date;

        await _tools.ScheduleMessage($"{date:yyyy-MM-dd}T18:30:00", "remember the duel");

        // 18:30 in UTC+2 is 16:30Z. Reading it as UTC would deliver the reminder two hours late.
        Assert.Equal(new DateTime(date.Year, date.Month, date.Day, 16, 30, 0, DateTimeKind.Utc),
            _captured.UtcDateTime);
    }

    /// <remarks>
    /// Someone naming a time in another zone is still obeyed exactly, which is the only way the
    /// bot can serve anyone outside its configured one.
    /// </remarks>
    [Fact]
    public async Task ScheduleMessage_AnExplicitOffsetIsHonouredAsWritten()
    {
        var date = DateTimeOffset.UtcNow.AddDays(30).UtcDateTime.Date;

        await _tools.ScheduleMessage($"{date:yyyy-MM-dd}T18:30:00+05:30", "remember the duel");

        Assert.Equal(new DateTime(date.Year, date.Month, date.Day, 13, 0, 0, DateTimeKind.Utc),
            _captured.UtcDateTime);
    }

    [Fact]
    public async Task ScheduleMessage_AUtcTimestampIsStillHonoured()
    {
        var date = DateTimeOffset.UtcNow.AddDays(30).UtcDateTime.Date;

        await _tools.ScheduleMessage($"{date:yyyy-MM-dd}T18:30:00Z", "remember the duel");

        Assert.Equal(new DateTime(date.Year, date.Month, date.Day, 18, 30, 0, DateTimeKind.Utc),
            _captured.UtcDateTime);
    }

    [Fact]
    public async Task ScheduleMessage_SlashDateIsReadInvariantlyRegardlessOfHostCulture()
    {
        // Derived from today so the input can never drift past the 365-day ceiling; a fixed
        // month/day in "next year" silently exceeded it when the suite ran early in the year.
        var target = DateTimeOffset.UtcNow.AddDays(30).UtcDateTime.Date;

        await _tools.ScheduleMessage($"{target:MM/dd/yyyy} 18:30", "remember the duel");

        // Invariant culture is MM/dd/yyyy on every host. Under a dd/MM locale the same text would
        // have transposed day and month, which is the drift this guards against.
        Assert.Equal(target.Month, _captured.UtcDateTime.Month);
        Assert.Equal(target.Day, _captured.UtcDateTime.Day);
        Assert.Equal(16, _captured.UtcDateTime.Hour);
    }

    [Fact]
    public async Task ScheduleMessage_PastTimeIsRefused()
    {
        var result = await _tools.ScheduleMessage("2001-01-01T00:00:00Z", "too late");

        Assert.Contains("already passed", result);
        await _messenger.DidNotReceive().ScheduleAsync(
            Arg.Any<MessageContext>(), Arg.Any<string?>(), Arg.Any<string>(), Arg.Any<DateTimeOffset>(), Arg.Any<ulong?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ScheduleMessage_BeyondAYearIsRefused()
    {
        var when = DateTimeOffset.UtcNow.AddDays(400).ToString("o");

        var result = await _tools.ScheduleMessage(when, "much too far");

        Assert.Contains("more than a year", result);
    }

    [Fact]
    public async Task ScheduleMessage_UnparsableTimeIsRefused()
    {
        var result = await _tools.ScheduleMessage("next Tuesday-ish", "vague");

        Assert.Contains("Could not read", result);
    }
}
