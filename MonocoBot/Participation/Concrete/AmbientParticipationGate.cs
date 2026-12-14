using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using MonocoBot.Configuration;

namespace MonocoBot.Participation;

/// <summary>
/// Bounds unprompted participation: a per-channel quiet period and activity threshold, a channel
/// denylist, and one hourly ceiling across every channel and server.
/// </summary>
/// <remarks>
/// State is in memory by design. A restart forgets the quiet periods, which at worst lets the bot
/// speak once sooner than it would have; persisting it would buy nothing for that.
/// <para>
/// The hourly permit is spent when the gate opens, not when a message is sent, because the cost
/// being bounded is the inference. A turn the model declines was still paid for.
/// </para>
/// </remarks>
public class AmbientParticipationGate : IAmbientParticipationGate
{
    private readonly ConcurrentDictionary<ulong, ChannelActivity> _channels = new();
    private readonly HashSet<ulong> _deniedChannelIds;
    private readonly SlidingWindow _hourlyBudget;
    private readonly TimeSpan _cooldown;
    private readonly int _messagesBeforeSpeaking;
    private readonly bool _enabled;

    public AmbientParticipationGate(IOptions<BotOptions> options)
    {
        var settings = options.Value;

        _enabled = settings.AmbientParticipationEnabled;
        _deniedChannelIds = [.. settings.AmbientDeniedChannelIds];
        _cooldown = TimeSpan.FromMinutes(settings.AmbientCooldownMinutes);
        _messagesBeforeSpeaking = settings.AmbientMessagesBeforeSpeaking;
        _hourlyBudget = new SlidingWindow(settings.MaxAmbientRepliesPerHour, TimeSpan.FromHours(1));
    }

    public void NoteActivity(ulong channelId)
    {
        var activity = ActivityFor(channelId);

        lock (activity)
            activity.MessagesSinceConsidered++;
    }

    public bool TryOpen(ulong channelId)
    {
        if (!_enabled || _deniedChannelIds.Contains(channelId))
            return false;

        var activity = ActivityFor(channelId);

        lock (activity)
        {
            if (activity.MessagesSinceConsidered < _messagesBeforeSpeaking)
                return false;

            if (DateTimeOffset.UtcNow - activity.LastConsideredUtc < _cooldown)
                return false;

            // Checked last so a refusal by the cheap per-channel rules never spends a permit.
            if (!_hourlyBudget.TryConsume())
                return false;

            Restart(activity);

            return true;
        }
    }

    /// <remarks>
    /// Only the hourly permit goes back. The quiet period stays spent on purpose: a channel whose
    /// turns keep failing would otherwise retry on every single message and hammer whatever is
    /// already broken.
    /// </remarks>
    public void RefundPermit() => _hourlyBudget.Refund();

    public void NoteSpoke(ulong channelId)
    {
        var activity = ActivityFor(channelId);

        lock (activity)
            Restart(activity);
    }

    private static void Restart(ChannelActivity activity)
    {
        activity.LastConsideredUtc = DateTimeOffset.UtcNow;
        activity.MessagesSinceConsidered = 0;
    }

    // Entries are never removed, which is what makes locking on them safe: GetOrAdd always hands
    // back the same instance for a channel. Do not add eviction here.
    private ChannelActivity ActivityFor(ulong channelId)
        => _channels.GetOrAdd(channelId, _ => new ChannelActivity());

    private sealed class ChannelActivity
    {
        // MinValue, not UtcNow: a channel seen for the first time must become eligible as soon as
        // it is active enough, rather than serving a quiet period nobody started.
        public DateTimeOffset LastConsideredUtc { get; set; } = DateTimeOffset.MinValue;

        public int MessagesSinceConsidered { get; set; }
    }
}
