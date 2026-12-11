using MonocoBot.Models;

namespace MonocoBot.Services;

public interface IOutboundMessenger
{
    Task<string> SendDirectMessageAsync(MessageContext context, ulong targetUserId, string message, CancellationToken cancellationToken = default);

    Task<string> SendChannelMessageAsync(MessageContext context, ulong channelId, string message, CancellationToken cancellationToken = default);

    Task<string> ScheduleAsync(MessageContext context, string? toUser, string message, DateTimeOffset dueAtUtc, CancellationToken cancellationToken = default);

    Task DeliverAsync(ScheduledMessage scheduled, CancellationToken cancellationToken = default);
}
