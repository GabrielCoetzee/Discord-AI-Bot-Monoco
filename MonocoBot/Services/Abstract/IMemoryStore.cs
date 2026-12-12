using MonocoBot.Models.Memory;

namespace MonocoBot.Services;

public interface IMemoryStore
{
    Task<IReadOnlyList<MemoryEntry>> GetAsync(MemoryScope scope, ulong scopeId, CancellationToken cancellationToken = default);

    Task<MemoryWriteResult> AddAsync(MemoryEntry entry, CancellationToken cancellationToken = default);

    Task<int> RemoveAsync(MemoryScope scope, ulong scopeId, string match, bool includePrivate, CancellationToken cancellationToken = default);

    Task<int> ClearAsync(MemoryScope scope, ulong scopeId, CancellationToken cancellationToken = default);
}
