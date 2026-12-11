namespace MonocoBot.Models.Memory;

public record MemoryEntry(
    string Id,
    MemoryScope Scope,
    ulong ScopeId,
    string Subject,
    string Fact,
    bool IsPrivate,
    ulong AuthorId,
    DateTimeOffset RecordedAt);
