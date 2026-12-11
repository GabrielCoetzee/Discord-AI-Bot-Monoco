using MonocoBot.Models;
using MonocoBot.Models.Memory;
using MonocoBot.Services;

namespace MonocoBot.Tests.Services;

/// <summary>
/// <c>MutateAsync</c> replays its callback when a write loses the ETag race. These pin the bug that
/// followed: success flags captured outside the callback survived the abandoned attempt, so the
/// stores reported writes that never landed — a reminder sworn to and silently absent, and an
/// eviction announced that never happened.
/// </summary>
public class BlobStoreRetryTests
{
    /// <summary>
    /// Replays the callback once against fresh content, mimicking a lost write followed by a
    /// reload. The second document reflects what another writer committed in the meantime.
    /// </summary>
    private sealed class ReplayingDocumentStore<TDocument> : IJsonDocumentStore<TDocument>
        where TDocument : class, new()
    {
        private readonly Queue<TDocument> _attempts;

        public ReplayingDocumentStore(params TDocument[] attempts)
            => _attempts = new Queue<TDocument>(attempts);

        public TDocument? Committed { get; private set; }

        public Task<TDocument> ReadAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(_attempts.Peek());

        public async Task MutateAsync(Func<TDocument, bool> mutate, CancellationToken cancellationToken = default)
        {
            while (_attempts.Count > 0)
            {
                var document = _attempts.Dequeue();

                if (!mutate(document))
                    return;

                // The final attempt is the one that "wins"; earlier ones are discarded unwritten.
                if (_attempts.Count == 0)
                    Committed = document;
            }

            await Task.CompletedTask;
        }
    }

    private static ScheduledMessage Errand(ulong requesterId)
        => new(Guid.NewGuid().ToString("n"), requesterId, "Venom", ScheduledTarget.Channel, 500, "later", DateTimeOffset.UtcNow);

    [Fact]
    public async Task TryAddAsync_RetryThatFindsTheQueueFull_ReportsFailureNotSuccess()
    {
        var firstAttempt = new ScheduledMessageDocument();
        var afterSomeoneElseWon = new ScheduledMessageDocument { Pending = { Errand(1001) } };
        var store = new ReplayingDocumentStore<ScheduledMessageDocument>(firstAttempt, afterSomeoneElseWon);

        var accepted = await new BlobScheduledMessageStore(store).TryAddAsync(Errand(1001), maxPerRequester: 1);

        Assert.False(accepted);
        Assert.Null(store.Committed);
    }

    [Fact]
    public async Task TryAddAsync_RetryThatStillHasRoom_Succeeds()
    {
        var store = new ReplayingDocumentStore<ScheduledMessageDocument>(
            new ScheduledMessageDocument(), new ScheduledMessageDocument());

        var accepted = await new BlobScheduledMessageStore(store).TryAddAsync(Errand(1001), maxPerRequester: 5);

        Assert.True(accepted);
        Assert.Single(store.Committed!.Pending);
    }

    [Fact]
    public async Task AddAsync_RetryThatFindsADuplicate_DoesNotReportItAsStored()
    {
        var fact = Entry("Venom", "plays Counter-Strike 2");
        var store = new ReplayingDocumentStore<MemoryDocument>(
            new MemoryDocument(),
            new MemoryDocument { Entries = { fact } });

        var result = await new BlobMemoryStore(store, maxPerSubject: 30).AddAsync(fact);

        Assert.False(result.Stored);
        Assert.Null(store.Committed);
    }

    [Fact]
    public async Task AddAsync_RetryThatNoLongerEvicts_DoesNotReportAFabricatedEviction()
    {
        var crowded = new MemoryDocument
        {
            Entries = { Entry("Venom", "one"), Entry("Venom", "two") }
        };

        // First attempt is over the cap and evicts; the reload is under it and evicts nothing.
        var store = new ReplayingDocumentStore<MemoryDocument>(crowded, new MemoryDocument());

        var result = await new BlobMemoryStore(store, maxPerSubject: 2).AddAsync(Entry("Venom", "three"));

        Assert.True(result.Stored);
        Assert.Null(result.EvictedFact);
    }

    [Fact]
    public async Task AddAsync_EvictsOldestOnceTheSubjectIsOverCap()
    {
        var store = new ReplayingDocumentStore<MemoryDocument>(new MemoryDocument
        {
            Entries = { Entry("Venom", "oldest", DateTimeOffset.UtcNow.AddDays(-2)), Entry("Venom", "newer") }
        });

        var result = await new BlobMemoryStore(store, maxPerSubject: 2).AddAsync(Entry("Venom", "newest"));

        Assert.True(result.Stored);
        Assert.Equal("oldest", result.EvictedFact);
        Assert.DoesNotContain(store.Committed!.Entries, e => e.Fact == "oldest");
    }

    private static MemoryEntry Entry(string subject, string fact, DateTimeOffset? recordedAt = null)
        => new(Guid.NewGuid().ToString("n"), MemoryScope.User, 1001, subject, fact, false, 1001,
            recordedAt ?? DateTimeOffset.UtcNow);
}
