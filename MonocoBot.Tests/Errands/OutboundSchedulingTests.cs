using Discord;
using Microsoft.Extensions.Options;
using MonocoBot.Configuration;
using MonocoBot.Errands;
using MonocoBot.Guilds;
using MonocoBot.Mentions;
using MonocoBot.Turns;
using NSubstitute;

using MonocoBot.Tests.Support;

namespace MonocoBot.Tests.Errands;

/// <summary>
/// Exercises the real messenger through <see cref="IDiscordGateway"/>. Covers the bugs this path
/// has already had: scheduled sends bypassing the hourly cap, refusals spending budget anyway,
/// DM-channel deliveries being discarded, and delivery-time authorisation being skipped.
/// </summary>
public class OutboundSchedulingTests
{
    private const ulong RequesterId = 1001;
    private const ulong TargetUserId = 2002;
    private const ulong SelfId = 9999;

    private static readonly MessageContext Context = new(RequesterId, "Venom", ChannelId: 500, GuildId: 7777);

    private readonly IDiscordGateway _gateway = Substitute.For<IDiscordGateway>();
    private readonly IUserResolver _userResolver = Substitute.For<IUserResolver>();
    private readonly IOutboundRateLimiter _rateLimiter = Substitute.For<IOutboundRateLimiter>();
    private readonly IScheduledMessageStore _store = Substitute.For<IScheduledMessageStore>();

    public OutboundSchedulingTests()
    {
        _gateway.CurrentUserId.Returns(SelfId);
        _gateway.IsConnected.Returns(true);
        _store.TryAddAsync(Arg.Any<ScheduledMessage>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(true);
        _userResolver.SharesGuildWith(RequesterId, TargetUserId).Returns(true);
        AllowRate(true);
    }

    /// <remarks>
    /// A rewriter that changes nothing: turning dead tags into live ones has its own tests, and
    /// these are about the scheduling guardrails.
    /// </remarks>
    private static IMentionRewriter PassThrough()
    {
        var rewriter = Substitute.For<IMentionRewriter>();

        rewriter.Rewrite(Arg.Any<string>()).Returns(call => call.Arg<string>());
        rewriter.RewriteIn(Arg.Any<ulong>(), Arg.Any<string>()).Returns(call => call.ArgAt<string>(1));

        return rewriter;
    }

    private DiscordOutboundMessenger Create(int maxScheduled = 10)
        => new(_gateway, _userResolver, Substitute.For<IGuildDirectory>(), _rateLimiter, _store, PassThrough(), new FixedTimeZone(), Substitute.For<IPendingConfirmations>(),
            Options.Create(new BotOptions { MaxScheduledMessagesPerUser = maxScheduled }));

    private void AllowRate(bool allowed)
        => _rateLimiter.TryConsume(Arg.Any<ulong>(), out Arg.Any<int>())
            .Returns(call => { call[1] = allowed ? 0 : 42; return allowed; });

    private static ScheduledMessage Errand(ScheduledTarget target, ulong targetId)
        => new("abc", RequesterId, "Venom", target, targetId, "the hour is come", DateTimeOffset.UtcNow);

    [Fact]
    public async Task ScheduleAsync_ConsumesTheHourlyRateLimit()
    {
        await Create().ScheduleAsync(Context, null, "later", DateTimeOffset.UtcNow.AddHours(1));

        _rateLimiter.Received(1).TryConsume(RequesterId, out Arg.Any<int>());
    }

    [Fact]
    public async Task ScheduleAsync_RefusedWhenRateLimitExhausted()
    {
        AllowRate(false);

        var result = await Create().ScheduleAsync(Context, null, "later", DateTimeOffset.UtcNow.AddHours(1));

        Assert.Contains("too many errands", result);
        await _store.DidNotReceive().TryAddAsync(Arg.Any<ScheduledMessage>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ScheduleAsync_QueueFullRefundsTheConsumedSlot()
    {
        _store.TryAddAsync(Arg.Any<ScheduledMessage>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(false);

        var result = await Create(maxScheduled: 3).ScheduleAsync(Context, null, "later", DateTimeOffset.UtcNow.AddHours(1));

        Assert.Contains("already has 3 errands", result);
        _rateLimiter.Received(1).Refund(RequesterId);
    }

    [Fact]
    public async Task ScheduleAsync_StoreFailureRefundsTheConsumedSlot()
    {
        _store.TryAddAsync(Arg.Any<ScheduledMessage>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns<bool>(_ => throw new InvalidOperationException("not configured"));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Create().ScheduleAsync(Context, null, "later", DateTimeOffset.UtcNow.AddHours(1)));

        _rateLimiter.Received(1).Refund(RequesterId);
    }

    [Fact]
    public async Task ScheduleAsync_SuccessDoesNotRefund()
    {
        await Create().ScheduleAsync(Context, null, "later", DateTimeOffset.UtcNow.AddHours(1));

        _rateLimiter.DidNotReceive().Refund(Arg.Any<ulong>());
    }

    [Fact]
    public async Task ScheduleAsync_AmbiguousRecipientIsRefused()
    {
        _userResolver.FindCandidates(RequesterId, "a").Returns(
        [
            new ResolvedUser(2002, "Alpha", "alpha", 7777, "Server"),
            new ResolvedUser(3003, "Alvin", "alvin", 7777, "Server")
        ]);

        var result = await Create().ScheduleAsync(Context, "a", "later", DateTimeOffset.UtcNow.AddHours(1));

        Assert.Contains("could mean any of", result);
        Assert.Contains("Alpha", result);
        await _store.DidNotReceive().TryAddAsync(Arg.Any<ScheduledMessage>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeliverAsync_DeliversIntoADirectMessageChannel()
    {
        // A reminder scheduled inside a DM targets a channel that is not a guild channel; narrowing
        // the resolved type to a guild/text channel silently discarded these.
        var channel = Substitute.For<IMessageChannel>();
        _gateway.GetMessageChannelAsync(500).Returns(channel);

        await Create().DeliverAsync(Errand(ScheduledTarget.Channel, 500));

        await channel.Received(1).SendMessageAsync(
            Arg.Is<string>(s => s.Contains("the hour is come") && s.Contains("Venom")),
            Arg.Any<bool>(), Arg.Any<Embed>(), Arg.Any<RequestOptions>(), Arg.Any<AllowedMentions>(),
            Arg.Any<MessageReference>(), Arg.Any<MessageComponent>(), Arg.Any<ISticker[]>(),
            Arg.Any<Embed[]>(), Arg.Any<MessageFlags>(), Arg.Any<PollProperties>());
    }

    [Fact]
    public async Task DeliverAsync_GuildChannelWhereRequesterLostPermissionIsDiscarded()
    {
        var channel = GuildChannel(canView: true, canSend: false);
        _gateway.GetMessageChannelAsync(500).Returns(channel);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Create().DeliverAsync(Errand(ScheduledTarget.Channel, 500)));

        Assert.Contains("cannot speak in", error.Message);
    }

    [Fact]
    public async Task DeliverAsync_GuildChannelWhereRequesterLeftIsDiscarded()
    {
        var channel = GuildChannel(canView: true, canSend: true, requesterStillPresent: false);
        _gateway.GetMessageChannelAsync(500).Returns(channel);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Create().DeliverAsync(Errand(ScheduledTarget.Channel, 500)));

        Assert.Contains("not a member", error.Message);
    }

    [Fact]
    public async Task DeliverAsync_UnresolvableChannelIsReportedNotSilentlyDropped()
    {
        _gateway.GetMessageChannelAsync(500).Returns((IMessageChannel?)null);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Create().DeliverAsync(Errand(ScheduledTarget.Channel, 500)));
    }

    [Fact]
    public async Task DeliverAsync_RecipientWhoBecameABotIsDiscarded()
    {
        var bot = Substitute.For<IUser>();
        bot.IsBot.Returns(true);
        _gateway.GetUserAsync(TargetUserId).Returns(bot);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Create().DeliverAsync(Errand(ScheduledTarget.User, TargetUserId)));

        Assert.Contains("machine", error.Message);
    }

    [Fact]
    public async Task DeliverAsync_RecipientNoLongerSharingAServerIsDiscarded()
    {
        _userResolver.SharesGuildWith(RequesterId, TargetUserId).Returns(false);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Create().DeliverAsync(Errand(ScheduledTarget.User, TargetUserId)));

        Assert.Contains("share no server", error.Message);
    }

    [Fact]
    public async Task DeliverAsync_BeforeGatewayIdentifiesIsRefusedRatherThanCrashing()
    {
        _gateway.CurrentUserId.Returns((ulong?)null);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Create().DeliverAsync(Errand(ScheduledTarget.User, TargetUserId)));

        Assert.Contains("not yet connected", error.Message);
    }

    [Fact]
    public async Task SendChannelMessageAsync_RefusesADirectMessageChannelId()
    {
        // Only server channels may be named by the model; a DM channel id must not be postable.
        _gateway.GetMessageChannelAsync(500).Returns(Substitute.For<IMessageChannel>());

        var result = await Create().SendChannelMessageAsync(Context, 500, "hello");

        Assert.Contains("not a server channel", result);
        _rateLimiter.DidNotReceive().TryConsume(Arg.Any<ulong>(), out Arg.Any<int>());
    }

    private static IMessageChannel GuildChannel(bool canView, bool canSend, bool requesterStillPresent = true)
    {
        var channel = Substitute.For<IMessageChannel, IGuildChannel>();
        var guild = Substitute.For<IGuild>();
        var guildChannel = (IGuildChannel)channel;

        guildChannel.Guild.Returns(guild);
        guildChannel.Name.Returns("general");
        guild.Name.Returns("Server");

        var requester = Substitute.For<IGuildUser>();
        requester.GetPermissions(guildChannel).Returns(new ChannelPermissions(
            viewChannel: canView, sendMessages: canSend));

        guild.GetUserAsync(RequesterId, Arg.Any<CacheMode>(), Arg.Any<RequestOptions>())
            .Returns(requesterStillPresent ? requester : null);

        var self = Substitute.For<IGuildUser>();
        self.GetPermissions(guildChannel).Returns(new ChannelPermissions(viewChannel: true, sendMessages: true));
        guild.GetCurrentUserAsync(Arg.Any<CacheMode>(), Arg.Any<RequestOptions>()).Returns(self);

        return channel;
    }
}
