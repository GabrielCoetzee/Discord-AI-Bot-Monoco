using Discord;
using Microsoft.Extensions.Options;
using MonocoBot.Configuration;
using MonocoBot.Models;

namespace MonocoBot.Services;

public class DiscordOutboundMessenger : IOutboundMessenger
{
    private readonly IDiscordGateway _gateway;
    private readonly IUserResolver _userResolver;
    private readonly IOutboundRateLimiter _rateLimiter;
    private readonly IScheduledMessageStore _scheduledMessages;
    private readonly BotOptions _options;

    /// <summary>
    /// User pings only: @everyone, @here and role pings are suppressed on everything this service
    /// sends.
    /// </summary>
    /// <remarks>
    /// Those pings key off the bot's own MentionEveryone permission rather than the requester's,
    /// so without this a requester who may post in a channel but may not ping everyone could have
    /// the bot do it for them. That is the escalation the permission guardrail exists to refuse.
    /// </remarks>
    private static readonly AllowedMentions UsersOnly = new(AllowedMentionTypes.Users);

    public DiscordOutboundMessenger(
        IDiscordGateway gateway,
        IUserResolver userResolver,
        IOutboundRateLimiter rateLimiter,
        IScheduledMessageStore scheduledMessages,
        IOptions<BotOptions> options)
    {
        _gateway = gateway;
        _userResolver = userResolver;
        _rateLimiter = rateLimiter;
        _scheduledMessages = scheduledMessages;
        _options = options.Value;
    }

    public async Task<string> SendDirectMessageAsync(MessageContext context, ulong targetUserId, string message, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(message))
            return "Refused: there was no message to carry.";

        var (target, refusal) = await ResolveAndValidateUserAsync(context.RequesterId, context.RequesterDisplayName, targetUserId);

        if (refusal is not null)
            return refusal;

        if (!_rateLimiter.TryConsume(context.RequesterId, out var retryAfterMinutes))
            return RateLimitRefusal(context.RequesterDisplayName, retryAfterMinutes);

        var channel = await target!.CreateDMChannelAsync();

        await channel.SendMessageAsync(Attribute(message, context.RequesterDisplayName), allowedMentions: UsersOnly);

        return $"Delivered privately to {target.Username}, attributed to {context.RequesterDisplayName}."
             + GroupMentionDetector.SuppressionNotice(message);
    }

    public async Task<string> SendChannelMessageAsync(MessageContext context, ulong channelId, string message, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(message))
            return "Refused: there was no message to carry.";

        var channel = await _gateway.GetMessageChannelAsync(channelId);

        // Only server channels may be named by the model. A DM channel id would otherwise let it
        // post into a private conversation it was never part of.
        if (channel is not IGuildChannel guildChannel)
            return "Refused: I cannot find that channel, or it is not a server channel.";

        var refusal = await ValidateGuildChannelAsync(context.RequesterId, context.RequesterDisplayName, guildChannel);

        if (refusal is not null)
            return refusal;

        if (!_rateLimiter.TryConsume(context.RequesterId, out var retryAfterMinutes))
            return RateLimitRefusal(context.RequesterDisplayName, retryAfterMinutes);

        await ((IMessageChannel)guildChannel).SendMessageAsync(Attribute(message, context.RequesterDisplayName), allowedMentions: UsersOnly);

        return $"Proclaimed in #{guildChannel.Name}, attributed to {context.RequesterDisplayName}."
             + GroupMentionDetector.SuppressionNotice(message);
    }

    public async Task<string> ScheduleAsync(MessageContext context, string? toUser, string message, DateTimeOffset dueAtUtc, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(message))
            return "Refused: there was no message to schedule.";

        var (target, targetId, refusal) = await ResolveScheduleTargetAsync(context, toUser);

        if (refusal is not null)
            return refusal;

        // Consumed at accept time so the cap limits how fast errands can be created: the pending
        // cap alone is no limit, because each delivery frees a slot to refill.
        if (!_rateLimiter.TryConsume(context.RequesterId, out var retryAfterMinutes))
            return RateLimitRefusal(context.RequesterDisplayName, retryAfterMinutes);

        var scheduled = new ScheduledMessage(
            Guid.NewGuid().ToString("n"),
            context.RequesterId,
            context.RequesterDisplayName,
            target,
            targetId,
            message.Trim(),
            dueAtUtc);

        try
        {
            if (await _scheduledMessages.TryAddAsync(scheduled, _options.MaxScheduledMessagesPerUser, cancellationToken))
                return $"Sworn to deliver it at {dueAtUtc:yyyy-MM-dd HH:mm} UTC, attributed to {context.RequesterDisplayName}."
                     + GroupMentionDetector.SuppressionNotice(message);
        }
        catch
        {
            // Nothing was scheduled, so the slot must go back before the failure propagates.
            _rateLimiter.Refund(context.RequesterId);

            throw;
        }

        _rateLimiter.Refund(context.RequesterId);

        return $"Refused: {context.RequesterDisplayName} already has {_options.MaxScheduledMessagesPerUser} errands awaiting their hour. Let some of them pass first.";
    }

    public async Task DeliverAsync(ScheduledMessage scheduled, CancellationToken cancellationToken = default)
    {
        var body = Attribute(scheduled.Message, scheduled.RequesterDisplayName);

        if (scheduled.Target == ScheduledTarget.User)
        {
            // Re-checked at delivery: authorisation was established when the errand was accepted,
            // which may have been up to a year earlier.
            var (user, refusal) = await ResolveAndValidateUserAsync(
                scheduled.RequesterId, scheduled.RequesterDisplayName, scheduled.TargetId);

            if (refusal is not null)
                throw new InvalidOperationException($"No longer permitted to deliver to user {scheduled.TargetId}: {refusal}");

            var dm = await user!.CreateDMChannelAsync();

            await dm.SendMessageAsync(body, allowedMentions: UsersOnly);

            return;
        }

        var channel = await _gateway.GetMessageChannelAsync(scheduled.TargetId)
            ?? throw new InvalidOperationException($"Channel {scheduled.TargetId} could not be resolved.");

        // IGuildChannel, not SocketGuildChannel: a channel resolved over REST is a RestTextChannel,
        // which would skip this check entirely and post with stale authorisation.
        if (channel is IGuildChannel guildChannel)
        {
            var refusal = await ValidateGuildChannelAsync(scheduled.RequesterId, scheduled.RequesterDisplayName, guildChannel);

            if (refusal is not null)
                throw new InvalidOperationException($"Errand discarded: {refusal}");
        }

        await channel.SendMessageAsync(body, allowedMentions: UsersOnly);
    }

    private async Task<(IUser? Target, string? Refusal)> ResolveAndValidateUserAsync(
        ulong requesterId, string requesterDisplayName, ulong targetUserId)
    {
        var selfId = _gateway.CurrentUserId;

        if (selfId is null)
            return (null, "Refused: I am not yet connected, so I cannot carry anything.");

        if (targetUserId == selfId.Value)
            return (null, "Refused: I will not send messages to myself.");

        if (!_userResolver.SharesGuildWith(requesterId, targetUserId))
            return (null, $"Refused: {requesterDisplayName} and that user share no server, so I will not approach them.");

        var target = await _gateway.GetUserAsync(targetUserId);

        if (target is null)
            return (null, "Refused: I cannot find that user.");

        if (target.IsBot)
            return (null, "Refused: that is a machine, not a companion.");

        return (target, null);
    }

    private static async Task<string?> ValidateGuildChannelAsync(ulong requesterId, string requesterDisplayName, IGuildChannel channel)
    {
        var requester = await channel.Guild.GetUserAsync(requesterId);

        if (requester is null)
            return $"{requesterDisplayName} is not a member of {channel.Guild.Name}.";

        var requesterPermissions = requester.GetPermissions(channel);

        if (!requesterPermissions.ViewChannel || !requesterPermissions.SendMessages)
            return $"{requesterDisplayName} cannot speak in #{channel.Name} themselves, so I will not speak there for them.";

        var self = await channel.Guild.GetCurrentUserAsync();

        if (self is null || !self.GetPermissions(channel).SendMessages)
            return $"I have no voice in #{channel.Name}.";

        return null;
    }

    private async Task<(ScheduledTarget Target, ulong TargetId, string? Refusal)> ResolveScheduleTargetAsync(MessageContext context, string? toUser)
    {
        if (string.IsNullOrWhiteSpace(toUser))
            return (ScheduledTarget.Channel, context.ChannelId, null);

        var candidates = _userResolver.FindCandidates(context.RequesterId, toUser);

        if (candidates.Count == 0)
            return (ScheduledTarget.User, 0, $"Refused: no companion sharing a server with {context.RequesterDisplayName} answers to '{toUser}'.");

        // This is the only path that turns a model-supplied name into a recipient, so an ambiguous
        // name must be refused rather than silently resolved to whoever sorted first.
        if (candidates.Count > 1)
        {
            var names = string.Join(", ", candidates.Select(c => c.DisplayName));

            return (ScheduledTarget.User, 0, $"Refused: '{toUser}' could mean any of {names}. Name one of them precisely.");
        }

        var targetId = candidates[0].Id;
        var (_, refusal) = await ResolveAndValidateUserAsync(context.RequesterId, context.RequesterDisplayName, targetId);

        return (ScheduledTarget.User, targetId, refusal);
    }

    private static string RateLimitRefusal(string requesterDisplayName, int retryAfterMinutes)
        => $"Refused: {requesterDisplayName} has sent too many errands this hour. Try again in {retryAfterMinutes} minute(s).";

    private static string Attribute(string message, string requesterDisplayName)
    {
        var footer = $"\n-# Borne at the behest of {requesterDisplayName}.";
        var available = Constants.DiscordMaxMessageLength - footer.Length;

        if (available <= 0)
            return footer[..Constants.DiscordMaxMessageLength];

        if (message.Length > available)
            message = TruncateWithoutSplittingSurrogates(message, available);

        return message + footer;
    }

    private static string TruncateWithoutSplittingSurrogates(string value, int available)
    {
        var ellipsis = available > 3 ? "..." : "";
        var length = available - ellipsis.Length;

        if (char.IsHighSurrogate(value[length - 1]))
            length--;

        return value[..length] + ellipsis;
    }
}
