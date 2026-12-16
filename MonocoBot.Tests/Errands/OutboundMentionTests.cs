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
/// Every outbound send suppresses @everyone, @here and role pings.
/// </summary>
/// <remarks>
/// Those pings are governed by the bot's own MentionEveryone permission rather than the
/// requester's, so leaving the default in place let a requester who may post in a channel but may
/// not ping everyone have the bot do it in their name. That is exactly the escalation the
/// permission guardrail promises to refuse. User pings must survive, since carrying a message to a
/// named person is the point.
/// </remarks>
public class OutboundMentionTests
{
    private const ulong RequesterId = 1001;
    private const ulong TargetUserId = 2002;
    private const ulong SelfId = 9999;
    private const ulong ChannelId = 500;

    private static readonly MessageContext Context = new(RequesterId, "Venom", ChannelId, GuildId: 7777);

    private readonly IDiscordGateway _gateway = Substitute.For<IDiscordGateway>();
    private readonly IUserResolver _userResolver = Substitute.For<IUserResolver>();
    private readonly IOutboundRateLimiter _rateLimiter = Substitute.For<IOutboundRateLimiter>();
    private readonly IScheduledMessageStore _store = Substitute.For<IScheduledMessageStore>();

    public OutboundMentionTests()
    {
        _gateway.CurrentUserId.Returns(SelfId);
        _gateway.IsConnected.Returns(true);
        _userResolver.SharesGuildWith(RequesterId, TargetUserId).Returns(true);
        _rateLimiter.TryConsume(Arg.Any<ulong>(), out Arg.Any<int>())
            .Returns(call => { call[1] = 0; return true; });
    }

    /// <remarks>
    /// A rewriter that changes nothing: turning dead tags into live ones has its own tests, and
    /// these are about the guardrails.
    /// </remarks>
    private static IMentionRewriter PassThrough()
    {
        var rewriter = Substitute.For<IMentionRewriter>();

        rewriter.Rewrite(Arg.Any<string>()).Returns(call => call.Arg<string>());
        rewriter.RewriteIn(Arg.Any<ulong>(), Arg.Any<string>()).Returns(call => call.ArgAt<string>(1));

        return rewriter;
    }

    private DiscordOutboundMessenger Create()
        => new(_gateway, _userResolver, Substitute.For<IGuildDirectory>(), _rateLimiter, _store, PassThrough(), new FixedTimeZone(), Substitute.For<IPendingConfirmations>(), Options.Create(new BotOptions()));

    /// <summary>
    /// Found by argument type rather than position, so a change to Discord.Net's long parameter
    /// list cannot make this silently inspect the wrong argument.
    /// </summary>
    private static AllowedMentions SentMentions(IMessageChannel channel)
    {
        var send = channel.ReceivedCalls()
            .Single(c => c.GetMethodInfo().Name == nameof(IMessageChannel.SendMessageAsync));

        return send.GetArguments().OfType<AllowedMentions>().Single();
    }

    private static void AssertUsersOnly(AllowedMentions mentions)
    {
        Assert.NotNull(mentions.AllowedTypes);

        Assert.True(mentions.AllowedTypes!.Value.HasFlag(AllowedMentionTypes.Users));
        Assert.False(mentions.AllowedTypes!.Value.HasFlag(AllowedMentionTypes.Everyone));
        Assert.False(mentions.AllowedTypes!.Value.HasFlag(AllowedMentionTypes.Roles));
    }

    private static IMessageChannel PostableGuildChannel()
    {
        var channel = Substitute.For<IMessageChannel, IGuildChannel>();
        var guild = Substitute.For<IGuild>();
        var guildChannel = (IGuildChannel)channel;

        guildChannel.Guild.Returns(guild);
        guildChannel.Name.Returns("general");
        guild.Name.Returns("The Side Quest");

        var requester = Substitute.For<IGuildUser>();
        requester.GetPermissions(guildChannel).Returns(new ChannelPermissions(viewChannel: true, sendMessages: true));
        guild.GetUserAsync(RequesterId, Arg.Any<CacheMode>(), Arg.Any<RequestOptions>()).Returns(requester);

        var self = Substitute.For<IGuildUser>();
        self.GetPermissions(guildChannel).Returns(new ChannelPermissions(viewChannel: true, sendMessages: true));
        guild.GetCurrentUserAsync(Arg.Any<CacheMode>(), Arg.Any<RequestOptions>()).Returns(self);

        return channel;
    }

    private IMessageChannel DirectChannel()
    {
        var dm = Substitute.For<IDMChannel>();
        var target = Substitute.For<IUser>();

        target.IsBot.Returns(false);
        target.Username.Returns("DukeMonday");
        target.CreateDMChannelAsync(Arg.Any<RequestOptions>()).Returns(dm);
        _gateway.GetUserAsync(TargetUserId).Returns(target);

        return dm;
    }

    [Fact]
    public async Task ChannelPost_SuppressesEveryoneAndRolePings()
    {
        var channel = PostableGuildChannel();
        _gateway.GetMessageChannelAsync(ChannelId).Returns(channel);

        await Create().SendChannelMessageAsync(Context, ChannelId, "@everyone a duel is called");

        AssertUsersOnly(SentMentions(channel));
    }

    [Fact]
    public async Task DirectMessage_SuppressesEveryoneAndRolePings()
    {
        var dm = DirectChannel();

        await Create().SendDirectMessageAsync(Context, TargetUserId, "@everyone a duel is called");

        AssertUsersOnly(SentMentions(dm));
    }

    /// <summary>
    /// Suppressing a ping silently would have the bot report a summons it did not send.
    /// </summary>
    [Fact]
    public async Task AChannelPostReportsThatAGroupPingWasSuppressed()
    {
        var channel = PostableGuildChannel();
        _gateway.GetMessageChannelAsync(ChannelId).Returns(channel);

        var result = await Create().SendChannelMessageAsync(Context, ChannelId, "@everyone a duel is called");

        Assert.Contains("notify nobody", result);
    }

    [Fact]
    public async Task AnOrdinaryPostDoesNotCarryTheNotice()
    {
        var channel = PostableGuildChannel();
        _gateway.GetMessageChannelAsync(ChannelId).Returns(channel);

        var result = await Create().SendChannelMessageAsync(Context, ChannelId, "a word for <@2002>");

        Assert.DoesNotContain("notify nobody", result);
    }

    [Fact]
    public async Task ADirectMessageReportsThatAGroupPingWasSuppressed()
    {
        DirectChannel();

        var result = await Create().SendDirectMessageAsync(Context, TargetUserId, "@here a duel is called");

        Assert.Contains("notify nobody", result);
    }

    [Fact]
    public async Task ScheduledChannelDelivery_SuppressesEveryoneAndRolePings()
    {
        var channel = PostableGuildChannel();
        _gateway.GetMessageChannelAsync(ChannelId).Returns(channel);

        var errand = new ScheduledMessage(
            "abc", RequesterId, "Venom", ScheduledTarget.Channel, ChannelId,
            "@everyone the hour is come", DateTimeOffset.UtcNow);

        await Create().DeliverAsync(errand);

        AssertUsersOnly(SentMentions(channel));
    }

    [Fact]
    public async Task ScheduledDirectDelivery_SuppressesEveryoneAndRolePings()
    {
        var dm = DirectChannel();

        var errand = new ScheduledMessage(
            "abc", RequesterId, "Venom", ScheduledTarget.User, TargetUserId,
            "@everyone the hour is come", DateTimeOffset.UtcNow);

        await Create().DeliverAsync(errand);

        AssertUsersOnly(SentMentions(dm));
    }
}
