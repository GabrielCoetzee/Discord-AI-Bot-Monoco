using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using MonocoBot.Configuration;

namespace MonocoBot.Services;

public class SlidingWindowRateLimiter : IOutboundRateLimiter
{
    private static readonly TimeSpan Window = TimeSpan.FromHours(1);

    private readonly ConcurrentDictionary<ulong, List<DateTimeOffset>> _sends = new();
    private readonly int _limit;

    public SlidingWindowRateLimiter(IOptions<BotOptions> options)
    {
        _limit = options.Value.MaxOutboundMessagesPerHour;
    }

    public bool TryConsume(ulong userId, out int retryAfterMinutes)
    {
        // A limit of zero disables proactive sending outright; it must refuse rather than inspect
        // an empty window for an expiry that will never come.
        if (_limit <= 0)
        {
            retryAfterMinutes = (int)Window.TotalMinutes;

            return false;
        }

        var timestamps = _sends.GetOrAdd(userId, _ => []);
        var now = DateTimeOffset.UtcNow;

        lock (timestamps)
        {
            Prune(timestamps, now);

            if (timestamps.Count < _limit)
            {
                timestamps.Add(now);
                retryAfterMinutes = 0;

                return true;
            }

            retryAfterMinutes = Math.Max(1, (int)Math.Ceiling((Window - (now - timestamps[0])).TotalMinutes));

            return false;
        }
    }

    public void Refund(ulong userId)
    {
        if (!_sends.TryGetValue(userId, out var timestamps))
            return;

        lock (timestamps)
        {
            if (timestamps.Count > 0)
                timestamps.RemoveAt(timestamps.Count - 1);
        }
    }

    private static void Prune(List<DateTimeOffset> timestamps, DateTimeOffset now)
    {
        // The entry list is never removed from the dictionary, which is what makes locking on it
        // safe: GetOrAdd always hands back the same instance. Do not add eviction here.
        while (timestamps.Count > 0 && now - timestamps[0] > Window)
            timestamps.RemoveAt(0);
    }
}
