using Microsoft.Extensions.Logging.Abstractions;
using MonocoBot.Tests.Support;
using MonocoBot.Turns;

namespace MonocoBot.Tests.Turns;

/// <summary>
/// What a question asks for is held only once the question has gone, so only an answer written after it counts.
/// </summary>
public class HoldOnceAskedTests
{
    private readonly PendingConfirmations _confirmations = new(new SteppedClock(), NullLogger<PendingConfirmations>.Instance);
    private readonly MessageContext _context = new(1001, "Venom", ChannelId: 600, GuildId: null);

    private Task<ulong> AskedInAsync(ulong question)
        => new HoldOnceAsked(_confirmations, _context, "forget me", () => Task.FromResult("forgotten")).RunAsync(question);

    [Fact]
    public async Task ItShowsNothingOfItsOwn()
    {
        Assert.Equal(42UL, await AskedInAsync(42));
    }

    [Fact]
    public async Task AnAnswerWrittenAfterTheQuestionReleasesIt()
    {
        await AskedInAsync(42);

        Assert.Equal("forgotten", (await _confirmations.AnswerAsync(_context, 43, "forget me")).Outcome);
    }

    [Fact]
    public async Task AnAnswerWrittenBeforeTheQuestionDropsIt()
    {
        await AskedInAsync(42);

        var answer = await _confirmations.AnswerAsync(_context, 41, "forget me");

        Assert.Null(answer.Outcome);
        Assert.Equal(["forget me"], answer.Early);
    }
}
