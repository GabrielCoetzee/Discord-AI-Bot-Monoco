using System.ComponentModel;
using System.Globalization;
using MonocoBot.Services;

namespace MonocoBot.Tools;

public class MessengerTools
{
    private static readonly TimeSpan MinimumDelay = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MaximumDelay = TimeSpan.FromDays(365);

    private readonly IOutboundMessenger _messenger;
    private readonly IMessageContextAccessor _contextAccessor;

    public MessengerTools(IOutboundMessenger messenger, IMessageContextAccessor contextAccessor)
    {
        _messenger = messenger;
        _contextAccessor = contextAccessor;
    }

    [Description("Sends a private message to a companion on behalf of the person speaking to you. " +
        "A footer naming the sender is appended automatically, so do not append their name to the message yourself, " +
        "and do not sign it with your own name either — you are already shown as its author. " +
        "Use FindUser first if you do not have their user ID.")]
    public async Task<string> SendDirectMessage(
        [Description("The Discord user ID of the recipient")] ulong userId,
        [Description("The message to deliver, written in your own voice")] string message)
        => await _messenger.SendDirectMessageAsync(_contextAccessor.Require(), userId, message);

    [Description("Posts a message into a server channel on behalf of the person speaking to you. " +
        "A footer naming the sender is appended automatically, so do not append their name to the message yourself, " +
        "and do not sign it with your own name either — you are already shown as its author. " +
        "It is refused if they could not speak in that channel themselves. " +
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
        "and do not sign it with your own name either — you are already shown as its author.")]
    public async Task<string> ScheduleMessage(
        [Description("When to deliver it, as an ISO-8601 UTC timestamp such as 2026-12-12T18:30:00Z. Compute this from the current time given in your context.")] string whenUtc,
        [Description("The message to deliver, written in your own voice")] string message,
        [Description("Optional display name of a companion to deliver it to privately; leave empty to deliver it in this channel")] string? toUser = null,
        [Description("The Discord user ID of the person this message is aimed at, so that they are actually notified when it arrives in a channel. " +
            "Their mention is placed at the head of the message automatically, so do not write their name or mention into the message text. " +
            "Supply it whenever the errand names someone; use FindUser to look them up.")] ulong? addressUserId = null)
    {
        // Parsed as invariant and assumed UTC: the default parse honours the host culture and
        // timezone, so a timestamp without a trailing Z would shift by the server's offset and
        // an ambiguous date like 03/04 would swap day and month between machines.
        var parsed = DateTimeOffset.TryParse(
            whenUtc,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var dueAt);

        if (!parsed)
            return $"Could not read '{whenUtc}' as a time. Use an ISO-8601 UTC timestamp such as 2026-12-12T18:30:00Z.";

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
