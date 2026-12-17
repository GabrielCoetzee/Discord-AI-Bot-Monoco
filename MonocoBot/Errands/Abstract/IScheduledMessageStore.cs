namespace MonocoBot.Errands;

public interface IScheduledMessageStore
{
    Task<bool> TryAddAsync(ScheduledMessage message, int maxPerRequester, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ScheduledMessage>> ClaimDueAsync(DateTimeOffset asOfUtc, CancellationToken cancellationToken = default);
}
