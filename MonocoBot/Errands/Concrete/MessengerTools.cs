using System.ComponentModel;
using MonocoBot.Time;
using MonocoBot.Turns;

namespace MonocoBot.Errands;

public class MessengerTools
{
    private static readonly TimeSpan MinimumDelay = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MaximumDelay = TimeSpan.FromDays(365);

    private readonly IOutboundMessenger _messenger;
    private readonly IMessageContextAccessor _contextAccessor;
    private readonly IBotTimeZone _timeZone;

    public MessengerTools(IOutboundMessenger messenger, IMessageContextAccessor contextAccessor, IBotTimeZone timeZone)
    {
        _messenger = messenger;
        _contextAccessor = contextAccessor;
        _timeZone = timeZone;
    }

    [Description("Sends a private message to a companion on behalf of the person speaking to you. " +
        "A footer naming the sender is appended automatically, so do not append their name to the message yourself, " +
        "and do not sign it with your own name either — you are already shown as its author. " +
        "From a private conversation, a message for anyone but the person speaking to you is held, and goes only if their next message is `send`. " +
        "Use FindUser first if you do not have their user ID.")]
    public async Task<string> SendDirectMessage(
        [Description("The Discord user ID of the recipient")] ulong userId,
        [Description("The message to deliver, written in your own voice")] string message)
        => await _messenger.SendDirectMessageAsync(_contextAccessor.Require(), userId, message);

    [Description("Posts a message into a server channel on behalf of the person speaking to you. " +
        "A footer naming the sender is appended automatically, so do not append their name to the message yourself, " +
        "and do not sign it with your own name either — you are already shown as its author. " +
        "It is refused if they could not speak in that channel themselves. " +
        "From a private conversation it is held, and goes only if the next message of the person speaking to you is `send`. " +
        "Use FindChannel first if you do not have the channel ID.")]
    public async Task<string> SendChannelMessage(
        [Description("The Discord channel ID to post in")] ulong channelId,
        [Description("The message to post, written in your own voice")] string message,
        [Description("The Discord user ID of the person this message is aimed at, so that they are actually notified. " +
            "Their mention is placed at the head of the message automatically, so do not write their name or mention into the message text. " +
            "Supply it whenever the errand names someone; use FindUser to look them up. " +
            "Leave it empty only when the message is genuinely for the room at large.")] ulong? addressUserId = null)
        => await _messenger.SendChannelMessageAsync(_contextAccessor.Require(), channelId, message, addressUserId);

    [Description("Schedules a message for later delivery — a reminder, a nudge, a summons at an appointed hour. " +
        "Delivers into the current channel unless a recipient is named. " +
        "A footer naming the sender is appended automatically, so do not append their name to the message yourself, " +
        "and do not sign it with your own name either — you are already shown as its author. " +
        "From a private conversation, a message for anyone but the person speaking to you is held, and goes only if their next message is `send`.")]
    public async Task<string> ScheduleMessage(
        [Description("When to deliver it, as an ISO-8601 timestamp such as 2026-12-12T18:30:00. " +
            "Write the hour as the person said it; it is read in the zone named in your context, so add no offset of your own. " +
            "Append an offset such as +05:30 only when they named a time in some other zone.")] string when,
        [Description("The message to deliver, written in your own voice")] string message,
        [Description("Optional display name of a companion to deliver it to privately; leave empty to deliver it in this channel")] string? toUser = null,
        [Description("The Discord user ID of the person this message is aimed at, so that they are actually notified when it arrives in a channel. " +
            "Their mention is placed at the head of the message automatically, so do not write their name or mention into the message text. " +
            "Supply it whenever the errand names someone; use FindUser to look them up.")] ulong? addressUserId = null)
    {
        // Read in the bot's own zone rather than assumed to be UTC. Assuming UTC is what made
        // "remind me at 22:00" arrive at midnight for anyone not sitting on the meridian.
        if (_timeZone.Read(when) is not { } dueAt)
            return $"Could not read '{when}' as a time. Use an ISO-8601 timestamp such as 2026-12-12T18:30:00.";

        var delay = dueAt - DateTimeOffset.UtcNow;

        if (delay < MinimumDelay)
            return "That hour has already passed. Name a time in the future.";

        if (delay > MaximumDelay)
            return "That lies more than a year away. Even a Gestral has limits.";

        try
        {
            return await _messenger.ScheduleAsync(_contextAccessor.Require(), toUser, message, dueAt, addressUserId);
        }
        catch (InvalidOperationException ex)
        {
            return $"Could not schedule that: {ex.Message}";
        }
    }
}
