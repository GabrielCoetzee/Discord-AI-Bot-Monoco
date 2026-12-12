using Microsoft.Extensions.Options;
using MonocoBot.Configuration;
using MonocoBot.Services;

namespace MonocoBot.Tests.Services;

public class SlidingWindowRateLimiterTests
{
    private const ulong UserId = 1001;
    private const ulong OtherUserId = 2002;

    private static SlidingWindowRateLimiter Create(int limit)
        => new(Options.Create(new BotOptions { MaxOutboundMessagesPerHour = limit }));

    [Fact]
    public void TryConsume_WithinLimit_Allows()
    {
        var limiter = Create(3);

        Assert.True(limiter.TryConsume(UserId, out _));
        Assert.True(limiter.TryConsume(UserId, out _));
        Assert.True(limiter.TryConsume(UserId, out _));
    }

    [Fact]
    public void TryConsume_BeyondLimit_Refuses()
    {
        var limiter = Create(2);
        limiter.TryConsume(UserId, out _);
        limiter.TryConsume(UserId, out _);

        Assert.False(limiter.TryConsume(UserId, out _));
    }

    [Fact]
    public void TryConsume_BeyondLimit_NeverReportsZeroMinutes()
    {
        var limiter = Create(1);
        limiter.TryConsume(UserId, out _);

        limiter.TryConsume(UserId, out var retryAfterMinutes);

        Assert.InRange(retryAfterMinutes, 1, 60);
    }

    [Fact]
    public void TryConsume_TracksUsersIndependently()
    {
        var limiter = Create(1);
        limiter.TryConsume(UserId, out _);

        Assert.True(limiter.TryConsume(OtherUserId, out _));
    }

    [Fact]
    public void TryConsume_RefusalDoesNotConsumeASlot()
    {
        // Asserted by observing a *subsequent allow* after a refund: comparing two retry windows
        // could not detect a wrongly-consumed slot, because both derive from the oldest entry.
        var limiter = Create(1);
        limiter.TryConsume(UserId, out _);

        limiter.TryConsume(UserId, out _);
        limiter.TryConsume(UserId, out _);
        limiter.Refund(UserId);

        Assert.True(limiter.TryConsume(UserId, out _));
    }

    [Fact]
    public void Refund_ReturnsTheSlotToTheRequester()
    {
        var limiter = Create(1);
        limiter.TryConsume(UserId, out _);
        Assert.False(limiter.TryConsume(UserId, out _));

        limiter.Refund(UserId);

        Assert.True(limiter.TryConsume(UserId, out _));
    }

    [Fact]
    public void Refund_WithNothingConsumedIsHarmless()
    {
        var limiter = Create(1);

        limiter.Refund(UserId);

        Assert.True(limiter.TryConsume(UserId, out _));
    }

    [Fact]
    public void Refund_DoesNotGrantBudgetBeyondTheLimit()
    {
        var limiter = Create(1);
        limiter.Refund(UserId);
        limiter.Refund(UserId);

        Assert.True(limiter.TryConsume(UserId, out _));
        Assert.False(limiter.TryConsume(UserId, out _));
    }

    [Fact]
    public void TryConsume_ZeroLimit_RefusesInsteadOfThrowing()
    {
        // Setting the cap to zero is the obvious way to disable proactive sending; inspecting an
        // empty window for an expiry threw "Queue empty" and surfaced as a user-facing error.
        var limiter = Create(0);

        Assert.False(limiter.TryConsume(UserId, out var retryAfterMinutes));
        Assert.InRange(retryAfterMinutes, 1, 60);
    }

    [Fact]
    public void TryConsume_NegativeLimit_RefusesInsteadOfThrowing()
    {
        var limiter = Create(-5);

        Assert.False(limiter.TryConsume(UserId, out _));
    }
}
