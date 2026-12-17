namespace MonocoBot.Participation;

/// <summary>
/// The cheap in-process decision about whether an unprompted turn is worth paying for. Nothing
/// here calls the model; it only decides whether the model is asked at all.
/// </summary>
public interface IAmbientParticipationGate
{
    void NoteActivity(ulong channelId);

    bool TryOpen(ulong channelId);

    void NoteSpoke(ulong channelId);

    /// <summary>
    /// Returns the permit taken by <see cref="TryOpen"/> when the turn it authorised never
    /// reached the model. The quiet period is deliberately left in place.
    /// </summary>
    void RefundPermit();
}
