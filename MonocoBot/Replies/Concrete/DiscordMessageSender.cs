using Discord;
using Discord.WebSocket;
using MonocoBot.Mentions;

namespace MonocoBot.Replies;

public class DiscordMessageSender : IMessageSender
{
    private readonly IMentionRewriter _mentionRewriter;

    public DiscordMessageSender(IMentionRewriter mentionRewriter)
    {
        _mentionRewriter = mentionRewriter;
    }

    /// <summary>
    /// User pings only, and the person being replied to still gets theirs.
    /// </summary>
    /// <remarks>
    /// The text here is written by the model, so without this "say @everyone assemble" reaches
    /// the escalation the outbound guardrails refuse: @everyone keys off the bot's own
    /// MentionEveryone permission, not the speaker's.
    /// <para>
    /// <c>MentionRepliedUser</c> is set explicitly because supplying allowed mentions at all
    /// changes the default for it. Leaving it unset would silently stop replies notifying the
    /// person they answer — a regression this change has no business causing.
    /// </para>
    /// </remarks>
    private static readonly AllowedMentions UsersOnly = new(AllowedMentionTypes.Users)
    {
        MentionRepliedUser = true
    };

    public async Task SendResponseAsync(ISocketMessageChannel channel, string text, ulong? replyToId = null)
    {
        // Before splitting, so a tag is never cut across two messages.
        var chunks = MessageSplitter.Split(_mentionRewriter.Rewrite(text));
        var isFirst = true;

        foreach (var chunk in chunks)
        {
            var reference = isFirst && replyToId is not null
                ? new MessageReference(replyToId.Value)
                : null;

            await channel.SendMessageAsync(chunk, messageReference: reference, allowedMentions: UsersOnly);

            isFirst = false;
        }
    }
}
