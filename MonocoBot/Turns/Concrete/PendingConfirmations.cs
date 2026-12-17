namespace MonocoBot.Turns;

/// <summary>
/// Held per requester and per channel, so nobody else can answer for them and a word said anywhere else does
/// nothing. Only their next message to the bot there counts: someone who says "clear" twice must not have both
/// carried out by one word. Kept in memory: a restart forgets what was held, which costs asking again.
/// </summary>
/// <remarks>
/// "Next" is the order Discord hands messages over, which is not the order they were written: the bot handles one
/// message at a time, so whatever the requester types while a turn is still running reaches it only once that turn
/// has asked and held what it asks about. A second "clear" typed then answers a question its writer never saw, so
/// the answer must also have been written after the last message that asked, and Discord's ids, which rise with the
/// time a message was written, say whether it was.
/// </remarks>
public class PendingConfirmations : IPendingConfirmations
{
    private readonly TimeProvider _clock;
    private readonly ILogger<PendingConfirmations> _logger;
    private readonly Lock _gate = new();
    private readonly List<Held> _held = [];
    private readonly Dictionary<(ulong RequesterId, ulong ChannelId), LastAnswer> _lastAnswers = [];

    public PendingConfirmations(TimeProvider clock, ILogger<PendingConfirmations> logger)
    {
        _clock = clock;
        _logger = logger;
    }

    public TimeSpan Window { get; } = TimeSpan.FromMinutes(10);

    public void Hold(MessageContext context, string word, ulong askedIn, Func<Task<string>> action)
    {
        var now = _clock.GetUtcNow();

        lock (_gate)
        {
            _held.RemoveAll(held => held.LapsesAt <= now);
            _held.Add(new Held(context.RequesterId, context.ChannelId, word.Trim(), askedIn, action, now + Window));
        }
    }

    public async Task<ConfirmationAnswer> AnswerAsync(MessageContext context, ulong messageId, string content, ulong? repliesTo = null)
    {
        var now = _clock.GetUtcNow();
        var key = (context.RequesterId, context.ChannelId);
        List<Held> answered;
        LastAnswer? previous;

        lock (_gate)
        {
            _held.RemoveAll(held => held.LapsesAt <= now);

            answered = _held.FindAll(held => held.AwaitsAnswerFrom(context));

            _held.RemoveAll(held => held.AwaitsAnswerFrom(context));

            foreach (var lapsed in _lastAnswers.Where(entry => entry.Value.ForgottenAt <= now).Select(entry => entry.Key).ToList())
                _lastAnswers.Remove(lapsed);

            previous = _lastAnswers.GetValueOrDefault(key);
            _lastAnswers[key] = new LastAnswer(messageId, now + Window + Window);
        }

        var early = answered.FindAll(held => !held.WasAskedBefore(messageId));
        var misdirected = RepliesToWhatWasAnswered(repliesTo, previous) ? answered.Except(early).ToList() : [];
        var heard = answered.Except(early).Except(misdirected).ToList();
        var released = heard.FindAll(held => held.IsReleasedBy(content));
        var dropped = heard.Except(released);

        if (released.Count == 0)
            return new ConfirmationAnswer(null, Words(dropped), Words(early), Words(misdirected));

        var outcomes = new List<string>();

        foreach (var held in released)
            outcomes.Add(await RunAsync(held));

        return new ConfirmationAnswer(string.Join("\n", outcomes), Words(dropped), Words(early), Words(misdirected));
    }

    /// <remarks>
    /// Whatever is held now was shown after the requester's last answer here, so a reply to that answer or to anything
    /// before it answers something already settled, such as a question that was dropped, rather than what is held.
    /// </remarks>
    private static bool RepliesToWhatWasAnswered(ulong? repliesTo, LastAnswer? previous)
        => repliesTo is { } replied && previous is not null && replied <= previous.MessageId;

    private static List<string> Words(IEnumerable<Held> held)
        => held
            .Select(each => each.Word)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private async Task<string> RunAsync(Held held)
    {
        try
        {
            return await held.Action();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "A held action failed once {RequesterId} confirmed it", held.RequesterId);

            return "❌ That could not be done. The details are in my logs.";
        }
    }

    private sealed record Held(
        ulong RequesterId,
        ulong ChannelId,
        string Word,
        ulong AskedIn,
        Func<Task<string>> Action,
        DateTimeOffset LapsesAt)
    {
        public bool AwaitsAnswerFrom(MessageContext context)
            => RequesterId == context.RequesterId && ChannelId == context.ChannelId;

        public bool WasAskedBefore(ulong messageId) => AskedIn < messageId;

        public bool IsReleasedBy(string content) => ConfirmationWord.IsSaidIn(content, Word);
    }

    private sealed record LastAnswer(ulong MessageId, DateTimeOffset ForgottenAt);
}
