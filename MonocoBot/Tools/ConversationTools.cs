using System.ComponentModel;
using Discord;
using Discord.WebSocket;
using Microsoft.Extensions.Options;
using MonocoBot.Configuration;
using MonocoBot.Services;

namespace MonocoBot.Tools;

public class ConversationTools
{
    private readonly DiscordSocketClient _discord;
    private readonly IChannelHistoryProvider _historyProvider;
    private readonly IMessageContextAccessor _contextAccessor;
    private readonly BotOptions _options;

    public ConversationTools(
        DiscordSocketClient discord,
        IChannelHistoryProvider historyProvider,
        IMessageContextAccessor contextAccessor,
        IOptions<BotOptions> options)
    {
        _discord = discord;
        _historyProvider = historyProvider;
        _contextAccessor = contextAccessor;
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
            $"[{m.TimestampUtc:yyyy-MM-dd HH:mm} UTC] {m.AuthorDisplayName}: {m.Content}");

        return $"{messages.Count} earlier message(s) in this channel:\n{string.Join("\n", lines)}";
    }
}
