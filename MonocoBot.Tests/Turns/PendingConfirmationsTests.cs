using Microsoft.Extensions.Logging;
using MonocoBot.Tests.Support;
using MonocoBot.Turns;

namespace MonocoBot.Tests.Turns;

/// <summary>
/// What is held runs only if the requester's next message where it was asked for is the word, before the window
/// closes.
/// </summary>
public class PendingConfirmationsTests
{
    private const ulong RequesterId = 1001;
    private const ulong SomeoneElseId = 2002;
    private const ulong ChannelId = 500;

    /// <summary>
    /// The last message that showed the requester what the word would do, and two of theirs written either side of it.
    /// Discord's ids rise with the time a message was written.
    /// </summary>
    private const ulong Asked = 100;
    private const ulong WrittenBefore = 99;
    private const ulong WrittenAfter = 101;

    private static readonly MessageContext Requester = new(RequesterId, "Venom", ChannelId, GuildId: null);

    /// <summary>
    /// Stated here rather than read back from <see cref="PendingConfirmations.Window"/>, so a change to how long
    /// the requester has fails a test instead of passing them all.
    /// </summary>
    private static readonly TimeSpan TenMinutes = TimeSpan.FromMinutes(10);

    private readonly SteppedClock _clock = new();
    private readonly RecordingLogger<PendingConfirmations> _logger = new();
    private readonly PendingConfirmations _confirmations;
    private readonly List<string> _ran = [];

    public PendingConfirmationsTests()
    {
        _confirmations = new PendingConfirmations(_clock, _logger);
    }

    private async Task<string?> ReleasedBy(MessageContext context, string said)
        => (await _confirmations.AnswerAsync(context, WrittenAfter, said)).Outcome;

    private void Hold(string word, Func<Task<string>> action) => _confirmations.Hold(Requester, word, Asked, action);

    private Func<Task<string>> Action(string name) => () =>
    {
        _ran.Add(name);

        return Task.FromResult($"{name} done");
    };

    [Fact]
    public async Task TheWordRunsWhatWasHeld()
    {
        Hold("send", Action("post"));

        var outcome = await ReleasedBy(Requester, "send");

        Assert.Equal("post done", outcome);
        Assert.Equal(["post"], _ran);
    }

    [Theory]
    [InlineData("  SEND ")]
    [InlineData("Send.")]
    [InlineData("send!")]
    [InlineData("send !")]
    public async Task TheWordIsReadWhateverItsCaseSurroundingSpaceAndClosingStop(string said)
    {
        Hold("send", Action("post"));

        Assert.NotNull(await ReleasedBy(Requester, said));
    }

    /// <remarks>
    /// Someone who corrects a held message, or says "clear" twice, must not have both versions carried out by
    /// one word, so whatever their next message is, it is the answer.
    /// </remarks>
    [Theory]
    [InlineData("send it")]
    [InlineData("actually, say it more kindly")]
    [InlineData("clear")]
    public async Task AnythingElseDropsIt(string said)
    {
        Hold("send", Action("post"));

        Assert.Null(await ReleasedBy(Requester, said));
        Assert.Null(await ReleasedBy(Requester, "send"));
        Assert.Empty(_ran);
    }

    /// <remarks>
    /// Said, so that the model is never left to read "yes, send it" beneath a preview and guess what became of it.
    /// </remarks>
    [Fact]
    public async Task WhatIsDroppedIsNamedByTheWordItWaitedOn()
    {
        Hold("send", Action("post"));
        Hold("send", Action("another post"));

        var answer = await _confirmations.AnswerAsync(Requester, WrittenAfter, "yes, send it");

        Assert.Null(answer.Outcome);
        Assert.Equal(["send"], answer.Dropped);
    }

    [Fact]
    public async Task WhatIsReleasedIsNotAlsoDropped()
    {
        Hold("send", Action("post"));
        Hold("forget me", Action("forget"));

        var answer = await _confirmations.AnswerAsync(Requester, WrittenAfter, "send");

        Assert.Equal("post done", answer.Outcome);
        Assert.Equal(["forget me"], answer.Dropped);
    }

    [Fact]
    public async Task NothingIsDroppedWhenNothingWasWaiting()
    {
        var answer = await _confirmations.AnswerAsync(Requester, WrittenAfter, "send");

        Assert.Null(answer.Outcome);
        Assert.Empty(answer.Dropped);
    }

    [Fact]
    public async Task ALapsedHoldIsNotReportedAsDropped()
    {
        Hold("send", Action("post"));

        _clock.Advance(TenMinutes);

        Assert.Empty((await _confirmations.AnswerAsync(Requester, WrittenAfter, "something else")).Dropped);
    }

    /// <remarks>
    /// The bot handles one message at a time, so whatever the requester typed while a turn was still running reaches
    /// it only after that turn has held what it shows, and would otherwise answer something they never saw.
    /// </remarks>
    [Theory]
    [InlineData("send")]
    [InlineData("actually, say it more kindly")]
    public async Task AnAnswerWrittenBeforeItWasAllShownDropsIt(string said)
    {
        Hold("send", Action("post"));

        var answer = await _confirmations.AnswerAsync(Requester, WrittenBefore, said);

        Assert.Null(answer.Outcome);
        Assert.Equal(["send"], answer.Early);
        Assert.Empty(answer.Dropped);
        Assert.Null(await ReleasedBy(Requester, "send"));
        Assert.Empty(_ran);
    }

    [Fact]
    public async Task OnlyWhatWasShownBeforeTheAnswerWasWrittenIsReleasedByIt()
    {
        _confirmations.Hold(Requester, "send", Asked, Action("seen"));
        _confirmations.Hold(Requester, "send", WrittenAfter + 1, Action("not yet seen"));

        var answer = await _confirmations.AnswerAsync(Requester, WrittenAfter, "send");

        Assert.Equal("seen done", answer.Outcome);
        Assert.Equal(["send"], answer.Early);
        Assert.Equal(["seen"], _ran);
    }

    /// <remarks>
    /// A reminder the model scheduled into the DM, arriving after the preview, could claim in the bot's voice that
    /// something else would go, and the requester's word would answer it instead.
    /// </remarks>
    [Fact]
    public async Task AnAnswerWrittenAfterAnInterjectionDropsWhatItCameAfter()
    {
        Hold("send", Action("post"));
        _confirmations.NoteInterjection(ChannelId, Asked + 1);

        var answer = await _confirmations.AnswerAsync(Requester, Asked + 2, "send");

        Assert.Null(answer.Outcome);
        Assert.Equal(["send"], answer.Interrupted);
        Assert.Empty(answer.Early);
        Assert.Empty(answer.Dropped);
        Assert.Empty(_ran);
    }

    /// <remarks>
    /// What is held was shown after the requester's last answer, so a reply to that answer or anything before it
    /// answers something already settled, such as a preview that was dropped.
    /// </remarks>
    [Theory]
    [InlineData(Asked - 1)]
    [InlineData(Asked - 50)]
    public async Task AReplyToWhatWasAlreadyAnsweredDropsWhatIsHeld(ulong repliesTo)
    {
        await _confirmations.AnswerAsync(Requester, Asked - 1, "a question");
        Hold("send", Action("post"));

        var answer = await _confirmations.AnswerAsync(Requester, Asked + 1, "send", repliesTo);

        Assert.Null(answer.Outcome);
        Assert.Equal(["send"], answer.Misdirected);
        Assert.Empty(answer.Dropped);
        Assert.Empty(_ran);
    }

    [Theory]
    [InlineData(Asked)]
    [InlineData(null)]
    public async Task AReplyToWhatIsHeldReleasesIt(ulong? repliesTo)
    {
        await _confirmations.AnswerAsync(Requester, Asked - 1, "a question");
        Hold("send", Action("post"));

        var answer = await _confirmations.AnswerAsync(Requester, Asked + 1, "send", repliesTo);

        Assert.Equal("post done", answer.Outcome);
        Assert.Empty(answer.Misdirected);
    }

    [Fact]
    public async Task OnlyTheRequestersOwnLastAnswerThereSettlesWhatTheyReplyTo()
    {
        await _confirmations.AnswerAsync(Requester with { ChannelId = ChannelId + 1 }, Asked - 1, "elsewhere");
        await _confirmations.AnswerAsync(Requester with { RequesterId = RequesterId + 1 }, Asked - 1, "someone else");
        Hold("send", Action("post"));

        var answer = await _confirmations.AnswerAsync(Requester, Asked + 1, "send", Asked - 2);

        Assert.Equal("post done", answer.Outcome);
    }

    [Fact]
    public async Task AnAnswerIsRememberedLongerThanAnythingHeldAfterIt()
    {
        await _confirmations.AnswerAsync(Requester, Asked - 1, "a question");
        _clock.Advance(_confirmations.Window - TimeSpan.FromSeconds(1));
        Hold("send", Action("post"));
        _clock.Advance(_confirmations.Window - TimeSpan.FromSeconds(2));

        var answer = await _confirmations.AnswerAsync(Requester, Asked + 1, "send", Asked - 1);

        Assert.Equal(["send"], answer.Misdirected);
    }

    [Theory]
    [InlineData(ChannelId, Asked - 1)]
    [InlineData(ChannelId, Asked + 3)]
    [InlineData(ChannelId + 1, Asked + 1)]
    public async Task AnInterjectionOnlyCountsBetweenWhatAskedAndTheAnswerWhereItWasAsked(ulong channelId, ulong posted)
    {
        Hold("send", Action("post"));
        _confirmations.NoteInterjection(channelId, posted);

        var answer = await _confirmations.AnswerAsync(Requester, Asked + 2, "send");

        Assert.Equal("post done", answer.Outcome);
        Assert.Empty(answer.Interrupted);
    }

    [Fact]
    public async Task AnInterjectionIsRememberedLongerThanAnythingItCouldComeAfter()
    {
        _confirmations.NoteInterjection(ChannelId, Asked + 1);
        _clock.Advance(TenMinutes - TimeSpan.FromSeconds(1));
        _confirmations.Hold(Requester, "send", Asked, Action("post"));
        _clock.Advance(TenMinutes - TimeSpan.FromSeconds(1));

        var answer = await _confirmations.AnswerAsync(Requester, Asked + 2, "send");

        Assert.Equal(["send"], answer.Interrupted);
    }

    [Fact]
    public async Task NobodyElseCanAnswerForTheRequester()
    {
        Hold("send", Action("post"));

        Assert.Null(await ReleasedBy(Requester with { RequesterId = SomeoneElseId }, "send"));
        Assert.Empty(_ran);
        Assert.NotNull(await ReleasedBy(Requester, "send"));
    }

    [Fact]
    public async Task WhatIsSaidInAnotherChannelIsNoAnswer()
    {
        Hold("send", Action("post"));

        Assert.Null(await ReleasedBy(Requester with { ChannelId = 600, GuildId = 7777 }, "send"));
        Assert.Empty(_ran);
        Assert.NotNull(await ReleasedBy(Requester, "send"));
    }

    [Fact]
    public async Task ItRunsOnlyOnce()
    {
        Hold("send", Action("post"));

        await ReleasedBy(Requester, "send");

        Assert.Null(await ReleasedBy(Requester, "send"));
        Assert.Equal(["post"], _ran);
    }

    [Fact]
    public async Task ItCanStillBeReleasedJustBeforeTheWindowCloses()
    {
        Hold("send", Action("post"));

        _clock.Advance(TenMinutes - TimeSpan.FromSeconds(1));

        Assert.NotNull(await ReleasedBy(Requester, "send"));
    }

    [Fact]
    public async Task ItLapsesWhenTheWindowCloses()
    {
        Hold("send", Action("post"));

        _clock.Advance(TenMinutes);

        Assert.Null(await ReleasedBy(Requester, "send"));
        Assert.Empty(_ran);
    }

    [Fact]
    public async Task EverythingHeldUnderTheWordIsReleasedInTheOrderItWasHeld()
    {
        Hold("send", Action("first"));
        Hold("send", Action("second"));

        var outcome = await ReleasedBy(Requester, "send");

        Assert.Equal("first done\nsecond done", outcome);
        Assert.Equal(["first", "second"], _ran);
    }

    [Fact]
    public async Task OnlyWhatTheWordNamesRunsAndTheRestIsDropped()
    {
        Hold("send", Action("post"));
        Hold("forget me", Action("forget"));

        await ReleasedBy(Requester, "send");

        Assert.Null(await ReleasedBy(Requester, "forget me"));
        Assert.Equal(["post"], _ran);
    }

    [Fact]
    public async Task AFailedActionIsReportedAndLoggedRatherThanThrown()
    {
        Hold("send", () => throw new InvalidOperationException("gateway gone"));

        var outcome = await ReleasedBy(Requester, "send");

        Assert.StartsWith("❌", outcome);
        Assert.Contains(_logger.Entries, e => e.Level == LogLevel.Error && Equals(e.Property("RequesterId"), RequesterId));
    }

    [Fact]
    public async Task OneFailureDoesNotCostWhatWasHeldAfterIt()
    {
        Hold("send", () => throw new InvalidOperationException("gateway gone"));
        Hold("send", Action("second"));

        var outcome = await ReleasedBy(Requester, "send");

        Assert.EndsWith("second done", outcome);
        Assert.Equal(["second"], _ran);
    }
}
