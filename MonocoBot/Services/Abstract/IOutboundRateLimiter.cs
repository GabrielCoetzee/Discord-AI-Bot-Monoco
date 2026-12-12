namespace MonocoBot.Services;

public interface IOutboundRateLimiter
{
    bool TryConsume(ulong userId, out int retryAfterMinutes);

    /// <summary>
    /// Returns a consumed slot when the guarded action was refused after authorisation. Without
    /// this, a refusal costs the requester budget for something that never happened.
    /// </summary>
    void Refund(ulong userId);
}
