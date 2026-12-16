using MonocoBot.Memory;
using MonocoBot.Storage;

namespace MonocoBot.Tests.Memory;

/// <summary>
/// A write matches only the same fact about the same subject that a read in the same place could show, and
/// competes for room only with facts of its own kind about that subject. A public <c>Remember</c> used to match
/// and evict facts told in a DM: the eviction handed the private fact's text to a public turn, and "Already
/// remembered" confirmed in public something said only in private.
/// </summary>
public class MemoryWriteTests
{
    private const ulong RequesterId = 1001;
    private const ulong OtherUserId = 2002;

    private sealed class InMemoryDocumentStore : IJsonDocumentStore<MemoryDocument>
    {
        public MemoryDocument Document { get; } = new();

        public Task<MemoryDocument> ReadAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(Document);

        public Task MutateAsync(Func<MemoryDocument, bool> mutate, CancellationToken cancellationToken = default)
        {
            mutate(Document);

            return Task.CompletedTask;
        }
    }

    private readonly InMemoryDocumentStore _documents = new();

    [Fact]
    public async Task APublicWriteNeverEvictsAPrivateFact()
    {
        _documents.Document.Entries.AddRange([Private("told in a DM", daysAgo: 3), Private("also told in a DM", daysAgo: 2)]);

        var result = await Store(maxPerSubject: 2).AddAsync(Public("said in the channel"));

        Assert.True(result.Stored);
        Assert.Null(result.EvictedFact);
        Assert.Equal(3, _documents.Document.Entries.Count);
    }

    [Fact]
    public async Task APublicWriteEvictsTheOldestPublicFact()
    {
        _documents.Document.Entries.AddRange(
            [Private("told in a DM", daysAgo: 3), Public("oldest public", daysAgo: 2), Public("newer public", daysAgo: 1)]);

        var result = await Store(maxPerSubject: 2).AddAsync(Public("newest public"));

        Assert.Equal("oldest public", result.EvictedFact);
        Assert.Contains(_documents.Document.Entries, e => e.Fact == "told in a DM");
    }

    [Fact]
    public async Task APublicWriteIsNotToldThatAPrivateFactAlreadyExists()
    {
        _documents.Document.Entries.Add(Private("is pregnant", daysAgo: 1));

        var result = await Store(maxPerSubject: 30).AddAsync(Public("Is Pregnant"));

        Assert.True(result.Stored);
        Assert.Equal(2, _documents.Document.Entries.Count);
    }

    [Fact]
    public async Task ADirectMessageWriteNeverEvictsAPublicFact()
    {
        _documents.Document.Entries.AddRange(
            [Public("said in the channel", daysAgo: 3), Public("also said in the channel", daysAgo: 2)]);

        var result = await Store(maxPerSubject: 2).AddAsync(Private("told in a DM"));

        Assert.True(result.Stored);
        Assert.Null(result.EvictedFact);
        Assert.Equal(3, _documents.Document.Entries.Count);
    }

    [Fact]
    public async Task ADirectMessageWriteEvictsTheOldestPrivateFact()
    {
        _documents.Document.Entries.AddRange(
            [Public("said in the channel", daysAgo: 3), Private("oldest secret", daysAgo: 2), Private("newer secret", daysAgo: 1)]);

        var result = await Store(maxPerSubject: 2).AddAsync(Private("newest secret"));

        Assert.Equal("oldest secret", result.EvictedFact);
        Assert.Contains(_documents.Document.Entries, e => e.Fact == "said in the channel");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADirectMessageWriteMatchesAFactOfEitherKind(bool existingIsPrivate)
    {
        _documents.Document.Entries.Add(Entry("is pregnant", existingIsPrivate, daysAgo: 1));

        var result = await Store(maxPerSubject: 30).AddAsync(Private("Is Pregnant"));

        Assert.False(result.Stored);
    }

    [Fact]
    public async Task ASubjectNeverHoldsMoreThanTheCapOfEitherKind()
    {
        var store = Store(maxPerSubject: 2);

        for (var write = 0; write < 12; write++)
        {
            await store.AddAsync(write % 4 == 0 ? Public($"fact {write}") : Private($"fact {write}"));

            Assert.All(_documents.Document.Entries.GroupBy(e => e.IsPrivate), kind => Assert.InRange(kind.Count(), 0, 2));
        }
    }

    [Theory]
    [InlineData(MemoryScope.User, OtherUserId, false)]
    [InlineData(MemoryScope.User, OtherUserId, true)]
    [InlineData(MemoryScope.Guild, RequesterId, false)]
    [InlineData(MemoryScope.Guild, RequesterId, true)]
    public async Task AWriteNeitherMatchesNorEvictsAFactFiledElsewhere(MemoryScope scope, ulong scopeId, bool isPrivate)
    {
        var elsewhere = Entry("is pregnant", isPrivate, daysAgo: 1) with { Scope = scope, ScopeId = scopeId };

        _documents.Document.Entries.Add(elsewhere);

        var result = await Store(maxPerSubject: 1).AddAsync(Entry("Is Pregnant", isPrivate, daysAgo: 0));

        Assert.True(result.Stored);
        Assert.Null(result.EvictedFact);
        Assert.Contains(elsewhere, _documents.Document.Entries);
    }

    /// <remarks>
    /// The duplicate check once compared the fact alone, so "likes tea" said of one person was reported as
    /// already remembered when said of another, and never stored.
    /// </remarks>
    [Fact]
    public async Task TheSameFactAboutSomeoneElseIsStillStored()
    {
        _documents.Document.Entries.Add(Public("likes tea", daysAgo: 1) with { Subject = "Driftr" });

        var result = await Store(maxPerSubject: 30).AddAsync(Public("likes tea"));

        Assert.True(result.Stored);
        Assert.Equal(2, _documents.Document.Entries.Count);
    }

    [Fact]
    public async Task ADuplicateIsMatchedWhateverTheSubjectsCase()
    {
        _documents.Document.Entries.Add(Public("likes tea", daysAgo: 1) with { Subject = "venom" });

        var result = await Store(maxPerSubject: 30).AddAsync(Public("likes tea"));

        Assert.False(result.Stored);
    }

    [Fact]
    public async Task TheCapCountsOnlyFactsAboutTheSameSubject()
    {
        _documents.Document.Entries.AddRange(
        [
            Public("first about Driftr", daysAgo: 3) with { Subject = "Driftr" },
            Public("second about Driftr", daysAgo: 2) with { Subject = "Driftr" },
            Public("about Venom", daysAgo: 1)
        ]);

        var result = await Store(maxPerSubject: 2).AddAsync(Public("more about Venom"));

        Assert.Null(result.EvictedFact);
        Assert.Equal(4, _documents.Document.Entries.Count);
    }

    [Fact]
    public async Task TheCapMatchesSubjectsWhateverTheirCase()
    {
        _documents.Document.Entries.AddRange(
            [Public("oldest", daysAgo: 2) with { Subject = "venom" }, Public("newer", daysAgo: 1) with { Subject = "VENOM" }]);

        var result = await Store(maxPerSubject: 2).AddAsync(Public("newest"));

        Assert.Equal("oldest", result.EvictedFact);
    }

    private BlobMemoryStore Store(int maxPerSubject) => new(_documents, maxPerSubject);

    private static MemoryEntry Private(string fact, int daysAgo = 0) => Entry(fact, isPrivate: true, daysAgo);

    private static MemoryEntry Public(string fact, int daysAgo = 0) => Entry(fact, isPrivate: false, daysAgo);

    private static MemoryEntry Entry(string fact, bool isPrivate, int daysAgo)
        => new(Guid.NewGuid().ToString("n"), MemoryScope.User, RequesterId, "Venom", fact, isPrivate, RequesterId,
            DateTimeOffset.UtcNow.AddDays(-daysAgo));
}
