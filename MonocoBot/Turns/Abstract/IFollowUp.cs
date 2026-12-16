namespace MonocoBot.Turns;

/// <summary>
/// Something a turn leaves to be done once its reply has gone.
/// </summary>
public interface IFollowUp
{
    /// <summary>
    /// Runs it, given the last message the turn has shown so far, and returns the last once it has run, so that what
    /// it holds can wait for an answer written after everything the requester was shown.
    /// </summary>
    Task<ulong> RunAsync(ulong lastShown);
}
