using System.Text;
using Discord;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MonocoBot.Configuration;
using MonocoBot.Guilds;
using MonocoBot.Memory;
using MonocoBot.Time;
using MonocoBot.Turns;

namespace MonocoBot.Conversation;

public class ConversationBuilder : IConversationBuilder
{
    private const int MaxListedServers = 25;

    private readonly ISystemPromptProvider _systemPromptProvider;
    private readonly IChannelHistoryProvider _historyProvider;
    private readonly IMemoryStore _memoryStore;
    private readonly IAttachmentImageLoader _imageLoader;
    private readonly IGuildDirectory _guilds;
    private readonly IBotTimeZone _timeZone;
    private readonly ILogger<ConversationBuilder> _logger;
    private readonly BotOptions _options;

    public ConversationBuilder(
        ISystemPromptProvider systemPromptProvider,
        IChannelHistoryProvider historyProvider,
        IMemoryStore memoryStore,
        IAttachmentImageLoader imageLoader,
        IGuildDirectory guilds,
        IBotTimeZone timeZone,
        ILogger<ConversationBuilder> logger,
        IOptions<BotOptions> options)
    {
        _systemPromptProvider = systemPromptProvider;
        _historyProvider = historyProvider;
        _memoryStore = memoryStore;
        _imageLoader = imageLoader;
        _guilds = guilds;
        _timeZone = timeZone;
        _logger = logger;
        _options = options.Value;
    }

    public Task<List<ChatMessage>> BuildAddressedAsync(
        MessageContext context,
        IMessageChannel channel,
        IMessage triggeringMessage,
        CancellationToken cancellationToken = default)
        => BuildCoreAsync(context, channel, triggeringMessage, unprompted: false, cancellationToken);

    public Task<List<ChatMessage>> BuildAmbientAsync(
        MessageContext context,
        IMessageChannel channel,
        IMessage triggeringMessage,
        CancellationToken cancellationToken = default)
        => BuildCoreAsync(context, channel, triggeringMessage, unprompted: true, cancellationToken);

    private async Task<List<ChatMessage>> BuildCoreAsync(
        MessageContext context,
        IMessageChannel channel,
        IMessage triggeringMessage,
        bool unprompted,
        CancellationToken cancellationToken)
    {
        // One extra: the triggering message is itself in the fetched window, so without this the
        // configured window would yield one fewer message of actual prior context.
        var history = await _historyProvider.GetRecentAsync(
            channel,
            _options.ChannelHistoryWindow + 1,
            cancellationToken: cancellationToken);

        var turns = new List<ChannelMessage>(history);

        if (!turns.Any(m => m.Id == triggeringMessage.Id))
            turns.Add(_historyProvider.Describe(triggeringMessage));

        // What the people here wrote is theirs to have opened; what the bot wrote is not, since the model wrote it.
        foreach (var turn in turns.Where(t => !t.IsSelf))
            context.Links.AdmitEveryLinkIn(turn.Content);

        // The stable prompt is kept as its own message and live context as a second one, so the
        // large prefix stays byte-identical between calls and remains eligible for prompt caching.
        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, _systemPromptProvider.GetSystemPrompt()),
            new(ChatRole.System, await BuildLiveContextAsync(context, turns, unprompted, cancellationToken))
        };

        var images = await _imageLoader.LoadAsync(turns, cancellationToken);

        foreach (var turn in turns)
            messages.Add(ToChatMessage(turn, images));

        return messages;
    }

    /// <remarks>
    /// An image the loader fetched rides along as content the model can look at; one it could not
    /// is named in the text as something unseen. Saying nothing for the second case is what
    /// produced the original complaint in reverse — the model was handed a filename, took it for
    /// a picture it ought to be able to describe, and had to admit it could not.
    /// </remarks>
    private ChatMessage ToChatMessage(ChannelMessage message, IReadOnlyDictionary<ulong, LoadedImage> images)
    {
        // The assistant role carries text only, and the bot posts no files of its own.
        if (message.IsSelf)
            return new ChatMessage(ChatRole.Assistant, message.Content);

        var stamp = TimeZoneInfo.ConvertTime(message.TimestampUtc, _timeZone.Zone).ToString("yyyy-MM-dd HH:mm");
        var seen = message.Attachments.Where(a => images.ContainsKey(a.Id)).ToList();
        var unseen = message.Attachments.Where(a => !images.ContainsKey(a.Id)).ToList();

        var text = $"[{message.AuthorDisplayName} at {stamp}]: {message.Content}{DescribeUnseen(unseen)}".TrimEnd();

        if (seen.Count == 0)
            return new ChatMessage(ChatRole.User, text);

        List<AIContent> contents = [new TextContent(text)];

        contents.AddRange(seen.Select(a => new DataContent(images[a.Id].Bytes, images[a.Id].MediaType)));

        return new ChatMessage(ChatRole.User, contents);
    }

    private static string DescribeUnseen(IReadOnlyList<ChannelAttachment> unseen)
    {
        if (unseen.Count == 0)
            return "";

        return $" [attached, which you cannot see: {string.Join(", ", unseen.Select(a => a.Filename))}]";
    }

    private async Task<string> BuildLiveContextAsync(
        MessageContext context,
        IReadOnlyList<ChannelMessage> turns,
        bool unprompted,
        CancellationToken cancellationToken)
    {
        var builder = new StringBuilder();

        builder.AppendLine("# Live context");
        builder.AppendLine();
        // Local, not UTC. Told the time in UTC the model wrote its timestamps in UTC, so "remind
        // me at 22:00" was scheduled for midnight. The zone is named and the offset shown so a
        // time said in another zone can still be converted rather than guessed at.
        var now = _timeZone.Now;

        builder.AppendLine(
            $"Current time: {now:dddd, yyyy-MM-dd HH:mm} ({now:zzz}, {_timeZone.Zone.Id}). " +
            "Every time you are shown is in this zone, and times anyone names are too unless they say otherwise.");
        builder.AppendLine(unprompted
            ? $"Most recent speaker: {context.RequesterDisplayName}"
            : $"Speaking with: {context.RequesterDisplayName}");
        // The closing sentence of the private case is about what may be repeated, not about reach.
        // Without it the line reads as confinement, and the bot has refused errands elsewhere on
        // the strength of being in a DM.
        builder.AppendLine(context.IsDirectMessage
            ? "Setting: a private direct message. Nobody else can read this. That governs what you may repeat, not where you may act: from here you can still reach any person or channel you could reach anywhere else."
            : "Setting: a public server channel. Anyone here can read what you say.");

        AppendRoster(builder, context, turns);

        if (!unprompted)
            AppendReach(builder, context);

        await AppendMemoriesAsync(builder, context, cancellationToken);

        if (unprompted)
            AppendUnpromptedInstruction(builder);

        return builder.ToString().TrimEnd();
    }

    /// <summary>
    /// The one place mention syntax is supplied to the model.
    /// </summary>
    /// <remarks>
    /// Kept out of the transcript on purpose: anything written into message text is replayed to
    /// the model as its own prior words and comes back imitated. A roster is plainly reference
    /// material, so it is used rather than copied.
    /// </remarks>
    private static void AppendRoster(StringBuilder builder, MessageContext context, IReadOnlyList<ChannelMessage> turns)
    {
        var roster = new Dictionary<ulong, string> { [context.RequesterId] = context.RequesterDisplayName };

        foreach (var turn in turns.Where(t => !t.IsSelf))
            roster[turn.AuthorId] = turn.AuthorDisplayName;

        foreach (var participant in turns.SelectMany(t => t.Mentioned))
            roster[participant.Id] = participant.DisplayName;

        builder.AppendLine();
        builder.AppendLine("## Who is here");
        builder.AppendLine();
        builder.AppendLine(
            "To ping one of them in what you say here, write their mention exactly as given; otherwise use their name alone. "
          + "Neither applies to a message you are sent to carry, which is headed with its own summons.");
        builder.AppendLine();

        foreach (var (id, displayName) in roster.OrderBy(entry => entry.Value))
            builder.AppendLine($"- {displayName} — <@{id}>");
    }

    /// <summary>
    /// The servers the requester shares with the bot, named rather than asserted.
    /// </summary>
    /// <remarks>
    /// An assurance that reach is unrestricted was already two lines above the roster and was
    /// contradicted anyway: asked from a direct message to speak in another server, the bot
    /// answered that its paws were bound to this hall — the same refusal a previous fix had
    /// already addressed with prose. A named server is a fact the model reads; an assurance is an
    /// instruction it can skip, and skipping instructions is what a low reasoning effort does
    /// first. The prose stays as the fallback for when nothing resolves.
    /// <para>
    /// Withheld on an unprompted turn for the reason <c>FindChannel</c> is: it lists the servers
    /// of whoever merely spoke last, on a turn that person did not ask for. Enforced at the call
    /// site and again here, so the rule does not rest on which entry point a caller chose.
    /// </para>
    /// <para>
    /// Omitted entirely when nothing resolves, never rendered empty. The member cache fills
    /// asynchronously after GUILD_CREATE, so an empty answer may mean the cache is cold rather
    /// than that the requester shares no server — and an empty list states, as fact, the very
    /// limit this section exists to disprove.
    /// </para>
    /// <para>
    /// **The list says outright that it is not a census, and that is load-bearing.** The guard
    /// above only catches a cache that resolved nothing; a cache that resolved *some* of the
    /// guilds renders a confident list with a real server missing from it, which is the same
    /// reach lie backed by data rather than merely assumed — harder to shake than the prose, not
    /// easier. The roster carries the same hedge for the same reason. It also covers the cap,
    /// which is why no separate truncation notice is needed.
    /// </para>
    /// </remarks>
    private void AppendReach(StringBuilder builder, MessageContext context)
    {
        if (context.IsUnprompted)
            return;

        var servers = _guilds.GuildsSharedWith(context.RequesterId)
            .OrderBy(guild => guild.Name, StringComparer.OrdinalIgnoreCase)
            .Take(MaxListedServers)
            .ToList();

        if (servers.Count == 0)
            return;

        builder.AppendLine();
        builder.AppendLine("## Servers you can reach");
        builder.AppendLine();
        builder.AppendLine(
            "These are the servers you and they both belong to. You can carry words into them from wherever you "
          + "happen to be standing, this hall included; which channels stand open is settled when you look, and "
          + "again when you speak. This is what is known of them at this moment and not a complete census — look "
          + "before you conclude a server is beyond you. Reference, not prose: use it, never recite it.");
        builder.AppendLine();

        foreach (var server in servers)
            builder.AppendLine($"- {server.Name}{(server.Id == context.GuildId ? " — where you are now" : "")}");
    }

    private static void AppendUnpromptedInstruction(StringBuilder builder)
    {
        builder.AppendLine();
        builder.AppendLine("## Nobody addressed you");
        builder.AppendLine();
        builder.AppendLine(
            "You are simply present, reading the channel as any resident would. Speak only if you genuinely "
          + "have something to add — a real remark, a correction, a joke that lands, a fact you happen to know. "
          + $"If you do not, reply with exactly {Constants.SilenceSentinel} and nothing else.");
        builder.AppendLine();
        builder.AppendLine(
            "Silence is the ordinary outcome and costs you nothing. Do not greet, do not announce yourself, "
          + "do not ask whether anyone needs anything, and do not restate what was already said. When you do "
          + "speak, one or two sentences.");
    }

    private async Task AppendMemoriesAsync(StringBuilder builder, MessageContext context, CancellationToken cancellationToken)
    {
        var memories = await LoadMemoriesAsync(context, cancellationToken);

        if (memories.Count == 0)
            return;

        builder.AppendLine();
        builder.AppendLine("## What you remember");
        builder.AppendLine();

        foreach (var memory in memories.OrderBy(m => m.Subject).ThenBy(m => m.RecordedAt))
            builder.AppendLine($"- {FormatMemory(memory, context)}");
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
