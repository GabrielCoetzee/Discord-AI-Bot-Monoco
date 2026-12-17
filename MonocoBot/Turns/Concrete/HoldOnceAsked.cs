namespace MonocoBot.Turns;

/// <summary>
/// Holds an action on the requester's word once the reply asking for it has gone, so that only a message written
/// after that reply can answer it.
/// </summary>
/// <remarks>
/// Held from the turn itself, the question would wait on an answer typed before it had even arrived: the bot handles
/// one message at a time, so a second "clear" sent in haste reaches it only after the first has been answered, and
/// would have been taken for the answer.
/// </remarks>
public sealed class HoldOnceAsked : IFollowUp
{
    private readonly IPendingConfirmations _confirmations;
    private readonly MessageContext _context;
    private readonly string _word;
    private readonly Func<Task<string>> _action;

    public HoldOnceAsked(IPendingConfirmations confirmations, MessageContext context, string word, Func<Task<string>> action)
    {
        _confirmations = confirmations;
        _context = context;
        _word = word;
        _action = action;
    }

    public Task<ulong> RunAsync(ulong lastShown)
    {
        _confirmations.Hold(_context, _word, lastShown, _action);

        return Task.FromResult(lastShown);
    }
}
