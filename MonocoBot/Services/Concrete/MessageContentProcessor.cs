using Discord;
using Discord.WebSocket;

namespace MonocoBot.Services;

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

    public string GetAuthorDisplayName(IUser author)
    {
        if (author is SocketGuildUser guildUser && !string.IsNullOrWhiteSpace(guildUser.DisplayName))
            return guildUser.DisplayName;

        return author.Username;
    }
}
