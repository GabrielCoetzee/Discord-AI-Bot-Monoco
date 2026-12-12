using Discord;
using Discord.WebSocket;
using MonocoBot.Models;

namespace MonocoBot.Services;

public class DiscordChannelHistoryProvider : IChannelHistoryProvider
{
    private readonly DiscordSocketClient _discord;
    private readonly IMessageContentProcessor _contentProcessor;

    public DiscordChannelHistoryProvider(DiscordSocketClient discord, IMessageContentProcessor contentProcessor)
    {
        _discord = discord;
        _contentProcessor = contentProcessor;
    }

    public async Task<IReadOnlyList<ChannelMessage>> GetRecentAsync(
        IMessageChannel channel,
        int count,
        ulong? beforeMessageId = null,
        CancellationToken cancellationToken = default)
    {
        var options = new RequestOptions { CancelToken = cancellationToken };

        var batches = beforeMessageId is null
            ? channel.GetMessagesAsync(count, options: options)
            : channel.GetMessagesAsync(beforeMessageId.Value, Direction.Before, count, options: options);

        var messages = await batches.FlattenAsync();

        return [.. messages
            .Where(m => !string.IsNullOrWhiteSpace(m.Content) || m.Attachments.Count > 0)
            .OrderBy(m => m.Id)
            .Select(Describe)];
    }

    public ChannelMessage Describe(IMessage message)
    {
        var selfId = _discord.CurrentUser.Id;
        var content = _contentProcessor.StripBotMention(message.Content, selfId);

        var mentionedOthers = message.MentionedUserIds
            .Where(id => id != selfId)
            .Select(id => (id, ResolveDisplayName(id)));

        content = _contentProcessor.ResolveUserMentions(content, mentionedOthers);

        if (message.Attachments.Count > 0)
            content = $"{content} [attached: {string.Join(", ", message.Attachments.Select(a => a.Filename))}]".Trim();

        return new ChannelMessage(
            message.Id,
            message.Author.Id,
            _contentProcessor.GetAuthorDisplayName(message.Author),
            message.Author.Id == selfId,
            content,
            message.Timestamp.ToUniversalTime());
    }

    private string ResolveDisplayName(ulong userId)
    {
        var user = _discord.GetUser(userId);

        return user is null ? userId.ToString() : _contentProcessor.GetAuthorDisplayName(user);
    }
}
