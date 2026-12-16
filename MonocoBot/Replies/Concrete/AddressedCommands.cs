using MonocoBot.Errands;
using MonocoBot.Memory;
using MonocoBot.Turns;

namespace MonocoBot.Replies;

public class AddressedCommands : IAddressedCommands
{
    private static readonly string[] ForgetRequests = ["clear", "reset", ForgetConfirmation.Word];

    private readonly IPendingConfirmations _confirmations;
    private readonly IMemoryStore _memoryStore;
    private readonly ILogger<AddressedCommands> _logger;

    public AddressedCommands(IPendingConfirmations confirmations, IMemoryStore memoryStore, ILogger<AddressedCommands> logger)
    {
        _confirmations = confirmations;
        _memoryStore = memoryStore;
        _logger = logger;
    }

    /// <remarks>
    /// Every message is first an answer to whatever is held for the requester here, which it releases or drops,
    /// and a drop is said aloud: otherwise the model would read "yes, send it" beneath a preview and could report
    /// as sent what never went. The forget command then only asks: a bare "clear" or "reset" answering anything the
    /// bot said used to wipe every memory on the spot, so it now takes <see cref="ForgetConfirmation.Word"/> as the
    /// requester's next message, held once the question has gone (<see cref="HoldOnceAsked"/>), and a second "clear"
    /// asks again rather than counting as the answer. A <see cref="HeldErrands.ReleaseWord"/> in a DM, where errands
    /// are held, is answered here even with nothing waiting, for the same reason as a drop. Anywhere else nothing is
    /// ever held under it, so it is the model's to answer, perhaps to a question of its own.
    /// </remarks>
    public async Task<CommandReply> TryHandleAsync(MessageContext context, ulong messageId, string content, ulong? repliesTo = null)
    {
        var answer = await _confirmations.AnswerAsync(context, messageId, content, repliesTo);
        var dropped = answer.Early.Select(DroppedUnseen)
            .Concat(answer.Interrupted.Select(DroppedInterrupted))
            .Concat(answer.Misdirected.Select(DroppedMisdirected))
            .Concat(answer.Dropped.Select(Dropped))
            .ToList();

        if (answer.Outcome is { } outcome)
            return CommandReply.Answer(Lines(dropped, outcome));

        if (ForgetRequests.Any(request => ConfirmationWord.IsSaidIn(content, request)))
        {
            context.FollowUps.Get(() => new HoldOnceAsked(_confirmations, context, ForgetConfirmation.Word, () => ForgetAsync(context)));

            return CommandReply.Answer(Lines(dropped, ForgetConfirmation.Ask(_confirmations.Window, context.IsDirectMessage)));
        }

        if (context.IsDirectMessage && ConfirmationWord.IsSaidIn(content, HeldErrands.ReleaseWord))
            return CommandReply.Answer(answer.Early.Concat(answer.Interrupted).Concat(answer.Misdirected).Contains(HeldErrands.ReleaseWord)
                ? string.Join("\n", dropped)
                : Lines(dropped, NothingWaiting()));

        return dropped.Count == 0
            ? CommandReply.Nothing
            : CommandReply.Aside(string.Join("\n", dropped));
    }

    private static string Dropped(string word)
        => $"\U0001f5d1\ufe0f Dropped: what was waiting on `{word}` needed that word on its own, so it was not done.";

    private static string DroppedUnseen(string word)
        => $"\U0001f5d1\ufe0f Dropped: you wrote before I had finished showing what was waiting on `{word}`, so it was not done.";

    private static string DroppedInterrupted(string word)
        => $"\U0001f5d1\ufe0f Dropped: something else was posted here after what was waiting on `{word}` was shown, so it was not done. Ask again to see it last.";

    private static string DroppedMisdirected(string word)
        => $"\U0001f5d1\ufe0f Dropped: you replied to a message you had already answered, not to what was waiting on `{word}`, so it was not done. Ask again if it should still go.";

    private string NothingWaiting()
        => $"\U0001f4ed Nothing is waiting on `{HeldErrands.ReleaseWord}`, so nothing was sent: what is held lapses after "
         + $"{_confirmations.Window.TotalMinutes:0} minutes, and is forgotten if I restart. Ask again if it should still go.";

    private static string Lines(IEnumerable<string> first, string last) => string.Join("\n", first.Append(last));

    private async Task<string> ForgetAsync(MessageContext context)
    {
        try
        {
            var removed = await _memoryStore.ClearAsync(MemoryScope.User, context.RequesterId);

            return ForgetConfirmation.Describe(removed, context.IsDirectMessage);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to clear memories for {User}", context.RequesterId);

            return "❌ I could not clear my memory. The details are in my logs.";
        }
    }
}
