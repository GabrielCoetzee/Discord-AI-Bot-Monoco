using MonocoBot.Models;
using MonocoBot.Services;
using MonocoBot.Tools;
using NSubstitute;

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
                Arg.Any<CancellationToken>())
            .Returns("scheduled");

        _tools = new MessengerTools(_messenger, _contextAccessor);
    }

    [Fact]
    public async Task ScheduleMessage_TimestampWithoutZone_IsTreatedAsUtc()
    {
        // The default DateTimeOffset.TryParse honours the host timezone, so on a UTC+2 machine a
        // bare timestamp silently became 16:30Z. Parsing must not depend on where the bot runs.
        var date = DateTimeOffset.UtcNow.AddDays(30).UtcDateTime.Date;
        var when = $"{date:yyyy-MM-dd}T18:30:00";

        await _tools.ScheduleMessage(when, "remember the duel");

        // 18:30 with no zone must mean 18:30 UTC. On a UTC+2 host the unfixed parse yielded 16:30Z.
        Assert.Equal(new DateTime(date.Year, date.Month, date.Day, 18, 30, 0, DateTimeKind.Utc),
            _captured.UtcDateTime);
    }

    [Fact]
    public async Task ScheduleMessage_ExplicitZuluIsUnchanged()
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
        Assert.Equal(18, _captured.UtcDateTime.Hour);
    }

    [Fact]
    public async Task ScheduleMessage_PastTimeIsRefused()
    {
        var result = await _tools.ScheduleMessage("2001-01-01T00:00:00Z", "too late");

        Assert.Contains("already passed", result);
        await _messenger.DidNotReceive().ScheduleAsync(
            Arg.Any<MessageContext>(), Arg.Any<string?>(), Arg.Any<string>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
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
