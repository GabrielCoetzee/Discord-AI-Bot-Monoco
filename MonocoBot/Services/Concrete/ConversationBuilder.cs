using System.Text;
using Discord;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MonocoBot.Configuration;
using MonocoBot.Models;
using MonocoBot.Models.Memory;

namespace MonocoBot.Services;

public class ConversationBuilder : IConversationBuilder
{
    private readonly ISystemPromptProvider _systemPromptProvider;
    private readonly IChannelHistoryProvider _historyProvider;
    private readonly IMemoryStore _memoryStore;
    private readonly ILogger<ConversationBuilder> _logger;
    private readonly BotOptions _options;

    public ConversationBuilder(
        ISystemPromptProvider systemPromptProvider,
        IChannelHistoryProvider historyProvider,
        IMemoryStore memoryStore,
        ILogger<ConversationBuilder> logger,
        IOptions<BotOptions> options)
    {
        _systemPromptProvider = systemPromptProvider;
        _historyProvider = historyProvider;
        _memoryStore = memoryStore;
        _logger = logger;
        _options = options.Value;
    }

    public async Task<List<ChatMessage>> BuildAsync(
        MessageContext context,
        IMessageChannel channel,
        IMessage triggeringMessage,
        CancellationToken cancellationToken = default)
    {
        // The stable prompt is kept as its own message and live context as a second one, so the
        // large prefix stays byte-identical between calls and remains eligible for prompt caching.
        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, _systemPromptProvider.GetSystemPrompt()),
            new(ChatRole.System, await BuildLiveContextAsync(context, cancellationToken))
        };

        // One extra: the triggering message is itself in the fetched window, so without this the
        // configured window would yield one fewer message of actual prior context.
        var history = await _historyProvider.GetRecentAsync(
            channel,
            _options.ChannelHistoryWindow + 1,
            cancellationToken: cancellationToken);

        foreach (var message in history)
            messages.Add(ToChatMessage(message));

        if (!history.Any(m => m.Id == triggeringMessage.Id))
            messages.Add(ToChatMessage(_historyProvider.Describe(triggeringMessage)));

        return messages;
    }

    private static ChatMessage ToChatMessage(ChannelMessage message)
    {
        if (message.IsSelf)
            return new ChatMessage(ChatRole.Assistant, message.Content);

        var stamp = message.TimestampUtc.ToString("yyyy-MM-dd HH:mm 'UTC'");

        return new ChatMessage(ChatRole.User,
            $"[Display Name: {message.AuthorDisplayName} | Mention: <@{message.AuthorId}> | Sent: {stamp}]: {message.Content}");
    }

    private async Task<string> BuildLiveContextAsync(MessageContext context, CancellationToken cancellationToken)
    {
        var builder = new StringBuilder();

        builder.AppendLine("# Live context");
        builder.AppendLine();
        builder.AppendLine($"Current time: {DateTimeOffset.UtcNow:dddd, yyyy-MM-dd HH:mm 'UTC'}");
        builder.AppendLine($"Speaking with: {context.RequesterDisplayName} (<@{context.RequesterId}>)");
        builder.AppendLine(context.IsDirectMessage
            ? "Setting: a private direct message. Nobody else can read this."
            : "Setting: a public server channel. Anyone here can read what you say.");

        var memories = await LoadMemoriesAsync(context, cancellationToken);

        if (memories.Count == 0)
            return builder.ToString().TrimEnd();

        builder.AppendLine();
        builder.AppendLine("## What you remember");
        builder.AppendLine();

        foreach (var memory in memories.OrderBy(m => m.Subject).ThenBy(m => m.RecordedAt))
            builder.AppendLine($"- {FormatMemory(memory, context)}");

        return builder.ToString().TrimEnd();
    }

    private static string FormatMemory(MemoryEntry memory, MessageContext context)
    {
        var marker = memory.IsPrivate && context.IsDirectMessage ? " (told to you in confidence)" : "";

        return $"**{memory.Subject}**: {memory.Fact}{marker}";
    }

    private async Task<List<MemoryEntry>> LoadMemoriesAsync(MessageContext context, CancellationToken cancellationToken)
    {
        try
        {
            var candidates = new List<MemoryEntry>(
                await _memoryStore.GetAsync(MemoryScope.User, context.RequesterId, cancellationToken));

            if (context.GuildId is not null)
                candidates.AddRange(await _memoryStore.GetAsync(MemoryScope.Guild, context.GuildId.Value, cancellationToken));

            // One visibility rule applied to every scope. Guild entries are written non-private,
            // but filtering them here too means the invariant is enforced on read rather than
            // resting solely on the write site.
            if (context.IsDirectMessage)
                return candidates;

            return [.. candidates.Where(m => !m.IsPrivate)];
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not load memories for {User}; continuing without them.", context.RequesterId);

            return [];
        }
    }
}
