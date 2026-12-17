using System.ComponentModel;
using MonocoBot.Guilds;
using MonocoBot.Time;
using MonocoBot.Turns;

namespace MonocoBot.Memory;

public class MemoryTools
{
    private readonly IMemoryStore _memoryStore;
    private readonly IMessageContextAccessor _contextAccessor;
    private readonly IUserResolver _userResolver;
    private readonly IBotTimeZone _timeZone;

    public MemoryTools(
        IMemoryStore memoryStore,
        IMessageContextAccessor contextAccessor,
        IUserResolver userResolver,
        IBotTimeZone timeZone)
    {
        _memoryStore = memoryStore;
        _contextAccessor = contextAccessor;
        _userResolver = userResolver;
        _timeZone = timeZone;
    }

    [Description("Commits a fact to long-term memory so it is still known in future conversations, days or weeks from now. " +
        "Use this whenever you learn something durable about a companion or the server. " +
        "Anything learned in a private message is stored privately and will never be surfaced in a public channel.")]
    public async Task<string> Remember(
        [Description("Who or what this fact is about — usually a person's display name")] string subject,
        [Description("The fact itself, as a short standalone statement that will still make sense out of context")] string fact,
        [Description("True to store this as shared server knowledge any companion may benefit from; false to tie it to the person you are speaking with")] bool sharedWithServer = false)
    {
        if (string.IsNullOrWhiteSpace(fact))
            return "Nothing was given to remember.";

        var context = _contextAccessor.Require();

        // Enforced here as well as by withholding the tool, so the rule holds on its own rather
        // than resting on which tool set a caller happened to pass. An unprompted turn has no
        // requester — the context names whoever merely spoke last — so there is nobody to own
        // the fact, and nobody who agreed to it being kept.
        if (context.IsUnprompted)
            return "Refused: I only keep things when someone asks me to, and nobody asked.";

        var storeToGuild = sharedWithServer && context.GuildId is not null;

        var entry = new MemoryEntry(
            Guid.NewGuid().ToString("n"),
            storeToGuild ? MemoryScope.Guild : MemoryScope.User,
            storeToGuild ? context.GuildId!.Value : context.RequesterId,
            string.IsNullOrWhiteSpace(subject) ? context.RequesterDisplayName : subject.Trim(),
            fact.Trim(),
            IsPrivate: !storeToGuild && context.IsDirectMessage,
            context.RequesterId,
            DateTimeOffset.UtcNow);

        try
        {
            var result = await _memoryStore.AddAsync(entry);

            if (!result.Stored)
                return $"Already remembered, nothing new committed: {entry.Subject} — {entry.Fact}";

            var scopeLabel = storeToGuild ? "shared server memory" : "memory";
            var confirmation = $"Committed to {scopeLabel}: {entry.Subject} — {entry.Fact}";

            return result.EvictedFact is null
                ? confirmation
                : $"{confirmation} (the oldest memory, \"{result.EvictedFact}\", faded to make room)";
        }
        catch (InvalidOperationException ex)
        {
            return $"Could not remember that: {ex.Message}";
        }
    }

    [Description("Looks up what is already remembered about a person or about the server. " +
        "Use this when asked what you remember, or when older knowledge about someone would help.")]
    public async Task<string> Recall(
        [Description("A person's display name, or 'server' for shared server knowledge")] string about)
    {
        var context = _contextAccessor.Require();
        var query = (about ?? "").Trim();

        try
        {
            if (IsServerQuery(query))
                return await RecallGuildAsync(context.GuildId);

            var isSelf = string.IsNullOrEmpty(query)
                || query.Equals(context.RequesterDisplayName, StringComparison.OrdinalIgnoreCase);

            if (isSelf)
                return await RecallUserAsync(context.RequesterId, context.RequesterDisplayName, includePrivate: context.IsDirectMessage);

            var candidates = _userResolver.FindCandidates(context.RequesterId, query);

            if (candidates.Count == 0)
                return $"No companion here answers to '{query}', and nothing is remembered under that name.";

            var target = candidates[0];

            return await RecallUserAsync(target.Id, target.DisplayName, includePrivate: false);
        }
        catch (InvalidOperationException ex)
        {
            return $"Could not consult my memory: {ex.Message}";
        }
    }

    [Description("Removes remembered facts that match the given text. Use this when someone asks you to forget something.")]
    public async Task<string> Forget(
        [Description("Text identifying what to forget — matched against remembered subjects and facts")] string match)
    {
        if (string.IsNullOrWhiteSpace(match))
            return "Nothing was given to forget.";

        var context = _contextAccessor.Require();

        try
        {
            // Only a private conversation may match private memories: in a public channel the
            // reported count would itself confirm that a privately-told fact exists.
            var includePrivate = context.IsDirectMessage;

            var removed = await _memoryStore.RemoveAsync(MemoryScope.User, context.RequesterId, match.Trim(), includePrivate);

            if (context.GuildId is not null)
                removed += await _memoryStore.RemoveAsync(MemoryScope.Guild, context.GuildId.Value, match.Trim(), includePrivate);

            return removed == 0
                ? $"Nothing remembered matches '{match}'."
                : $"Struck {removed} memory(ies) matching '{match}'.";
        }
        catch (InvalidOperationException ex)
        {
            return $"Could not forget that: {ex.Message}";
        }
    }

    private static bool IsServerQuery(string query)
        => query.Equals("server", StringComparison.OrdinalIgnoreCase)
        || query.Equals("the server", StringComparison.OrdinalIgnoreCase)
        || query.Equals("everyone", StringComparison.OrdinalIgnoreCase);

    private async Task<string> RecallGuildAsync(ulong? guildId)
    {
        if (guildId is null)
            return "There is no server here — this is a private conversation.";

        var entries = await _memoryStore.GetAsync(MemoryScope.Guild, guildId.Value);

        return Format("shared server knowledge", entries.Where(e => !e.IsPrivate));
    }

    private async Task<string> RecallUserAsync(ulong userId, string displayName, bool includePrivate)
    {
        var entries = await _memoryStore.GetAsync(MemoryScope.User, userId);
        var visible = includePrivate ? entries : entries.Where(e => !e.IsPrivate);

        return Format(displayName, visible);
    }

    private string Format(string label, IEnumerable<MemoryEntry> entries)
    {
        var lines = entries
            .OrderBy(e => e.RecordedAt)
            .Select(e => $"- {e.Subject}: {e.Fact} (recorded {_timeZone.Local(e.RecordedAt):yyyy-MM-dd})")
            .ToList();

        return lines.Count == 0
            ? $"Nothing is remembered about {label} yet."
            : $"Remembered about {label}:\n{string.Join("\n", lines)}";
    }
}
