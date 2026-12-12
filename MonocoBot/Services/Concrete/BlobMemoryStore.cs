using MonocoBot.Models.Memory;

namespace MonocoBot.Services;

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
                e.Scope == entry.Scope &&
                e.ScopeId == entry.ScopeId &&
                string.Equals(e.Fact, entry.Fact, StringComparison.OrdinalIgnoreCase));

            if (duplicate is not null)
                return false;

            document.Entries.Add(entry);
            stored = true;

            var forSubject = document.Entries
                .Where(e => e.Scope == entry.Scope
                         && e.ScopeId == entry.ScopeId
                         && string.Equals(e.Subject, entry.Subject, StringComparison.OrdinalIgnoreCase))
                .OrderBy(e => e.RecordedAt)
                .ToList();

            if (forSubject.Count <= _maxPerSubject)
                return true;

            var oldest = forSubject[0];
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
}
