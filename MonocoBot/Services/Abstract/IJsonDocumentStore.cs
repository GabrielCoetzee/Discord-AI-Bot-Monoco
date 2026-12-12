namespace MonocoBot.Services;

/// <summary>
/// Read-modify-write over a single JSON document.
/// </summary>
/// <remarks>
/// <c>MutateAsync</c> may invoke <paramref name="mutate"/> more than once: a lost write is retried
/// against freshly loaded content. Callbacks must therefore be idempotent and must reset any state
/// they capture at entry, because an earlier attempt's effects are discarded. Returning
/// <c>false</c> abandons the write.
/// </remarks>
public interface IJsonDocumentStore<TDocument> where TDocument : class, new()
{
    Task<TDocument> ReadAsync(CancellationToken cancellationToken = default);

    Task MutateAsync(Func<TDocument, bool> mutate, CancellationToken cancellationToken = default);
}
