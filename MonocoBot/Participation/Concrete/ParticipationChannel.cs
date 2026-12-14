using Discord;
using Discord.WebSocket;

namespace MonocoBot.Participation;

/// <summary>
/// The channel a quiet period and a denylist entry apply to.
/// </summary>
public static class ParticipationChannel
{
    /// <summary>
    /// Collapses a thread onto the channel it hangs from.
    /// </summary>
    /// <remarks>
    /// A thread carries its own channel id, so keying participation on it directly would leave
    /// every thread under a denied channel still eligible — the denylist is the only off switch
    /// there is, and it would silently fail to cover them. Threads would also each receive their
    /// own quiet period, so a server that uses them heavily would reach the gate far more often
    /// than "once per channel" suggests.
    /// <para>
    /// Only <c>SocketThreadChannel</c> exposes a parent; <c>IThreadChannel</c> has no such member
    /// in Discord.Net 3.19, and it has no public constructor, so the thread branch is reasoned
    /// from that API rather than covered by a test. Verify it against a real thread.
    /// </para>
    /// </remarks>
    public static ulong IdOf(IMessageChannel channel)
        => (channel as SocketThreadChannel)?.ParentChannel?.Id ?? channel.Id;
}
