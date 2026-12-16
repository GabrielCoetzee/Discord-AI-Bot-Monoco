namespace MonocoBot.Tests.Support;

/// <summary>
/// A clock that moves only when a test moves it, so a window can be stepped past rather than waited out.
/// </summary>
public sealed class SteppedClock : TimeProvider
{
    private DateTimeOffset _now = new(2026, 12, 13, 19, 45, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}
