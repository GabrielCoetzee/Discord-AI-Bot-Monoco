using Discord;

namespace MonocoBot.Conversation;

public class MessageContentProcessor : IMessageContentProcessor
{
    public string StripBotMention(string content, ulong botUserId)
        => content
            .Replace($"<@{botUserId}>", "")
            .Replace($"<@!{botUserId}>", "")
            .Trim();

    /// <summary>
    /// Rewrites raw mention markup to the plain name a person would read.
    /// </summary>
    /// <remarks>
    /// No mention syntax is left in the text and none is annotated alongside it. The bot's own
    /// replies are fed back to it as assistant turns, so anything added here is shown to the model
    /// in its own voice and gets imitated — an earlier annotation of the form
    /// "@Name (Discord mention: &lt;@id&gt;)" started appearing verbatim in its answers. The
    /// name-to-mention mapping belongs in live context, where it cannot be mistaken for prose.
    /// </remarks>
    public string ResolveUserMentions(string content, IEnumerable<(ulong Id, string DisplayName)> mentionedUsers)
    {
        foreach (var (id, displayName) in mentionedUsers)
        {
            content = content
                .Replace($"<@{id}>", $"@{displayName}")
                .Replace($"<@!{id}>", $"@{displayName}");
        }

        return content;
    }

    /// <summary>
    /// The name a person is shown under, resolved nickname first and raw username last.
    /// </summary>
    /// <remarks>
    /// The global display name is the rung that matters outside a guild. In a direct message the
    /// author is never a guild user, so dropping straight to the username is what made the same
    /// person read as "Venom" everywhere Discord renders them and "venom2409" inside Monoco's own
    /// sentence. Tested against <c>IGuildUser</c> rather than the socket type so it can be
    /// substituted, and so a user resolved over REST is treated the same way.
    /// </remarks>
    public string GetAuthorDisplayName(IUser author)
    {
        if (author is IGuildUser guildUser && !string.IsNullOrWhiteSpace(guildUser.DisplayName))
            return guildUser.DisplayName;

        if (!string.IsNullOrWhiteSpace(author.GlobalName))
            return author.GlobalName;

        return author.Username;
    }
}
