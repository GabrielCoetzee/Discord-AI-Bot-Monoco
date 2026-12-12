using System.Text.RegularExpressions;

namespace MonocoBot.Services;

/// <summary>
/// Spots the group pings that outbound messages suppress, so the model can be told its call did
/// not go out.
/// </summary>
/// <remarks>
/// Suppression without feedback makes the bot report something that did not happen: asked to
/// "tell everyone the raid starts at 8" it writes @everyone, is told "Proclaimed in #general",
/// and nobody is notified. The same reasoning as `MemoryWriteResult.Stored` and the distinction
/// between a failed web search and an empty one.
/// </remarks>
public static partial class GroupMentionDetector
{
    [GeneratedRegex(@"(?<![\w<])@(everyone|here)\b|<@&\d+>", RegexOptions.IgnoreCase)]
    private static partial Regex GroupMention();

    public static bool ContainsGroupMention(string? message)
        => !string.IsNullOrWhiteSpace(message) && GroupMention().IsMatch(message);

    /// <summary>
    /// A sentence to append to a success report, or empty when nothing was suppressed.
    /// </summary>
    public static string SuppressionNotice(string? message)
        => ContainsGroupMention(message)
            ? " Note: it named @everyone, @here or a role. Those notify nobody — they arrived as plain text. Say so rather than letting anyone believe a summons went out."
            : "";
}
