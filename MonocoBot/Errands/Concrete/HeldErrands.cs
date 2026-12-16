using Discord;
using MonocoBot.Turns;

namespace MonocoBot.Errands;

/// <summary>
/// What a DM turn held for anyone but the requester: shown to them once the reply has gone, and released only by
/// their next message saying <see cref="ReleaseWord"/>, written once all of it had been shown.
/// </summary>
/// <remarks>
/// Shown after the reply, never during it. The model writes its reply after every tool call, so a preview posted
/// from inside one could be followed by a reply imitating it, and the last thing the requester read before
/// answering would be the model's account of what goes. For the same reason anything the bot posts into the DM
/// after it from outside the turn, a reminder coming due or someone else's errand, drops it
/// (<see cref="IPendingConfirmations.NoteInterjection"/>). Everything a turn held is shown together, under a heading
/// that says how many there are, because one <see cref="ReleaseWord"/> releases them all. None is held until all
/// have been shown, so nothing waits on a word the requester was never asked for, and each waits for an answer
/// written after the last of them.
/// <para>
/// A turn holds at most <see cref="MostPerTurn"/>, each shown in at most <see cref="MostMessagesEach"/> messages. The
/// bot handles one message at a time, so a preview running to hundreds of messages would hold up everyone else while
/// Discord's rate limit let them out, and a message that needs that many to show as written is mostly marks. Where
/// each goes is shown within one message, so a place named almost wholly in characters shown as their codes is
/// refused rather than left to make Discord refuse the heading once the reply has gone.
/// </para>
/// </remarks>
public sealed class HeldErrands : IFollowUp
{
    public const string ReleaseWord = "send";
    public const int MostPerTurn = 3;
    public const int MostMessagesEach = 3;

    private const int MostDestinationLength = 1000;

    private readonly IMessageChannel _conversation;
    private readonly IPendingConfirmations _confirmations;
    private readonly MessageContext _context;
    private readonly Lock _gate = new();
    private readonly List<HeldErrand> _held = [];

    public HeldErrands(IMessageChannel conversation, IPendingConfirmations confirmations, MessageContext context)
    {
        _conversation = conversation;
        _confirmations = confirmations;
        _context = context;
    }

    public bool TryAdd(HeldErrand errand, out string refusal)
    {
        refusal = "";

        if (Verbatim.Chunks(errand.Content).Count > MostMessagesEach)
        {
            refusal = $"Refused: shown as written it would fill more than {MostMessagesEach} messages, because so much of it "
                + "would not show as itself. Nothing was held. Write it in plain text.";

            return false;
        }

        if (Verbatim.Show(errand.Destination).Length > MostDestinationLength)
        {
            refusal = "Refused: where it would go could not be shown, because so little of its name would show as itself. "
                + "Nothing was held.";

            return false;
        }

        lock (_gate)
        {
            if (_held.Count >= MostPerTurn)
            {
                refusal = $"Refused: {MostPerTurn} messages are already held this turn, the most one `{ReleaseWord}` releases. "
                    + "Nothing more was held.";

                return false;
            }

            _held.Add(errand);
        }

        return true;
    }

    public async Task<ulong> RunAsync(ulong lastShown)
    {
        HeldErrand[] held;

        lock (_gate)
        {
            held = [.. _held];
            _held.Clear();
        }

        if (held.Length == 0)
            return lastShown;

        var destinations = held.Select(errand => Verbatim.Show(errand.Destination)).ToList();
        var previews = held.Select(errand => Verbatim.Chunks(errand.Content)).ToList();

        lastShown = await ShowAsync(Heading(destinations, previews));

        for (var index = 0; index < held.Length; index++)
        {
            if (held.Length > 1)
                lastShown = await ShowAsync($"**{index + 1} of {held.Length}** goes {destinations[index]}:");

            foreach (var chunk in previews[index])
                lastShown = await ShowAsync(chunk);
        }

        foreach (var errand in held)
            _confirmations.Hold(_context, ReleaseWord, lastShown, errand.Release);

        return lastShown;
    }

    private string Heading(IReadOnlyList<string> destinations, IReadOnlyList<IReadOnlyList<string>> previews)
    {
        var minutes = $"{_confirmations.Window.TotalMinutes:0} minutes";
        var legend = Verbatim.Legend([.. destinations, .. previews.SelectMany(preview => preview)]);

        return destinations.Count == 1
            ? $"\U0001f4e8 Once it has all arrived, answer `{ReleaseWord}` within {minutes} and what follows goes {destinations[0]}. "
                + $"It is shown as written, with no formatting applied.{legend} Say anything else and it is dropped unsent."
            : $"\U0001f4e8 Once they have all arrived, answer `{ReleaseWord}` within {minutes} and all {destinations.Count} messages that follow go, "
                + $"each where its heading says. They are shown as written, with no formatting applied.{legend} "
                + "Say anything else and they are all dropped unsent.";
    }

    private async Task<ulong> ShowAsync(string text)
    {
        var shown = await _conversation.SendMessageAsync(text, allowedMentions: AllowedMentions.None, flags: MessageFlags.SuppressEmbeds);

        return shown.Id;
    }
}
