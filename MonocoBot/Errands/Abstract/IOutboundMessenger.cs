using MonocoBot.Replies;

namespace MonocoBot.Errands;

public interface IOutboundMessenger
{
    Task<string> SendDirectMessageAsync(MessageContext context, ulong targetUserId, string message, CancellationToken cancellationToken = default);

    Task<string> SendChannelMessageAsync(MessageContext context, ulong channelId, string message, ulong? addressUserId = null, CancellationToken cancellationToken = default);

    Task<string> ScheduleAsync(MessageContext context, string? toUser, string message, DateTimeOffset dueAtUtc, ulong? addressUserId = null, CancellationToken cancellationToken = default);

    Task DeliverAsync(ScheduledMessage scheduled, CancellationToken cancellationToken = default);
}
