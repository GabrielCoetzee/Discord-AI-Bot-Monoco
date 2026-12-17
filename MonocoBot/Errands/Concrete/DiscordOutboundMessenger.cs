using Discord;
using Microsoft.Extensions.Options;
using MonocoBot.Configuration;
using MonocoBot.Guilds;
using MonocoBot.Mentions;
using MonocoBot.Time;
using MonocoBot.Turns;

namespace MonocoBot.Errands;

public class DiscordOutboundMessenger : IOutboundMessenger
{
    private readonly IDiscordGateway _gateway;
    private readonly IUserResolver _userResolver;
    private readonly IOutboundRateLimiter _rateLimiter;
    private readonly IScheduledMessageStore _scheduledMessages;
    private const string Ellipsis = "...";

    private readonly IMentionRewriter _mentionRewriter;
    private readonly IBotTimeZone _timeZone;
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
        IMentionRewriter mentionRewriter,
        IBotTimeZone timeZone,
        IOptions<BotOptions> options)
    {
        _gateway = gateway;
        _userResolver = userResolver;
        _rateLimiter = rateLimiter;
        _scheduledMessages = scheduledMessages;
        _mentionRewriter = mentionRewriter;
        _timeZone = timeZone;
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

        await channel.SendMessageAsync(Attribute(message, context.RequesterDisplayName), allowedMentions: UsersOnly, flags: MessageFlags.SuppressEmbeds);

        return $"Delivered privately to {target.Username}, attributed to {context.RequesterDisplayName}."
             + GroupMentionDetector.SuppressionNotice(message);
    }

    public async Task<string> SendChannelMessageAsync(MessageContext context, ulong channelId, string message, ulong? addressUserId = null, CancellationToken cancellationToken = default)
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

        var (body, addressNotice) = await AddressAsync(guildChannel, addressUserId, message, context.RequesterDisplayName);

        await ((IMessageChannel)guildChannel).SendMessageAsync(Attribute(body, context.RequesterDisplayName), allowedMentions: UsersOnly);

        return $"Proclaimed in #{guildChannel.Name}, attributed to {context.RequesterDisplayName}."
             + addressNotice
             + GroupMentionDetector.SuppressionNotice(message);
    }

    public async Task<string> ScheduleAsync(MessageContext context, string? toUser, string message, DateTimeOffset dueAtUtc, ulong? addressUserId = null, CancellationToken cancellationToken = default)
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
            dueAtUtc,
            addressUserId);

        var addressNotice = await DescribeAddressAsync(target, targetId, addressUserId);

        try
        {
            if (await _scheduledMessages.TryAddAsync(scheduled, _options.MaxScheduledMessagesPerUser, cancellationToken))
                return $"Sworn to deliver it at {_timeZone.Local(dueAtUtc):yyyy-MM-dd HH:mm}, attributed to {context.RequesterDisplayName}."
                     + addressNotice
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
        if (scheduled.Target == ScheduledTarget.User)
        {
            var body = Attribute(scheduled.Message, scheduled.RequesterDisplayName);

            // Re-checked at delivery: authorisation was established when the errand was accepted,
            // which may have been up to a year earlier.
            var (user, refusal) = await ResolveAndValidateUserAsync(
                scheduled.RequesterId, scheduled.RequesterDisplayName, scheduled.TargetId);

            if (refusal is not null)
                throw new InvalidOperationException($"No longer permitted to deliver to user {scheduled.TargetId}: {refusal}");

            var dm = await user!.CreateDMChannelAsync();

            await dm.SendMessageAsync(body, allowedMentions: UsersOnly, flags: MessageFlags.SuppressEmbeds);

            return;
        }

        var channel = await _gateway.GetMessageChannelAsync(scheduled.TargetId)
            ?? throw new InvalidOperationException($"Channel {scheduled.TargetId} could not be resolved.");

        // IGuildChannel, not SocketGuildChannel: a channel resolved over REST is a RestTextChannel,
        // which would skip this check entirely and post with stale authorisation.
        if (channel is not IGuildChannel guildChannel)
        {
            await channel.SendMessageAsync(
                Attribute(scheduled.Message, scheduled.RequesterDisplayName),
                allowedMentions: UsersOnly,
                flags: MessageFlags.SuppressEmbeds);

            return;
        }

        var channelRefusal = await ValidateGuildChannelAsync(scheduled.RequesterId, scheduled.RequesterDisplayName, guildChannel);

        if (channelRefusal is not null)
            throw new InvalidOperationException($"Errand discarded: {channelRefusal}");

        // The addressee is re-resolved rather than trusted: they may have left in the meantime,
        // and a mention for someone who is gone notifies no one. Unlike the requester check
        // above this does not discard the errand — the words were still asked for.
        var (addressed, _) = await AddressAsync(guildChannel, scheduled.AddressUserId, scheduled.Message, scheduled.RequesterDisplayName);

        await channel.SendMessageAsync(Attribute(addressed, scheduled.RequesterDisplayName), allowedMentions: UsersOnly);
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

        if (channel is IThreadChannel { Type: ThreadType.PrivateThread })
            return $"#{channel.Name} is a private thread, and I cannot tell who is in it, so I will not speak there for {requesterDisplayName}.";

        if (channel is IThreadChannel { IsLocked: true })
            return $"#{channel.Name} is a locked thread, so I will not speak there for {requesterDisplayName}.";

        if (!MaySpeakIn(channel, requester.GetPermissions(channel)))
            return $"{requesterDisplayName} cannot speak in #{channel.Name} themselves, so I will not speak there for them.";

        var self = await channel.Guild.GetCurrentUserAsync();

        if (self is null || !MaySpeakIn(channel, self.GetPermissions(channel)))
            return $"I have no voice in #{channel.Name}.";

        return null;
    }

    /// <remarks>
    /// A thread takes its permissions from its parent channel, where speaking in a thread is a permission of its own.
    /// Who is in a private thread is not among them, which is why one is refused before this is asked.
    /// </remarks>
    private static bool MaySpeakIn(IGuildChannel channel, ChannelPermissions permissions)
        => permissions.ViewChannel && (channel is IThreadChannel ? permissions.SendMessagesInThreads : permissions.SendMessages);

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

    /// <summary>
    /// Puts the named person's mention at the head of the message, and says what that achieved.
    /// </summary>
    /// <remarks>
    /// Discord drops a mention that reaches nobody without reporting it: the post lands and no
    /// one is notified. Saying so is the whole point — asked to tell a named person something,
    /// the bot posted into the channel, pinged no one, and then reported the errand delivered.
    /// That is the failure <see cref="GroupMentionDetector.SuppressionNotice"/> exists to prevent
    /// in the other direction, and it needs the same treatment here.
    /// <para>
    /// Membership is not enough: a member who cannot view the channel is mentioned, is not
    /// notified, and would otherwise be reported as summoned — the same lie, narrowed from "not
    /// in the server" to "cannot see the room". The permissions are already to hand.
    /// </para>
    /// <para>
    /// The no-one-addressed case is reported too, rather than left silent. A result that merely
    /// says "Proclaimed in #general" reads as success for an errand aimed at a person, which is
    /// exactly how the bot came to claim a greeting had reached someone who never saw it.
    /// </para>
    /// <para>
    /// **Never throws.** This only enriches a message that was already authorised and paid for.
    /// On the send paths a throw would spend the requester's hourly permit with nothing sent; on
    /// the delivery path the errand has already been claimed and deleted, so a throw would
    /// destroy a reminder over a failed lookup. A lookup that fails still sends the mention —
    /// it may well work — and simply declines to promise that it landed.
    /// </para>
    /// <para>
    /// The wording is tense-neutral so the scheduling path can report the same findings about an
    /// errand that has not been delivered yet, rather than reimplementing them and drifting.
    /// </para>
    /// <para>
    /// The guild rewriter runs first and over everything, so a tag the model wrote for anyone else
    /// present — "@Driftr and @DukeMonday, come at once" — notifies them rather than sitting in the
    /// message as dead text. Resolved against the *delivery* channel's guild, never the one the
    /// errand was asked in.
    /// </para>
    /// </remarks>
    private async Task<(string Body, string Notice)> AddressAsync(IGuildChannel channel, ulong? addressUserId, string message, string requesterDisplayName)
    {
        message = _mentionRewriter.RewriteIn(channel.GuildId, message);

        // Zero is not a user: a model asked for an optional integer supplies it for "none", and
        // taking it at face value writes a literal <@0> into the message.
        if (addressUserId is null or 0)
            return (message, " No one was addressed directly, so this reached the room rather than a person.");

        var budget = AttributionBudget(requesterDisplayName);

        IGuildUser? target;

        try
        {
            target = await channel.Guild.GetUserAsync(addressUserId.Value);
        }
        catch
        {
            // Still summoned, with no name to strip: the lookup failed, so the display name is
            // unknown, but the mention may well work. Routed through the stripper regardless, or a
            // message that already summons them is given a second mention on this path alone.
            return (
                SalutationStripper.Address(addressUserId.Value, message, null, budget),
                " I could not confirm they are there, so I cannot promise they were summoned.");
        }

        if (target is null)
            return (message, $" They are not in {channel.Guild.Name}, so no one is summoned by this.");

        if (!target.GetPermissions(channel).ViewChannel)
            return (message, $" {target.DisplayName} cannot see #{channel.Name}, so no one is summoned by this.");

        return (
            SalutationStripper.Address(addressUserId.Value, message, target.DisplayName, budget),
            $" Addressed to {target.DisplayName}, who is summoned by it.");
    }

    /// <summary>
    /// The same findings, for an errand that will be delivered later.
    /// </summary>
    /// <remarks>
    /// Resolved when the errand is accepted rather than only at delivery, so the model learns at
    /// once that it named someone unreachable. Delivery re-resolves regardless, since membership
    /// can change in the hours or months before the hour comes.
    /// <para>
    /// Never throws, for the reason <see cref="AddressAsync"/> does not: it runs after the hourly
    /// permit has been consumed and outside the retry that guards the store, so a failed channel
    /// lookup would cost a slot and schedule nothing.
    /// </para>
    /// </remarks>
    private async Task<string> DescribeAddressAsync(ScheduledTarget target, ulong targetId, ulong? addressUserId)
    {
        if (addressUserId is null or 0)
            return "";

        if (target == ScheduledTarget.User)
            return " A private errand already has its recipient, so naming someone to address changed nothing.";

        IMessageChannel? channel;

        try
        {
            channel = await _gateway.GetMessageChannelAsync(targetId);
        }
        catch
        {
            return " I could not confirm whether they can be summoned there.";
        }

        if (channel is not IGuildChannel guildChannel)
            return " There is no server here to summon anyone from, so no one will be addressed.";

        // An empty message, because only the notice is wanted; nothing can be truncated, so the
        // footer this probe will never append needs no room reserved.
        var (_, notice) = await AddressAsync(guildChannel, addressUserId, "", "");

        return notice;
    }

    /// <summary>
    /// How much of the message is certain to survive the attribution footer.
    /// </summary>
    /// <remarks>
    /// The ellipsis is subtracted because truncation inserts it *inside* that room, so three fewer
    /// characters of the message actually survive. Without it a mention ending in the last three
    /// characters read as reaching Discord and was then cut away, with the tool reporting a summons.
    /// </remarks>
    private static int AttributionBudget(string requesterDisplayName)
    {
        var available = Constants.DiscordMaxMessageLength - Footer(requesterDisplayName).Length;

        return Math.Max(0, available - Ellipsis.Length);
    }

    private static string Footer(string requesterDisplayName)
        => $"\n-# Borne at the behest of {requesterDisplayName}.";

    private static string Attribute(string message, string requesterDisplayName)
    {
        var footer = Footer(requesterDisplayName);
        var available = AttributionBudget(requesterDisplayName);

        if (available <= 0)
            return footer[..Math.Min(footer.Length, Constants.DiscordMaxMessageLength)];

        if (message.Length > available)
            message = TruncateWithoutSplittingSurrogates(message, available);

        return message + footer;
    }

    private static string TruncateWithoutSplittingSurrogates(string value, int available)
    {
        var ellipsis = available > Ellipsis.Length ? Ellipsis : "";
        var length = available - ellipsis.Length;

        if (char.IsHighSurrogate(value[length - 1]))
            length--;

        return value[..length] + ellipsis;
    }
}
