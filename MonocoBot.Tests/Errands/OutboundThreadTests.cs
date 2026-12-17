using Discord;
using Microsoft.Extensions.Options;
using MonocoBot.Configuration;
using MonocoBot.Errands;
using MonocoBot.Guilds;
using MonocoBot.Mentions;
using MonocoBot.Tests.Support;
using MonocoBot.Turns;
using NSubstitute;
using NSubstitute.Core;

namespace MonocoBot.Tests.Errands;

/// <summary>
/// A thread is checked as a thread, not as its parent channel.
/// </summary>
/// <remarks>
/// A thread takes its permissions from its parent, so checked as the parent the bot could post into a private thread
/// its requester was not in, or a locked one, and a requester who may speak in threads but not in the channel would
/// be refused where they may speak.
/// </remarks>
public class OutboundThreadTests
{
    private const ulong RequesterId = 1001;
    private const ulong SelfId = 9999;
    private const ulong ServerChannelId = 500;
    private const ulong ServerId = 7777;

    private readonly IDiscordGateway _gateway = Substitute.For<IDiscordGateway>();
    private readonly IOutboundRateLimiter _rateLimiter = Substitute.For<IOutboundRateLimiter>();

    public OutboundThreadTests()
    {
        _gateway.CurrentUserId.Returns(SelfId);
        _gateway.IsConnected.Returns(true);

        _rateLimiter.TryConsume(Arg.Any<ulong>(), out Arg.Any<int>())
            .Returns(call => { call[1] = 0; return true; });
    }

    private static MessageContext InAServerChannel { get; } = new(RequesterId, "Venom", 600, ServerId);

    private DiscordOutboundMessenger Create()
    {
        var rewriter = Substitute.For<IMentionRewriter>();

        rewriter.RewriteIn(Arg.Any<ulong>(), Arg.Any<string>()).Returns(call => call.ArgAt<string>(1));

        return new(
            _gateway, Substitute.For<IUserResolver>(), _rateLimiter, Substitute.For<IScheduledMessageStore>(), rewriter,
            new FixedTimeZone(), Options.Create(new BotOptions()));
    }

    private IMessageChannel PostableServerChannel(bool thread = false, bool requesterMaySpeakInThreads = true, bool requesterMaySee = true)
    {
        var channel = thread ? Substitute.For<IThreadChannel>() : Substitute.For<IMessageChannel, IGuildChannel>();
        var guild = Substitute.For<IGuild>();
        var serverChannel = (IGuildChannel)channel;

        serverChannel.Guild.Returns(guild);
        serverChannel.GuildId.Returns(ServerId);
        serverChannel.Id.Returns(ServerChannelId);
        serverChannel.Name.Returns("general");
        guild.Id.Returns(ServerId);
        guild.Name.Returns("The Side Quest");

        var requester = Substitute.For<IGuildUser>();

        requester.GetPermissions(serverChannel).Returns(
            new ChannelPermissions(viewChannel: requesterMaySee, sendMessages: true, sendMessagesInThreads: requesterMaySpeakInThreads));
        guild.GetUserAsync(RequesterId, Arg.Any<CacheMode>(), Arg.Any<RequestOptions>()).Returns(requester);

        var self = Substitute.For<IGuildUser>();

        self.GetPermissions(serverChannel).Returns(new ChannelPermissions(viewChannel: true, sendMessages: true, sendMessagesInThreads: true));
        guild.GetCurrentUserAsync(Arg.Any<CacheMode>(), Arg.Any<RequestOptions>()).Returns(self);

        _gateway.GetMessageChannelAsync(ServerChannelId).Returns(channel);

        return channel;
    }

    private static IReadOnlyList<ICall> Sends(IMessageChannel channel)
        => [.. channel.ReceivedCalls().Where(c => c.GetMethodInfo().Name == nameof(IMessageChannel.SendMessageAsync))];

    [Fact]
    public async Task APrivateThreadIsRefused()
    {
        var channel = PostableServerChannel(thread: true);

        ((IThreadChannel)channel).Type.Returns(ThreadType.PrivateThread);

        var result = await Create().SendChannelMessageAsync(InAServerChannel, ServerChannelId, "the duel is at nine");

        Assert.Contains("is a private thread", result);
        Assert.Empty(Sends(channel));
    }

    [Fact]
    public async Task ALockedThreadIsRefused()
    {
        var channel = PostableServerChannel(thread: true);

        ((IThreadChannel)channel).IsLocked.Returns(true);

        var result = await Create().SendChannelMessageAsync(InAServerChannel, ServerChannelId, "the duel is at nine");

        Assert.Contains("is a locked thread", result);
        Assert.Empty(Sends(channel));
    }

    [Fact]
    public async Task AThreadAsksForLeaveToSpeakInThreadsNotInTheChannel()
    {
        var channel = PostableServerChannel(thread: true, requesterMaySpeakInThreads: false);

        var result = await Create().SendChannelMessageAsync(InAServerChannel, ServerChannelId, "the duel is at nine");

        Assert.Contains("cannot speak in #general themselves", result);
        Assert.Empty(Sends(channel));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AChannelTheRequesterCannotSeeIsRefused(bool thread)
    {
        var channel = PostableServerChannel(thread: thread, requesterMaySee: false);

        var result = await Create().SendChannelMessageAsync(InAServerChannel, ServerChannelId, "the duel is at nine");

        Assert.Contains("cannot speak in #general themselves", result);
        Assert.Empty(Sends(channel));
    }

    [Fact]
    public async Task AChannelAsksForLeaveToSpeakInTheChannelNotInThreads()
    {
        var channel = PostableServerChannel(requesterMaySpeakInThreads: false);

        var result = await Create().SendChannelMessageAsync(InAServerChannel, ServerChannelId, "the duel is at nine");

        Assert.StartsWith("Proclaimed in #general", result);
        Assert.Single(Sends(channel));
    }
}
