using System.Globalization;
using System.Text;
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
    private readonly IGuildDirectory _guilds;
    private readonly IOutboundRateLimiter _rateLimiter;
    private readonly IScheduledMessageStore _scheduledMessages;
    private const string Ellipsis = "...";
    private const string FooterOpening = "\n-# Borne at the behest of ";

    private readonly IMentionRewriter _mentionRewriter;
    private readonly IBotTimeZone _timeZone;
    private readonly IPendingConfirmations _confirmations;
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
        IGuildDirectory guilds,
        IOutboundRateLimiter rateLimiter,
        IScheduledMessageStore scheduledMessages,
        IMentionRewriter mentionRewriter,
        IBotTimeZone timeZone,
        IPendingConfirmations confirmations,
        IOptions<BotOptions> options)
    {
        _gateway = gateway;
        _userResolver = userResolver;
        _guilds = guilds;
        _rateLimiter = rateLimiter;
        _scheduledMessages = scheduledMessages;
        _mentionRewriter = mentionRewriter;
        _timeZone = timeZone;
        _confirmations = confirmations;
        _options = options.Value;
    }

    public async Task<string> SendDirectMessageAsync(MessageContext context, ulong targetUserId, string message, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(message))
            return "Refused: there was no message to carry.";

        if (!context.IsDirectMessage || targetUserId == context.RequesterId)
            return (await SendDirectMessageNowAsync(context, targetUserId, message)).ForModel;

        message = Composed(message);

        var (target, refusal) = await ResolveAndValidateUserAsync(context.RequesterId, context.RequesterDisplayName, targetUserId);

        if (refusal is not null)
            return refusal;

        return await HoldAsync(
            context,
            new Passage("privately to ", target!.Username, WrittenIn(target.Username), MessageWrittenIn(message)),
            Attributed(message, context.RequesterDisplayName),
            GroupMentionDetector.SuppressionNotice(message),
            async () => (await SendDirectMessageNowAsync(context, targetUserId, message)).ForRequester);
    }

    public async Task<string> SendChannelMessageAsync(MessageContext context, ulong channelId, string message, ulong? addressUserId = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(message))
            return "Refused: there was no message to carry.";

        if (!context.IsDirectMessage)
            return (await SendChannelMessageNowAsync(context, channelId, message, addressUserId)).ForModel;

        message = Composed(message);

        var (channel, refusal) = await ResolveGuildChannelAsync(context, channelId);

        if (refusal is not null)
            return refusal;

        var (body, addressNotice, addressee) = await AddressAsync(channel!, addressUserId, message, context.RequesterDisplayName);
        var shown = Attributed(body, context.RequesterDisplayName);

        return await HoldAsync(
            context,
            Place(context.RequesterId, channel!, addressee, message),
            shown,
            addressNotice + GroupMentionDetector.SuppressionNotice(message),
            async () => (await SendChannelMessageNowAsync(context, channelId, message, addressUserId, shown.Text)).ForRequester);
    }

    public async Task<string> ScheduleAsync(MessageContext context, string? toUser, string message, DateTimeOffset dueAtUtc, ulong? addressUserId = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(message))
            return "Refused: there was no message to schedule.";

        if (string.IsNullOrWhiteSpace(toUser))
            return (await ScheduleNowAsync(context, ScheduledTarget.Channel, context.ChannelId, message, dueAtUtc, addressUserId, cancellationToken)).ForModel;

        var (recipient, refusal) = await ResolveRecipientAsync(context, toUser);

        if (refusal is not null)
            return refusal;

        if (!context.IsDirectMessage || recipient!.Id == context.RequesterId)
            return (await ScheduleNowAsync(context, ScheduledTarget.User, recipient!.Id, message, dueAtUtc, addressUserId, cancellationToken)).ForModel;

        message = Composed(message);

        return await HoldAsync(
            context,
            new Passage("privately to ", recipient.Username, WrittenIn(recipient.Username), $", at {_timeZone.Local(dueAtUtc):yyyy-MM-dd HH:mm}", MessageWrittenIn(message)),
            Attributed(message.Trim(), context.RequesterDisplayName),
            await DescribeAddressAsync(ScheduledTarget.User, recipient.Id, addressUserId) + GroupMentionDetector.SuppressionNotice(message),
            () => ScheduleOnceConfirmedAsync(context, recipient.Id, message, dueAtUtc, addressUserId));
    }

    private async Task<ErrandReport> SendDirectMessageNowAsync(MessageContext context, ulong targetUserId, string message)
    {
        var (target, refusal) = await ResolveAndValidateUserAsync(context.RequesterId, context.RequesterDisplayName, targetUserId);

        if (refusal is not null)
            return ErrandReport.Refused(refusal);

        if (!_rateLimiter.TryConsume(context.RequesterId, out var retryAfterMinutes))
            return ErrandReport.Refused(RateLimitRefusal(context.RequesterDisplayName, retryAfterMinutes));

        var channel = await target!.CreateDMChannelAsync();
        var sent = await channel.SendMessageAsync(
            Attributed(message, context.RequesterDisplayName).Text,
            allowedMentions: UsersOnly,
            flags: MessageFlags.SuppressEmbeds);

        _confirmations.NoteInterjection(channel.Id, sent.Id);

        return new ErrandReport(
            $"Delivered privately to {target.Username}, attributed to {context.RequesterDisplayName}." + GroupMentionDetector.SuppressionNotice(message),
            $"\u2705 Sent privately to {target.Username}." + PingsNote(message));
    }

    /// <param name="asShown">
    /// The text the requester was shown, for a post they released. Built again now it can differ, since a name in it
    /// may have come to mean someone else or no one, and the cut that makes room for the footer would then fall
    /// elsewhere and let out words the preview never showed. So it goes only as it was shown.
    /// </param>
    private async Task<ErrandReport> SendChannelMessageNowAsync(
        MessageContext context, ulong channelId, string message, ulong? addressUserId, string? asShown = null)
    {
        var (channel, refusal) = await ResolveGuildChannelAsync(context, channelId);

        if (refusal is not null)
            return ErrandReport.Refused(refusal);

        if (!_rateLimiter.TryConsume(context.RequesterId, out var retryAfterMinutes))
            return ErrandReport.Refused(RateLimitRefusal(context.RequesterDisplayName, retryAfterMinutes));

        var (body, addressNotice, addressee) = await AddressAsync(channel!, addressUserId, message, context.RequesterDisplayName);
        var text = Attributed(body, context.RequesterDisplayName).Text;

        if (asShown is not null && text != asShown)
        {
            _rateLimiter.Refund(context.RequesterId);

            return ErrandReport.Refused(
                "Refused: what it would post is no longer what was shown, because a name in it now resolves differently. "
                + "Ask for it again to see it as it would go now.");
        }

        await ((IMessageChannel)channel!).SendMessageAsync(text, allowedMentions: UsersOnly);

        return new ErrandReport(
            $"Proclaimed in #{channel.Name}, attributed to {context.RequesterDisplayName}." + addressNotice + GroupMentionDetector.SuppressionNotice(message),
            $"\u2705 Posted in #{channel.Name} in {channel.Guild.Name}" + (addressee is null ? "." : $", summoning {addressee}.") + PingsNote(message));
    }

    private async Task<string> ScheduleOnceConfirmedAsync(MessageContext context, ulong recipientId, string message, DateTimeOffset dueAtUtc, ulong? addressUserId)
    {
        var (_, refusal) = await ResolveAndValidateUserAsync(context.RequesterId, context.RequesterDisplayName, recipientId);

        var report = refusal is null
            ? await ScheduleNowAsync(context, ScheduledTarget.User, recipientId, message, dueAtUtc, addressUserId, CancellationToken.None)
            : ErrandReport.Refused(refusal);

        return report.ForRequester;
    }

    private async Task<ErrandReport> ScheduleNowAsync(
        MessageContext context,
        ScheduledTarget target,
        ulong targetId,
        string message,
        DateTimeOffset dueAtUtc,
        ulong? addressUserId,
        CancellationToken cancellationToken)
    {
        // Consumed at accept time so the cap limits how fast errands can be created: the pending
        // cap alone is no limit, because each delivery frees a slot to refill.
        if (!_rateLimiter.TryConsume(context.RequesterId, out var retryAfterMinutes))
            return ErrandReport.Refused(RateLimitRefusal(context.RequesterDisplayName, retryAfterMinutes));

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
                return new ErrandReport(
                    $"Sworn to deliver it at {_timeZone.Local(dueAtUtc):yyyy-MM-dd HH:mm}, attributed to {context.RequesterDisplayName}."
                        + addressNotice
                        + GroupMentionDetector.SuppressionNotice(message),
                    $"\u2705 Sworn: it goes at {_timeZone.Local(dueAtUtc):yyyy-MM-dd HH:mm}." + PingsNote(message));
        }
        catch
        {
            // Nothing was scheduled, so the slot must go back before the failure propagates.
            _rateLimiter.Refund(context.RequesterId);

            throw;
        }

        _rateLimiter.Refund(context.RequesterId);

        return ErrandReport.Refused(
            $"Refused: {context.RequesterDisplayName} already has {_options.MaxScheduledMessagesPerUser} errands awaiting their hour. Let some of them pass first.");
    }

    public async Task DeliverAsync(ScheduledMessage scheduled, CancellationToken cancellationToken = default)
    {
        if (scheduled.Target == ScheduledTarget.User)
        {
            var body = Attributed(scheduled.Message, scheduled.RequesterDisplayName).Text;

            // Re-checked at delivery: authorisation was established when the errand was accepted,
            // which may have been up to a year earlier.
            var (user, refusal) = await ResolveAndValidateUserAsync(
                scheduled.RequesterId, scheduled.RequesterDisplayName, scheduled.TargetId);

            if (refusal is not null)
                throw new InvalidOperationException($"No longer permitted to deliver to user {scheduled.TargetId}: {refusal}");

            var dm = await user!.CreateDMChannelAsync();
            var sent = await dm.SendMessageAsync(body, allowedMentions: UsersOnly, flags: MessageFlags.SuppressEmbeds);

            _confirmations.NoteInterjection(dm.Id, sent.Id);

            return;
        }

        var channel = await _gateway.GetMessageChannelAsync(scheduled.TargetId)
            ?? throw new InvalidOperationException($"Channel {scheduled.TargetId} could not be resolved.");

        // IGuildChannel, not SocketGuildChannel: a channel resolved over REST is a RestTextChannel,
        // which would skip this check entirely and post with stale authorisation.
        if (channel is not IGuildChannel guildChannel)
        {
            var sent = await channel.SendMessageAsync(
                Attributed(scheduled.Message, scheduled.RequesterDisplayName).Text,
                allowedMentions: UsersOnly,
                flags: MessageFlags.SuppressEmbeds);

            _confirmations.NoteInterjection(channel.Id, sent.Id);

            return;
        }

        var channelRefusal = await ValidateGuildChannelAsync(scheduled.RequesterId, scheduled.RequesterDisplayName, guildChannel);

        if (channelRefusal is not null)
            throw new InvalidOperationException($"Errand discarded: {channelRefusal}");

        // The addressee is re-resolved rather than trusted: they may have left in the meantime,
        // and a mention for someone who is gone notifies no one. Unlike the requester check
        // above this does not discard the errand — the words were still asked for.
        var (addressed, _, _) = await AddressAsync(guildChannel, scheduled.AddressUserId, scheduled.Message, scheduled.RequesterDisplayName);

        await channel.SendMessageAsync(Attributed(addressed, scheduled.RequesterDisplayName).Text, allowedMentions: UsersOnly);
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

    private async Task<(IUser? Recipient, string? Refusal)> ResolveRecipientAsync(MessageContext context, string toUser)
    {
        var candidates = _userResolver.FindCandidates(context.RequesterId, toUser);

        if (candidates.Count == 0)
            return (null, $"Refused: no companion sharing a server with {context.RequesterDisplayName} answers to '{toUser}'.");

        // This is the only path that turns a model-supplied name into a recipient, so an ambiguous
        // name must be refused rather than silently resolved to whoever sorted first.
        if (candidates.Count > 1)
        {
            var names = string.Join(", ", candidates.Select(c => c.DisplayName));

            return (null, $"Refused: '{toUser}' could mean any of {names}. Name one of them precisely.");
        }

        return await ResolveAndValidateUserAsync(context.RequesterId, context.RequesterDisplayName, candidates[0].Id);
    }

    private async Task<(IGuildChannel? Channel, string? Refusal)> ResolveGuildChannelAsync(MessageContext context, ulong channelId)
    {
        var channel = await _gateway.GetMessageChannelAsync(channelId);

        // Only server channels may be named by the model. A DM channel id would otherwise let it
        // post into a private conversation it was never part of.
        if (channel is not IGuildChannel guildChannel)
            return (null, "Refused: I cannot find that channel, or it is not a server channel.");

        return (guildChannel, await ValidateGuildChannelAsync(context.RequesterId, context.RequesterDisplayName, guildChannel));
    }

    /// <summary>
    /// Holds an errand asked for in a DM for anyone but the requester. Once the reply has gone they are shown where
    /// it would go and what it says (<see cref="HeldErrands"/>), and their next message decides it:
    /// <see cref="HeldErrands.ReleaseWord"/> runs the whole send again, checks and all, and sends what they were shown
    /// or nothing, and anything else drops it.
    /// </summary>
    /// <remarks>
    /// In a DM the model has the requester's private facts in front of it, and whatever it read on the way, a
    /// web page, can steer what it writes. Holding the errand puts the requester's own eyes
    /// between those facts and everyone else. The preview is sent by this code rather than written by the model,
    /// so it cannot be made to show one thing and send another.
    /// </remarks>
    private async Task<string> HoldAsync(MessageContext context, Passage destination, Passage content, string notices, Func<Task<string>> release)
    {
        var conversation = await _gateway.GetMessageChannelAsync(context.ChannelId);

        if (conversation is null)
            return "Refused: I could not show the requester what would be sent, so nothing was sent or held.";

        var held = context.FollowUps.Get(() => new HeldErrands(conversation, _confirmations, context));

        if (!held.TryAdd(new HeldErrand(destination, content, release), out var refusal))
            return refusal;

        return $"Held, not sent: {context.RequesterDisplayName} is shown it after your reply, and it goes {destination} only if the next "
             + $"message they write once it has all arrived is `{HeldErrands.ReleaseWord}`, within {_confirmations.Window.TotalMinutes:0} minutes. "
             + "Anything else they say drops it."
             + notices;
    }

    /// <summary>
    /// Where a channel post would go, as the requester is shown it before releasing it.
    /// </summary>
    /// <remarks>
    /// The model picks the channel by id, and a name alone could mean another: one shared with a channel elsewhere,
    /// one written wholly in letters of another alphabet that look like the ones it imitates, or a thread's, which
    /// can repeat a channel's. So the channel's id is always shown, a thread is called one, and a name not written in
    /// Latin says which alphabet it is, as does the name of whoever it is addressed to. A server that shares its name
    /// with another the requester shares with the bot is shown with its id.
    /// </remarks>
    private Passage Place(ulong requesterId, IGuildChannel channel, string? addressee, string message)
    {
        var serverNameShared = _guilds.GuildsSharedWith(requesterId)
            .Any(other => other.Id != channel.GuildId && other.Name == channel.Guild.Name);

        return new Passage(
            channel is IThreadChannel ? "to the thread #" : "to #", channel.Name, WrittenIn(channel.Name), $" (channel {channel.Id})",
            " in ", channel.Guild.Name, WrittenIn(channel.Guild.Name), serverNameShared ? $" (server {channel.GuildId})" : "",
            addressee is null ? "" : ", addressed to ", addressee ?? "", WrittenIn(addressee ?? ""),
            MessageWrittenIn(message));
    }

    private static string WrittenIn(string name)
        => Verbatim.AlphabetOf(name) is { } alphabet && alphabet != Verbatim.LatinAlphabet ? $" (written in {alphabet})" : "";

    /// <summary>
    /// The alphabet a held message is written in, when it is not Latin. Letters of the alphabet a text is mostly
    /// written in are shown as themselves, so a message written wholly in Cyrillic or Greek letters that look like
    /// Latin ones would otherwise read as the Latin text it imitates.
    /// </summary>
    private static string MessageWrittenIn(string message)
        => Verbatim.AlphabetOf(message) is { } alphabet && alphabet != Verbatim.LatinAlphabet
            ? $" (the message is written in {alphabet})"
            : "";

    /// <summary>
    /// The suppression notice for the requester, who released the message themselves and is owed what happened
    /// rather than what to say about it.
    /// </summary>
    private static string PingsNote(string message)
        => GroupMentionDetector.ContainsGroupMention(message)
            ? " Its @everyone, @here or role pings notify nobody: they go as plain text."
            : "";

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
    private async Task<(string Body, string Notice, string? Addressee)> AddressAsync(IGuildChannel channel, ulong? addressUserId, string message, string requesterDisplayName)
    {
        message = _mentionRewriter.RewriteIn(channel.GuildId, message);

        // Zero is not a user: a model asked for an optional integer supplies it for "none", and
        // taking it at face value writes a literal <@0> into the message.
        if (addressUserId is null or 0)
            return (message, " No one is addressed directly, so it speaks to the room rather than to a person.", null);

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
                " I could not confirm they are there, so I cannot promise it summons them.",
                null);
        }

        if (target is null)
            return (message, $" They are not in {channel.Guild.Name}, so no one is summoned by this.", null);

        if (!target.GetPermissions(channel).ViewChannel)
            return (message, $" {target.DisplayName} cannot see #{channel.Name}, so no one is summoned by this.", null);

        return (
            SalutationStripper.Address(addressUserId.Value, message, target.DisplayName, budget),
            $" Addressed to {target.DisplayName}, who is summoned by it.",
            target.DisplayName);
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
            return " A private errand already has its recipient, so naming someone to address changes nothing.";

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
        var (_, notice, _) = await AddressAsync(guildChannel, addressUserId, "", "");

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

    private const char EmojiPresentation = '\uFE0F';

    private static string Footer(string requesterDisplayName) => $"{FooterOpening}{requesterDisplayName}.";

    /// <summary>
    /// The message as it goes out: cut to leave room for the footer naming the requester, which follows it. Kept in
    /// parts, so the preview reads the requester's name by its own alphabet rather than the message's.
    /// </summary>
    private static Passage Attributed(string message, string requesterDisplayName)
    {
        var footer = Footer(requesterDisplayName);
        var available = AttributionBudget(requesterDisplayName);

        if (available <= 0)
            return new Passage(footer[..Math.Min(footer.Length, Constants.DiscordMaxMessageLength)]);

        if (message.Length > available)
            message = TruncateWithoutSplittingSurrogates(message, available);

        return new Passage(message, FooterOpening, requesterDisplayName, ".");
    }

    /// <summary>
    /// The form a message is shown in and sent in. Two spellings of one accented letter look the same, and so do a
    /// letter and its compatibility form, such as a fullwidth or ligature one, and a curly quote and a straight one,
    /// so a choice between them could carry a bit the requester was never shown. Each is written the one way. A
    /// character drawn as an emoji, which is what the selector after it asks for, is left as it is: a compatibility
    /// form such as `‼` would otherwise lose its picture and leave the selector stranded after plain text. Only a held
    /// message is composed, since only it is shown before it goes; anything else goes as the model wrote it.
    /// </summary>
    private static string Composed(string message)
        => string.Concat(TextElements(message.Normalize(NormalizationForm.FormC))
                .Select(element => element.Contains(EmojiPresentation) ? element : element.Normalize(NormalizationForm.FormKC)))
            .Replace('\u2018', '\'')
            .Replace('\u2019', '\'')
            .Replace('\u201C', '"')
            .Replace('\u201D', '"');

    private static IEnumerable<string> TextElements(string text)
    {
        var elements = StringInfo.GetTextElementEnumerator(text);

        while (elements.MoveNext())
            yield return elements.GetTextElement();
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
