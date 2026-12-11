using MonocoBot.Models;

namespace MonocoBot.Services;

public class UnconfiguredScheduledMessageStore : IScheduledMessageStore
{
    private const string Reason = "Scheduled messages are not configured (Bot:StorageConnectionString is empty).";

    public Task<bool> TryAddAsync(ScheduledMessage message, int maxPerRequester, CancellationToken cancellationToken = default)
        => throw new InvalidOperationException(Reason);

    public Task<IReadOnlyList<ScheduledMessage>> ClaimDueAsync(DateTimeOffset asOfUtc, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<ScheduledMessage>>([]);
}
