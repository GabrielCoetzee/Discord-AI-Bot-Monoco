namespace MonocoBot.Turns;

/// <summary>
/// What a turn leaves to be done once its reply has gone: one of each kind, run in the order first asked for, and
/// each only once. Each is told the last message shown before it, so what it holds waits for an answer written after
/// everything the requester was shown.
/// </summary>
public sealed class TurnFollowUps
{
    private readonly Lock _gate = new();
    private readonly List<IFollowUp> _waiting = [];

    public T Get<T>(Func<T> create) where T : class, IFollowUp
    {
        lock (_gate)
        {
            if (_waiting.OfType<T>().FirstOrDefault() is { } existing)
                return existing;

            var followUp = create();

            _waiting.Add(followUp);

            return followUp;
        }
    }

    public async Task RunAsync(ulong lastShown)
    {
        IFollowUp[] due;

        lock (_gate)
        {
            due = [.. _waiting];
            _waiting.Clear();
        }

        foreach (var followUp in due)
            lastShown = await followUp.RunAsync(lastShown);
    }
}
