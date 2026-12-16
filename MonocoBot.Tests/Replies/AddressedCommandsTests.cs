using Microsoft.Extensions.Logging.Abstractions;
using MonocoBot.Memory;
using MonocoBot.Replies;
using MonocoBot.Tests.Support;
using MonocoBot.Turns;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace MonocoBot.Tests.Replies;

/// <summary>
/// The forget command asks before it clears, and whatever becomes of something held, released, dropped or never
/// there, is said here, by code, rather than left for the model to guess.
/// </summary>
/// <remarks>
/// A bare "clear" or "reset" answering anything the bot said used to wipe every memory on the spot.
/// </remarks>
public class AddressedCommandsTests
{
    private const ulong RequesterId = 1001;

    private const string DroppedUnseenSend =
        "\U0001f5d1\ufe0f Dropped: you wrote before I had finished showing what was waiting on `send`, so it was not done.";

    private readonly MessageContext _inAChannel = new(RequesterId, "Venom", ChannelId: 500, GuildId: 7777);
    private readonly MessageContext _inADirectMessage = new(RequesterId, "Venom", ChannelId: 600, GuildId: null);

    private readonly IMemoryStore _store = Substitute.For<IMemoryStore>();
    private readonly SteppedClock _clock = new();
    private readonly PendingConfirmations _confirmations;
    private readonly AddressedCommands _commands;

    /// <summary>
    /// The id of the latest message in the conversation, the requester's or the bot's. Discord's ids rise with the
    /// time a message was written.
    /// </summary>
    private ulong _latest;

    public AddressedCommandsTests()
    {
        _store.ClearAsync(MemoryScope.User, RequesterId, Arg.Any<CancellationToken>()).Returns(3);
        _confirmations = new PendingConfirmations(_clock, NullLogger<PendingConfirmations>.Instance);
        _commands = new AddressedCommands(_confirmations, _store, NullLogger<AddressedCommands>.Instance);
    }

    /// <summary>
    /// The requester says something and is answered as <c>ReplyDelivery</c> answers: the reply, then what the turn
    /// left to follow it, told the reply's id.
    /// </summary>
    private async Task<CommandReply> SayAsync(MessageContext context, string said)
    {
        var reply = await _commands.TryHandleAsync(context, ++_latest, said);

        await context.FollowUps.RunAsync(++_latest);

        return reply;
    }

    /// <summary>
    /// A message held in the DM, its preview the latest message there.
    /// </summary>
    private void HoldAMessage()
        => _confirmations.Hold(_inADirectMessage, "send", ++_latest, () => Task.FromResult("Delivered privately to duke."));

    [Theory]
    [InlineData("clear")]
    [InlineData("reset")]
    [InlineData("forget me")]
    [InlineData("  RESET ")]
    [InlineData("Clear.")]
    public async Task TheForgetCommandOnlyAsks(string said)
    {
        var reply = await SayAsync(_inAChannel, said);

        Assert.Equal(CommandReply.Answer(ForgetConfirmation.Ask(_confirmations.Window, isDirectMessage: false)), reply);
        await _store.DidNotReceive().ClearAsync(Arg.Any<MemoryScope>(), Arg.Any<ulong>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SayingTheWordBackClearsAndSaysAsMuchAsThePlaceAllows(bool inADirectMessage)
    {
        var context = inADirectMessage ? _inADirectMessage : _inAChannel;

        await SayAsync(context, "clear");
        var reply = await SayAsync(context, ForgetConfirmation.Word);

        Assert.Equal(CommandReply.Answer(ForgetConfirmation.Describe(3, inADirectMessage)), reply);
        await _store.Received(1).ClearAsync(MemoryScope.User, RequesterId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ASecondClearAsksAgainRatherThanClearing()
    {
        await SayAsync(_inAChannel, "clear");
        await SayAsync(_inAChannel, "clear");

        await _store.DidNotReceive().ClearAsync(Arg.Any<MemoryScope>(), Arg.Any<ulong>(), Arg.Any<CancellationToken>());
    }

    /// <remarks>
    /// The bot handles one message at a time, so a "forget me" typed in haste reaches it only once the question has
    /// gone, and would otherwise be taken for the answer to a question its writer had not yet seen.
    /// </remarks>
    [Fact]
    public async Task AnAnswerWrittenBeforeTheQuestionArrivedDropsIt()
    {
        var clear = ++_latest;
        var inHaste = ++_latest;

        await _commands.TryHandleAsync(_inAChannel, clear, "clear");
        await _inAChannel.FollowUps.RunAsync(++_latest);
        var reply = await _commands.TryHandleAsync(_inAChannel, inHaste, ForgetConfirmation.Word);

        Assert.StartsWith(
            "\U0001f5d1\ufe0f Dropped: you wrote before I had finished showing what was waiting on `forget me`",
            reply.Text);
        Assert.EndsWith(ForgetConfirmation.Ask(_confirmations.Window, isDirectMessage: false), reply.Text);
        await _store.DidNotReceive().ClearAsync(Arg.Any<MemoryScope>(), Arg.Any<ulong>(), Arg.Any<CancellationToken>());
    }

    /// <remarks>
    /// Outside a DM only a message addressed to the bot answers, and a bare "forget me" typed into the channel is
    /// not one, so the question asks for a reply, which is.
    /// </remarks>
    [Theory]
    [InlineData(false, "\U0001f9f9 Reply to this with `forget me`")]
    [InlineData(true, "\U0001f9f9 Answer `forget me`")]
    public async Task TheQuestionAsksForAnAnswerTheBotWillHear(bool inADirectMessage, string asked)
    {
        var reply = await SayAsync(inADirectMessage ? _inADirectMessage : _inAChannel, "clear");

        Assert.StartsWith(asked, reply.Text);
    }

    [Fact]
    public async Task AnythingElseSaidNextDropsTheQuestionAndSaysSo()
    {
        await SayAsync(_inAChannel, "clear");
        var aside = await SayAsync(_inAChannel, "wait, what would that do?");
        var reply = await SayAsync(_inAChannel, ForgetConfirmation.Word);

        Assert.False(aside.IsAnswered);
        Assert.Contains("`forget me`", aside.Text);
        Assert.Equal(CommandReply.Answer(ForgetConfirmation.Ask(_confirmations.Window, isDirectMessage: false)), reply);
        await _store.DidNotReceive().ClearAsync(Arg.Any<MemoryScope>(), Arg.Any<ulong>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SomeoneElseSayingTheWordClearsNothingOfTheRequesters()
    {
        await SayAsync(_inAChannel, "clear");
        await SayAsync(_inAChannel with { RequesterId = 2002 }, ForgetConfirmation.Word);

        await _store.DidNotReceive().ClearAsync(MemoryScope.User, RequesterId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TheQuestionLapses()
    {
        await SayAsync(_inAChannel, "clear");

        _clock.Advance(_confirmations.Window);
        var reply = await SayAsync(_inAChannel, ForgetConfirmation.Word);

        Assert.Equal(CommandReply.Answer(ForgetConfirmation.Ask(_confirmations.Window, isDirectMessage: false)), reply);
        await _store.DidNotReceive().ClearAsync(Arg.Any<MemoryScope>(), Arg.Any<ulong>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AFailedClearIsReported()
    {
        _store.ClearAsync(MemoryScope.User, RequesterId, Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("storage unreachable"));

        await SayAsync(_inAChannel, "clear");
        var reply = await SayAsync(_inAChannel, ForgetConfirmation.Word);

        Assert.Contains("could not clear my memory", reply.Text);
    }

    [Fact]
    public async Task AWordThatReleasesSomethingIsAnsweredWithWhatItDid()
    {
        HoldAMessage();

        var reply = await SayAsync(_inADirectMessage, "send");

        Assert.Equal(CommandReply.Answer("Delivered privately to duke."), reply);
    }

    [Fact]
    public async Task WhatAReleaseDropsIsSaidAlongsideWhatItDid()
    {
        await SayAsync(_inADirectMessage, "clear");
        HoldAMessage();

        var reply = await SayAsync(_inADirectMessage, "send");

        Assert.Equal(
            CommandReply.Answer(
                "\U0001f5d1\ufe0f Dropped: what was waiting on `forget me` needed that word on its own, so it was not done.\n"
                + "Delivered privately to duke."),
            reply);
    }

    /// <remarks>
    /// Left to the model, a "send" beneath a lapsed preview reads as permission given, and it could report as sent
    /// what never went.
    /// </remarks>
    [Fact]
    public async Task ASendWithNothingWaitingIsAnsweredRatherThanLeftToTheModel()
    {
        var reply = await SayAsync(_inADirectMessage, "Send.");

        Assert.True(reply.IsAnswered);
        Assert.StartsWith("\U0001f4ed Nothing is waiting on `send`", reply.Text);
    }

    /// <remarks>
    /// Nothing is ever held there, so the word can only be an answer to the model, to a question of its own.
    /// </remarks>
    [Theory]
    [InlineData("send")]
    [InlineData("Send.")]
    public async Task ASendInAServerChannelIsLeftToTheModel(string said)
    {
        Assert.Equal(CommandReply.Nothing, await SayAsync(_inAChannel, said));
    }

    [Fact]
    public async Task ASendWrittenBeforeThePreviewArrivedIsSaidToBeDroppedNotFoundWanting()
    {
        var inHaste = ++_latest;
        HoldAMessage();

        var reply = await _commands.TryHandleAsync(_inADirectMessage, inHaste, "send");

        Assert.Equal(CommandReply.Answer(DroppedUnseenSend), reply);
    }

    [Fact]
    public async Task ASendWrittenAfterSomethingElseWasPostedIsSaidToBeDroppedNotFoundWanting()
    {
        HoldAMessage();
        _confirmations.NoteInterjection(_inADirectMessage.ChannelId, ++_latest);

        var reply = await _commands.TryHandleAsync(_inADirectMessage, ++_latest, "send");

        Assert.Equal(
            CommandReply.Answer(
                "\U0001f5d1\ufe0f Dropped: something else was posted here after what was waiting on `send` was shown, so it was not done. Ask again to see it last."),
            reply);
    }

    [Fact]
    public async Task ASendWrittenAsAReplyToAnAnsweredMessageIsSaidToBeDroppedNotFoundWanting()
    {
        var answered = ++_latest;
        await _commands.TryHandleAsync(_inADirectMessage, answered, "hello");
        HoldAMessage();

        var reply = await _commands.TryHandleAsync(_inADirectMessage, ++_latest, "send", repliesTo: answered);

        Assert.Equal(
            CommandReply.Answer(
                "\U0001f5d1\ufe0f Dropped: you replied to a message you had already answered, not to what was waiting on `send`, so it was not done. Ask again if it should still go."),
            reply);
    }

    [Fact]
    public async Task AHeldErrandDroppedByAnythingElseIsSaidToBeDroppedAndTheModelStillAnswers()
    {
        HoldAMessage();

        var reply = await SayAsync(_inADirectMessage, "yes, send it");

        Assert.False(reply.IsAnswered);
        Assert.StartsWith("\U0001f5d1\ufe0f Dropped: what was waiting on `send`", reply.Text);
    }

    [Fact]
    public async Task WhatASendDropsIsSaidAlongsideTheAnswer()
    {
        await SayAsync(_inADirectMessage, "clear");

        var reply = await SayAsync(_inADirectMessage, "send");

        Assert.True(reply.IsAnswered);
        Assert.Contains("`forget me`", reply.Text);
        Assert.Contains("Nothing is waiting on `send`", reply.Text);
        await _store.DidNotReceive().ClearAsync(Arg.Any<MemoryScope>(), Arg.Any<ulong>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AForgetRequestSaysWhatItDroppedBeforeItAsks()
    {
        HoldAMessage();

        var reply = await SayAsync(_inADirectMessage, "clear");

        Assert.True(reply.IsAnswered);
        Assert.StartsWith("\U0001f5d1\ufe0f Dropped: what was waiting on `send`", reply.Text);
        Assert.EndsWith(ForgetConfirmation.Ask(_confirmations.Window, isDirectMessage: true), reply.Text);
    }

    [Theory]
    [InlineData("please clear the table")]
    [InlineData("what do you remember about me?")]
    [InlineData("send it to Duke")]
    public async Task AnythingElseIsLeftToTheModel(string said)
    {
        Assert.Equal(CommandReply.Nothing, await SayAsync(_inAChannel, said));
    }
}
