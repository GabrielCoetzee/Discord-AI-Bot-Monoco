using MonocoBot.Models.Memory;

namespace MonocoBot.Services;

public class UnconfiguredMemoryStore : IMemoryStore
{
    private const string Reason = "Long-term memory is not configured (Bot:StorageConnectionString is empty).";

    public Task<IReadOnlyList<MemoryEntry>> GetAsync(MemoryScope scope, ulong scopeId, CancellationToken cancellationToken = default)
        => throw new InvalidOperationException(Reason);

    public Task<MemoryWriteResult> AddAsync(MemoryEntry entry, CancellationToken cancellationToken = default)
        => throw new InvalidOperationException(Reason);

    public Task<int> RemoveAsync(MemoryScope scope, ulong scopeId, string match, bool includePrivate, CancellationToken cancellationToken = default)
        => throw new InvalidOperationException(Reason);

    public Task<int> ClearAsync(MemoryScope scope, ulong scopeId, CancellationToken cancellationToken = default)
        => throw new InvalidOperationException(Reason);
}
