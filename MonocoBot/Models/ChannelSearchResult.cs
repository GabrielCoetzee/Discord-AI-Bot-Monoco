namespace MonocoBot.Models;

/// <summary>
/// Channel matches, and whether the list was cut short.
/// </summary>
/// <remarks>
/// Truncation is carried rather than inferred: a silently shortened list is how the model comes to
/// state that a channel does not exist, which is the one thing the prompt forbids absolutely.
/// </remarks>
public record ChannelSearchResult(
    IReadOnlyList<ResolvedChannel> Candidates,
    bool WasTruncated,
    bool NameWasUnmatchable = false)
{
    public static readonly ChannelSearchResult Empty = new([], false);

    /// <summary>
    /// A name was given that cannot match anything, so nothing was searched.
    /// </summary>
    /// <remarks>
    /// Distinct from finding nothing: the resolver knows it refused before looking, and losing
    /// that at the boundary makes the tool report a permission conclusion it never reached.
    /// </remarks>
    public static readonly ChannelSearchResult Unmatchable = new([], false, true);
}
