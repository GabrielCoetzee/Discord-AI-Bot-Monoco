using MonocoBot.Turns;

namespace MonocoBot.Tests.Turns;

/// <summary>
/// What a turn leaves until its reply has gone: one of each kind, run in the order first asked for, and once, each
/// told the last message shown before it.
/// </summary>
public class TurnFollowUpsTests
{
    private readonly List<string> _ran = [];
    private readonly TurnFollowUps _followUps = new();

    /// <summary>
    /// Records that it ran and what it was told had last been shown, and says it showed <paramref name="shows"/>
    /// messages of its own.
    /// </summary>
    private abstract class Recorded(string name, List<string> ran, ulong shows = 0) : IFollowUp
    {
        public Task<ulong> RunAsync(ulong lastShown)
        {
            ran.Add($"{name} after {lastShown}");

            return Task.FromResult(lastShown + shows);
        }
    }

    private sealed class First(List<string> ran, ulong shows = 0) : Recorded("first", ran, shows);

    private sealed class Second(List<string> ran) : Recorded("second", ran);

    [Fact]
    public void OneOfEachKindIsKept()
    {
        var created = 0;

        var first = _followUps.Get(() => { created++; return new First(_ran); });
        var again = _followUps.Get(() => { created++; return new First(_ran); });

        Assert.Same(first, again);
        Assert.Equal(1, created);
    }

    [Fact]
    public async Task TheyRunInTheOrderFirstAskedFor()
    {
        _followUps.Get(() => new Second(_ran));
        _followUps.Get(() => new First(_ran));
        _followUps.Get(() => new Second(_ran));

        await _followUps.RunAsync(42);

        Assert.Equal(["second after 42", "first after 42"], _ran);
    }

    [Fact]
    public async Task EachRunsOnlyOnce()
    {
        _followUps.Get(() => new First(_ran));

        await _followUps.RunAsync(42);
        await _followUps.RunAsync(43);

        Assert.Equal(["first after 42"], _ran);
    }

    /// <remarks>
    /// What a follow-up holds may only be answered by a message written after everything shown before it was asked,
    /// including what the follow-ups before it showed.
    /// </remarks>
    [Fact]
    public async Task EachIsToldTheLastMessageShownBeforeIt()
    {
        _followUps.Get(() => new First(_ran, shows: 3));
        _followUps.Get(() => new Second(_ran));

        await _followUps.RunAsync(42);

        Assert.Equal(["first after 42", "second after 45"], _ran);
    }
}
