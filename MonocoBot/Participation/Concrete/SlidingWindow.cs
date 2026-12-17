namespace MonocoBot.Participation;

/// <summary>
/// A fixed number of permits per rolling window, shared across all callers.
/// </summary>
/// <remarks>
/// A limit of zero disables the activity outright and must refuse without inspecting the window,
/// which would otherwise be read for an expiry that never comes.
/// </remarks>
public sealed class SlidingWindow
{
    private readonly List<DateTimeOffset> _timestamps = [];
    private readonly TimeSpan _window;
    private readonly int _limit;

    public SlidingWindow(int limit, TimeSpan window)
    {
        _limit = limit;
        _window = window;
    }

    public bool TryConsume()
    {
        if (_limit <= 0)
            return false;

        lock (_timestamps)
        {
            var now = DateTimeOffset.UtcNow;

            Prune(now);

            if (_timestamps.Count >= _limit)
                return false;

            _timestamps.Add(now);

            return true;
        }
    }

    /// <summary>
    /// Hands back the most recently taken permit.
    /// </summary>
    /// <remarks>
    /// For an action that was authorised and then did not happen. Without it a permit spent on a
    /// call that threw is gone for the rest of the window, so a provider outage silences the bot
    /// for an hour having produced nothing.
    /// </remarks>
    public void Refund()
    {
        lock (_timestamps)
        {
            if (_timestamps.Count > 0)
                _timestamps.RemoveAt(_timestamps.Count - 1);
        }
    }

    private void Prune(DateTimeOffset now)
    {
        while (_timestamps.Count > 0 && now - _timestamps[0] > _window)
            _timestamps.RemoveAt(0);
    }
}
