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

        var mentioned = message.MentionedUserIds
            .Where(id => id != selfId)
            .Distinct()
            .Select(id => new ChannelParticipant(id, ResolveDisplayName(message, id)))
            .ToList();

        content = _contentProcessor.ResolveUserMentions(content, mentioned.Select(p => (p.Id, p.DisplayName)));

        // Carried as data rather than folded into the text. Only the caller knows whether it can
        // show the model a picture or merely name the file, and describing it here would impose
        // one answer on both.
        var attachments = message.Attachments
            .Select(a => new ChannelAttachment(a.Id, a.Filename, a.ContentType, a.Url, a.Size))
            .ToList();

        return new ChannelMessage(
            message.Id,
            message.Author.Id,
            _contentProcessor.GetAuthorDisplayName(message.Author),
            message.Author.Id == selfId,
            content,
            message.Timestamp.ToUniversalTime(),
            mentioned,
            attachments);
    }

    /// <summary>
    /// Resolves through the guild first so a server nickname wins over the global username.
    /// </summary>
    /// <remarks>
    /// <c>DiscordSocketClient.GetUser</c> returns a <c>SocketGlobalUser</c>, never a
    /// <c>SocketGuildUser</c>, so resolving only that way reports the raw username. That is what
    /// made the same person read as "Venom" in the author prefix and "venom2409" inside the text
    /// of the same message.
    /// </remarks>
    private string ResolveDisplayName(IMessage message, ulong userId)
    {
        var guild = (message.Channel as SocketGuildChannel)?.Guild
                 ?? (message.Author as SocketGuildUser)?.Guild;

        var guildUser = guild?.GetUser(userId);

        if (guildUser is not null)
            return _contentProcessor.GetAuthorDisplayName(guildUser);

        var user = _discord.GetUser(userId);

        return user is null ? userId.ToString() : _contentProcessor.GetAuthorDisplayName(user);
    }
}
