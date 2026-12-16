using Discord;
using Microsoft.Extensions.Options;
using MonocoBot.Configuration;
using MonocoBot.Errands;
using MonocoBot.Guilds;
using MonocoBot.Mentions;
using MonocoBot.Tests.Support;
using MonocoBot.Turns;
using NSubstitute;

namespace MonocoBot.Tests.Errands;

/// <summary>
/// Nothing the bot carries into a DM gets a link preview.
/// </summary>
/// <remarks>
/// Discord previews a link by fetching it, and the fetch hands whatever the link carries to the server it names.
/// A message to the requester's own inbox is never held for them to approve, and a reminder scheduled in a DM
/// can be written with their private facts in front of the model, so the preview is the leak.
/// </remarks>
public class OutboundLinkPreviewTests
{
    private const ulong RequesterId = 1001;
    private const ulong TargetUserId = 2002;
    private const ulong SelfId = 9999;
    private const ulong ChannelId = 500;

    private static readonly MessageContext InAServerChannel = new(RequesterId, "Venom", ChannelId, GuildId: 7777);

    private readonly IDiscordGateway _gateway = Substitute.For<IDiscordGateway>();
    private readonly IUserResolver _userResolver = Substitute.For<IUserResolver>();
    private readonly IOutboundRateLimiter _rateLimiter = Substitute.For<IOutboundRateLimiter>();
    private readonly IScheduledMessageStore _store = Substitute.For<IScheduledMessageStore>();
    private readonly IDMChannel _inbox = Substitute.For<IDMChannel>();

    public OutboundLinkPreviewTests()
    {
        var target = Substitute.For<IUser>();

        target.Username.Returns("dukemonday");
        target.CreateDMChannelAsync(Arg.Any<RequestOptions>()).Returns(_inbox);

        _gateway.CurrentUserId.Returns(SelfId);
        _gateway.GetUserAsync(TargetUserId).Returns(target);
        _userResolver.SharesGuildWith(RequesterId, TargetUserId).Returns(true);
        _rateLimiter.TryConsume(Arg.Any<ulong>(), out Arg.Any<int>())
            .Returns(call => { call[1] = 0; return true; });
    }

    private DiscordOutboundMessenger Create()
    {
        var rewriter = Substitute.For<IMentionRewriter>();

        rewriter.RewriteIn(Arg.Any<ulong>(), Arg.Any<string>()).Returns(call => call.ArgAt<string>(1));

        return new(_gateway, _userResolver, Substitute.For<IGuildDirectory>(), _rateLimiter, _store, rewriter, new FixedTimeZone(),
            Substitute.For<IPendingConfirmations>(), Options.Create(new BotOptions()));
    }

    private static MessageFlags SentFlags(IMessageChannel channel)
        => channel.ReceivedCalls()
            .Single(c => c.GetMethodInfo().Name == nameof(IMessageChannel.SendMessageAsync))
            .GetArguments().OfType<MessageFlags>().Single();

    private static IMessageChannel PostableServerChannel()
    {
        var channel = Substitute.For<IMessageChannel, IGuildChannel>();
        var guild = Substitute.For<IGuild>();
        var serverChannel = (IGuildChannel)channel;

        serverChannel.Guild.Returns(guild);
        serverChannel.Name.Returns("general");

        var member = Substitute.For<IGuildUser>();
        member.GetPermissions(serverChannel).Returns(new ChannelPermissions(viewChannel: true, sendMessages: true));
        guild.GetUserAsync(RequesterId, Arg.Any<CacheMode>(), Arg.Any<RequestOptions>()).Returns(member);
        guild.GetCurrentUserAsync(Arg.Any<CacheMode>(), Arg.Any<RequestOptions>()).Returns(member);

        return channel;
    }

    private static ScheduledMessage Errand(ScheduledTarget target, ulong targetId)
        => new("abc", RequesterId, "Venom", target, targetId, "see https://example.com/x", DateTimeOffset.UtcNow);

    [Fact]
    public async Task ADirectMessagePreviewsNoLinks()
    {
        await Create().SendDirectMessageAsync(InAServerChannel, TargetUserId, "see https://example.com/x");

        Assert.Equal(MessageFlags.SuppressEmbeds, SentFlags(_inbox));
    }

    [Fact]
    public async Task AReminderDeliveredToSomeonePreviewsNoLinks()
    {
        await Create().DeliverAsync(Errand(ScheduledTarget.User, TargetUserId));

        Assert.Equal(MessageFlags.SuppressEmbeds, SentFlags(_inbox));
    }

    [Fact]
    public async Task AReminderDeliveredIntoADirectMessagePreviewsNoLinks()
    {
        var conversation = Substitute.For<IDMChannel>();
        _gateway.GetMessageChannelAsync(600).Returns(conversation);

        await Create().DeliverAsync(Errand(ScheduledTarget.Channel, 600));

        Assert.Equal(MessageFlags.SuppressEmbeds, SentFlags(conversation));
    }

    [Fact]
    public async Task APostInAServerChannelKeepsItsPreviews()
    {
        var channel = PostableServerChannel();
        _gateway.GetMessageChannelAsync(ChannelId).Returns(channel);

        await Create().SendChannelMessageAsync(InAServerChannel, ChannelId, "see https://example.com/x");

        Assert.Equal(MessageFlags.None, SentFlags(channel));
    }
}
