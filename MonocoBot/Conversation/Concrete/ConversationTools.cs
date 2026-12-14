using System.ComponentModel;
using Discord;
using Discord.WebSocket;
using Microsoft.Extensions.Options;
using MonocoBot.Configuration;
using MonocoBot.Replies;
using MonocoBot.Time;

namespace MonocoBot.Conversation;

public class ConversationTools
{
    private readonly DiscordSocketClient _discord;
    private readonly IChannelHistoryProvider _historyProvider;
    private readonly IMessageContextAccessor _contextAccessor;
    private readonly IBotTimeZone _timeZone;
    private readonly BotOptions _options;

    public ConversationTools(
        DiscordSocketClient discord,
        IChannelHistoryProvider historyProvider,
        IMessageContextAccessor contextAccessor,
        IBotTimeZone timeZone,
        IOptions<BotOptions> options)
    {
        _discord = discord;
        _historyProvider = historyProvider;
        _contextAccessor = contextAccessor;
        _timeZone = timeZone;
        _options = options.Value;
    }

    [Description("Reads further back through this channel's conversation than the recent messages you were already given. " +
        "Use this when someone refers to something said earlier that you cannot see.")]
    public async Task<string> ReadChannelHistory(
        [Description("How many messages to read back, up to 100")] int count = 50,
        [Description("Optional message ID to read backwards from; leave empty to read back from the present")] ulong? beforeMessageId = null)
    {
        var context = _contextAccessor.Require();

        if (_discord.GetChannel(context.ChannelId) is not IMessageChannel channel)
            return "I cannot reach this channel's history.";

        var limit = Math.Clamp(count, 1, _options.MaxChannelHistoryFetch);
        var messages = await _historyProvider.GetRecentAsync(channel, limit, beforeMessageId);

        if (messages.Count == 0)
            return "There is nothing further back to read.";

        var lines = messages.Select(m =>
            $"[{TimeZoneInfo.ConvertTime(m.TimestampUtc, _timeZone.Zone):yyyy-MM-dd HH:mm}] {m.AuthorDisplayName}: {Render(m)}");

        return $"{messages.Count} earlier message(s) in this channel:\n{string.Join("\n", lines)}";
    }

    /// <summary>
    /// Names a message's attachments and says plainly that this reading cannot show them.
    /// </summary>
    /// <remarks>
    /// Recent images do reach the model as pictures, but nothing read back through here can: the
    /// tool answers in text. Listing a filename without saying so is what lets a file be taken
    /// for one that was looked at.
    /// </remarks>
    private static string Render(ChannelMessage message)
    {
        if (message.Attachments.Count == 0)
            return message.Content;

        var files = string.Join(", ", message.Attachments.Select(a => a.Filename));

        return $"{message.Content} [attached: {files} — files this reading cannot show you]".TrimStart();
    }
}
