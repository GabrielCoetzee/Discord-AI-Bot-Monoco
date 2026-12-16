using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace MonocoBot.Turns;

/// <summary>
/// The links that reached a turn from outside the model: written in a message it was shown, or returned by a
/// search. In a DM, <c>ReadWebPage</c> opens only these, because a link the model wrote itself could carry what
/// it was told in private to whoever runs the server that link names.
/// </summary>
public sealed class TurnLinks
{
    private static readonly Regex Link = new(@"https?://[^\s<>""'`|]+", RegexOptions.IgnoreCase);

    private readonly ConcurrentDictionary<string, byte> _admitted = new(StringComparer.Ordinal);

    public void Admit(string? url)
    {
        if (Canonical(url) is { } link)
            _admitted.TryAdd(link, 0);
    }

    public void AdmitEveryLinkIn(string? text)
    {
        foreach (Match match in Link.Matches(text ?? ""))
            Admit(WithoutTrailingPunctuation(match.Value));
    }

    public bool Allows(string? url) => Canonical(url) is { } link && _admitted.ContainsKey(link);

    /// <summary>
    /// Sentence punctuation after a link is not part of it, and nor is the bracket closing a parenthesis or a
    /// markdown link around it; a bracket the link opened itself, as in a Wikipedia title, is kept.
    /// </summary>
    private static string WithoutTrailingPunctuation(string candidate)
    {
        var trimmed = candidate.TrimEnd('.', ',', ';', ':', '!', '?', '*', '~', ']');

        return trimmed.EndsWith(')') && trimmed.Count(c => c == ')') > trimmed.Count(c => c == '(')
            ? WithoutTrailingPunctuation(trimmed[..^1])
            : trimmed;
    }

    /// <summary>
    /// The one form a link is both compared and fetched in, holding everything that could reach the server it
    /// names. The fragment never leaves the client, and the host's case and a default port change nothing, so
    /// none of them make two links different; credentials before the host do, since they could carry as much as a
    /// query.
    /// </summary>
    /// <remarks>
    /// Whatever opens a link must fetch this rather than what it was given. Parsers disagree about the rest:
    /// <see cref="Uri"/> drops surrounding space that Flurl would send percent-encoded, and reads an empty port
    /// that Flurl folds into the host, so a link checked in one form and fetched in another could carry anything
    /// appended to it.
    /// </remarks>
    public static string? Canonical(string? url)
        => Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? uri.GetComponents(UriComponents.HttpRequestUrl | UriComponents.UserInfo, UriFormat.UriEscaped)
            : null;
}
