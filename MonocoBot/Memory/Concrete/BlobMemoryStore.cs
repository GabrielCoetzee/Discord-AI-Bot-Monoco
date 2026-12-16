using MonocoBot.Storage;

namespace MonocoBot.Memory;

public class BlobMemoryStore : IMemoryStore
{
    private readonly IJsonDocumentStore<MemoryDocument> _store;
    private readonly int _maxPerSubject;

    public BlobMemoryStore(IJsonDocumentStore<MemoryDocument> store, int maxPerSubject)
    {
        _store = store;
        _maxPerSubject = maxPerSubject;
    }

    public async Task<IReadOnlyList<MemoryEntry>> GetAsync(MemoryScope scope, ulong scopeId, CancellationToken cancellationToken = default)
    {
        var document = await _store.ReadAsync(cancellationToken);

        return [.. document.Entries.Where(e => e.Scope == scope && e.ScopeId == scopeId)];
    }

    public async Task<MemoryWriteResult> AddAsync(MemoryEntry entry, CancellationToken cancellationToken = default)
    {
        var stored = false;
        string? evicted = null;

        await _store.MutateAsync(document =>
        {
            // Reset on entry: a retry replays this callback against freshly loaded content, so any
            // outcome recorded by an abandoned attempt would otherwise be reported as if it stuck.
            stored = false;
            evicted = null;

            var duplicate = document.Entries.FirstOrDefault(e =>
                CanSee(entry, e) &&
                string.Equals(e.Subject, entry.Subject, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(e.Fact, entry.Fact, StringComparison.OrdinalIgnoreCase));

            if (duplicate is not null)
                return false;

            document.Entries.Add(entry);
            stored = true;

            var sharingItsCap = document.Entries
                .Where(e => SharesACap(entry, e))
                .OrderBy(e => e.RecordedAt)
                .ToList();

            if (sharingItsCap.Count <= _maxPerSubject)
                return true;

            var oldest = sharingItsCap[0];
            document.Entries.Remove(oldest);
            evicted = oldest.Fact;

            return true;
        }, cancellationToken);

        return new MemoryWriteResult(stored, evicted);
    }

    public async Task<int> RemoveAsync(MemoryScope scope, ulong scopeId, string match, bool includePrivate, CancellationToken cancellationToken = default)
    {
        var removed = 0;

        await _store.MutateAsync(document =>
        {
            removed = 0;

            var targets = document.Entries
                .Where(e => e.Scope == scope
                         && e.ScopeId == scopeId
                         && (includePrivate || !e.IsPrivate)
                         && (e.Fact.Contains(match, StringComparison.OrdinalIgnoreCase)
                          || e.Subject.Contains(match, StringComparison.OrdinalIgnoreCase)
                          || e.Id == match))
                .ToList();

            foreach (var target in targets)
                document.Entries.Remove(target);

            removed = targets.Count;

            return removed > 0;
        }, cancellationToken);

        return removed;
    }

    public async Task<int> ClearAsync(MemoryScope scope, ulong scopeId, CancellationToken cancellationToken = default)
    {
        var removed = 0;

        await _store.MutateAsync(document =>
        {
            removed = document.Entries.RemoveAll(e => e.Scope == scope && e.ScopeId == scopeId);

            return removed > 0;
        }, cancellationToken);

        return removed;
    }

    /// <summary>
    /// A write matches only what a read in the same place would show: every fact in the scope in a DM, only the
    /// public ones anywhere else. A write is private exactly when it was made in a DM.
    /// </summary>
    private static bool CanSee(MemoryEntry write, MemoryEntry candidate)
        => candidate.Scope == write.Scope
        && candidate.ScopeId == write.ScopeId
        && (write.IsPrivate || !candidate.IsPrivate);

    /// <summary>
    /// Public and private facts about a subject are capped apart, so a public write never evicts a private fact and
    /// reports its text to the channel, and a DM write never removes a public fact the channel can see.
    /// </summary>
    private static bool SharesACap(MemoryEntry write, MemoryEntry candidate)
        => candidate.Scope == write.Scope
        && candidate.ScopeId == write.ScopeId
        && candidate.IsPrivate == write.IsPrivate
        && string.Equals(candidate.Subject, write.Subject, StringComparison.OrdinalIgnoreCase);
}
