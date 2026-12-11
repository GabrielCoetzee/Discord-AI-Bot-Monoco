using MonocoBot.Models;

namespace MonocoBot.Services;

public class BlobScheduledMessageStore : IScheduledMessageStore
{
    private readonly IJsonDocumentStore<ScheduledMessageDocument> _store;

    public BlobScheduledMessageStore(IJsonDocumentStore<ScheduledMessageDocument> store)
    {
        _store = store;
    }

    public async Task<bool> TryAddAsync(ScheduledMessage message, int maxPerRequester, CancellationToken cancellationToken = default)
    {
        var accepted = false;

        await _store.MutateAsync(document =>
        {
            // Reset on entry: a retry replays this callback against freshly reloaded content, so an
            // earlier attempt that found room must not leave this reporting a write that was lost.
            accepted = false;

            if (document.Pending.Count(m => m.RequesterId == message.RequesterId) >= maxPerRequester)
                return false;

            document.Pending.Add(message);
            accepted = true;

            return true;
        }, cancellationToken);

        return accepted;
    }

    public async Task<IReadOnlyList<ScheduledMessage>> ClaimDueAsync(DateTimeOffset asOfUtc, CancellationToken cancellationToken = default)
    {
        var claimed = new List<ScheduledMessage>();

        await _store.MutateAsync(document =>
        {
            claimed = document.Pending.Where(m => m.DueAtUtc <= asOfUtc).ToList();

            if (claimed.Count == 0)
                return false;

            document.Pending.RemoveAll(m => claimed.Any(c => c.Id == m.Id));

            return true;
        }, cancellationToken);

        return claimed;
    }
}
