using Discord;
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

    public async Task<ulong> SendResponseAsync(IMessageChannel channel, string text, ulong? replyToId = null)
    {
        // Before splitting, so a tag is never cut across two messages.
        var chunks = MessageSplitter.Split(_mentionRewriter.Rewrite(text));
        var isFirst = true;
        var lastSent = 0UL;

        foreach (var chunk in chunks)
        {
            var reference = isFirst && replyToId is not null
                ? new MessageReference(replyToId.Value)
                : null;

            var sent = await channel.SendMessageAsync(chunk, messageReference: reference, allowedMentions: UsersOnly, flags: FlagsFor(channel));

            lastSent = sent.Id;
            isFirst = false;
        }

        return lastSent;
    }

    /// <remarks>
    /// Discord previews a link by fetching it, and a fetched link hands whatever it carries to the server it
    /// names. In a DM the model has the requester's private facts in front of it, so a link it was steered into
    /// writing there could carry them off before anyone read the reply. Any channel outside a server is a DM by
    /// the turn's own reckoning, so that is the test.
    /// </remarks>
    private static MessageFlags FlagsFor(IMessageChannel channel)
        => channel is IGuildChannel ? MessageFlags.None : MessageFlags.SuppressEmbeds;
}
