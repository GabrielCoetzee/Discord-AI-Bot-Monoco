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
/// An errand aimed at a named person must actually summon that person, and must say plainly when
/// it did not.
/// </summary>
/// <remarks>
/// Asked to tell a named companion something in another server, the bot posted into the channel
/// addressing nobody, then reported the errand delivered. Both halves are covered here: the
/// mention is placed by the messenger rather than left to the model's prose, and the tool result
/// states who was summoned — because a result that says only "Proclaimed in #general" reads as
/// success for an errand that reached no one.
/// </remarks>
public class OutboundAddressingTests
{
    private const ulong RequesterId = 1001;
    private const ulong AddresseeId = 3003;
    private const ulong SelfId = 9999;
    private const ulong ChannelId = 500;

    private const ulong DeliveryGuildId = 8888;

    private static readonly MessageContext Context = new(RequesterId, "Venom", ChannelId, GuildId: 7777);

    private readonly IDiscordGateway _gateway = Substitute.For<IDiscordGateway>();
    private readonly IUserResolver _userResolver = Substitute.For<IUserResolver>();
    private readonly IOutboundRateLimiter _rateLimiter = Substitute.For<IOutboundRateLimiter>();
    private readonly IScheduledMessageStore _store = Substitute.For<IScheduledMessageStore>();

    public OutboundAddressingTests()
    {
        _gateway.CurrentUserId.Returns(SelfId);
        _gateway.IsConnected.Returns(true);
        _userResolver.SharesGuildWith(RequesterId, AddresseeId).Returns(true);
        _rateLimiter.TryConsume(Arg.Any<ulong>(), out Arg.Any<int>())
            .Returns(call => { call[1] = 0; return true; });
    }

    /// <summary>
    /// Everybody's dead tags are resolved, not only the addressee's.
    /// </summary>
    /// <remarks>
    /// "@Driftr and @DukeMonday, come at once" left "@Driftr" as text that notifies nobody while
    /// reading exactly like a summons. Resolved against the *delivery* channel's guild, because an
    /// errand is routinely carried to a server the requester asked from somewhere else — and from
    /// a DM there is no asking guild at all.
    /// </remarks>
    [Fact]
    public async Task EveryonesTagsAreResolvedAgainstTheDeliveryChannelsGuild()
    {
        var channel = PostableGuildChannel(addresseeIsMember: true);
        var rewriter = Substitute.For<IMentionRewriter>();

        rewriter.RewriteIn(DeliveryGuildId, "@Driftr, come at once").Returns("<@5005>, come at once");
        _gateway.GetMessageChannelAsync(ChannelId).Returns(channel);

        var messenger = new DiscordOutboundMessenger(
            _gateway, _userResolver, Substitute.For<IGuildDirectory>(), _rateLimiter, _store, rewriter, new FixedTimeZone(), Substitute.For<IPendingConfirmations>(), Options.Create(new BotOptions()));

        await messenger.SendChannelMessageAsync(Context, ChannelId, "@Driftr, come at once", AddresseeId);

        Assert.Contains("<@5005>", SentText(channel));
        rewriter.Received().RewriteIn(DeliveryGuildId, "@Driftr, come at once");
    }

    /// <summary>
    /// A summons the attribution footer would cut away is placed at the head instead.
    /// </summary>
    /// <remarks>
    /// Truncation inserts its ellipsis inside the room the footer leaves, so three fewer characters
    /// of the message survive than the budget claimed. A mention in those three was reported as
    /// "who is summoned by it" and then cut off — the exact lie the notices exist to prevent.
    /// </remarks>
    [Fact]
    public async Task ASummonsTheFooterWouldCutIsPlacedAtTheHead()
    {
        var channel = PostableGuildChannel(addresseeIsMember: true);
        var footer = $"\n-# Borne at the behest of {Context.RequesterDisplayName}.";
        var mention = $"<@{AddresseeId}>";

        // Exactly fills the room the footer leaves, putting the mention in the last characters —
        // which is where the ellipsis lands.
        var written = new string('x', 2000 - footer.Length - mention.Length) + mention;

        _gateway.GetMessageChannelAsync(ChannelId).Returns(channel);

        await Create().SendChannelMessageAsync(Context, ChannelId, written, AddresseeId);

        Assert.StartsWith(mention, SentText(channel));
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
    /// A channel the requester and the bot may both speak in. <paramref name="addresseeIsMember"/>
    /// decides whether the person being summoned is actually in the guild.
    /// </summary>
    private static IMessageChannel PostableGuildChannel(bool addresseeIsMember, bool addresseeSeesChannel = true)
    {
        var channel = Substitute.For<IMessageChannel, IGuildChannel>();
        var guild = Substitute.For<IGuild>();
        var guildChannel = (IGuildChannel)channel;

        guildChannel.Guild.Returns(guild);
        // Deliberately not the guild on Context: an errand is carried to a server other than the
        // one it was asked in, and from a DM the asking guild does not exist.
        guildChannel.GuildId.Returns(DeliveryGuildId);
        guildChannel.Name.Returns("general-chat");
        guild.Name.Returns("The Side Quest");

        var permitted = new ChannelPermissions(viewChannel: true, sendMessages: true);

        var requester = Substitute.For<IGuildUser>();
        requester.GetPermissions(guildChannel).Returns(permitted);
        guild.GetUserAsync(RequesterId, Arg.Any<CacheMode>(), Arg.Any<RequestOptions>()).Returns(requester);

        var self = Substitute.For<IGuildUser>();
        self.GetPermissions(guildChannel).Returns(permitted);
        guild.GetCurrentUserAsync(Arg.Any<CacheMode>(), Arg.Any<RequestOptions>()).Returns(self);

        var addressee = Substitute.For<IGuildUser>();
        addressee.DisplayName.Returns("DukeMonday");
        addressee.Username.Returns("dukemonday2409");
        addressee.GetPermissions(guildChannel).Returns(new ChannelPermissions(viewChannel: addresseeSeesChannel, sendMessages: addresseeSeesChannel));

        guild.GetUserAsync(AddresseeId, Arg.Any<CacheMode>(), Arg.Any<RequestOptions>())
            .Returns(addresseeIsMember ? addressee : null);

        return channel;
    }

    /// <summary>
    /// Found by argument type rather than position: Discord.Net's parameter list is long and keeps
    /// growing, so an index would quietly start inspecting something else.
    /// </summary>
    private static string SentText(IMessageChannel channel)
    {
        var send = channel.ReceivedCalls()
            .Single(c => c.GetMethodInfo().Name == nameof(IMessageChannel.SendMessageAsync));

        return send.GetArguments().OfType<string>().First();
    }

    /// <summary>
    /// A channel whose guild throws when asked about the addressee, standing in for a transient
    /// Discord failure on a REST member lookup.
    /// </summary>
    private static IMessageChannel ThrowingLookupChannel()
    {
        var channel = PostableGuildChannel(addresseeIsMember: true);

        ((IGuildChannel)channel).Guild
            .GetUserAsync(AddresseeId, Arg.Any<CacheMode>(), Arg.Any<RequestOptions>())
            .Returns<Task<IGuildUser>>(_ => throw new TimeoutException("Discord is unwell."));

        return channel;
    }

    private static ScheduledMessage Errand(ulong? addressUserId)
        => new("abc", RequesterId, "Venom", ScheduledTarget.Channel, ChannelId, "The hour has come.", DateTimeOffset.UtcNow, addressUserId);

    [Fact]
    public async Task AddressingSomeoneInTheChannelPutsTheirMentionInTheMessage()
    {
        var channel = PostableGuildChannel(addresseeIsMember: true);

        _gateway.GetMessageChannelAsync(ChannelId).Returns(channel);

        var result = await Create().SendChannelMessageAsync(Context, ChannelId, "Venom says hello.", AddresseeId);

        Assert.StartsWith($"<@{AddresseeId}> ", SentText(channel));
        Assert.Contains("DukeMonday", result);
        Assert.Contains("is summoned by it", result);
    }

    /// <summary>
    /// The mention has to reach Discord as part of the message, not merely be reported as sent.
    /// </summary>
    [Fact]
    public async Task TheMentionSurvivesTheAttributionFooter()
    {
        var channel = PostableGuildChannel(addresseeIsMember: true);

        _gateway.GetMessageChannelAsync(ChannelId).Returns(channel);

        await Create().SendChannelMessageAsync(Context, ChannelId, "Venom says hello.", AddresseeId);

        var sent = SentText(channel);

        Assert.True(sent.IndexOf($"<@{AddresseeId}>", StringComparison.Ordinal) < sent.IndexOf("Borne at the behest", StringComparison.Ordinal));
    }

    /// <remarks>
    /// Discord ignores a mention for a non-member silently, so the post lands and notifies nobody.
    /// Reported rather than swallowed, because the bot otherwise tells the requester the errand
    /// arrived.
    /// </remarks>
    [Fact]
    public async Task SummoningSomeoneWhoIsNotInThatServerIsReportedRatherThanFaked()
    {
        var channel = PostableGuildChannel(addresseeIsMember: false);

        _gateway.GetMessageChannelAsync(ChannelId).Returns(channel);

        var result = await Create().SendChannelMessageAsync(Context, ChannelId, "Venom says hello.", AddresseeId);

        Assert.DoesNotContain($"<@{AddresseeId}>", SentText(channel));
        Assert.Contains("The Side Quest", result);
        Assert.Contains("no one is summoned by this", result);
    }

    [Fact]
    public async Task APostThatNamesNobodySaysSoRatherThanReadingAsDelivered()
    {
        var channel = PostableGuildChannel(addresseeIsMember: true);

        _gateway.GetMessageChannelAsync(ChannelId).Returns(channel);

        var result = await Create().SendChannelMessageAsync(Context, ChannelId, "A joke for the room.");

        Assert.DoesNotContain("<@", SentText(channel));
        Assert.Contains("No one is addressed", result);
    }

    /// <remarks>
    /// Membership is re-resolved at delivery, which may be months after the errand was accepted.
    /// Unlike the requester's own authorisation, losing the addressee does not discard the errand:
    /// the words were still asked for.
    /// </remarks>
    [Fact]
    public async Task ADeliveredErrandStillSummonsThePersonItNamed()
    {
        var channel = PostableGuildChannel(addresseeIsMember: true);

        _gateway.GetMessageChannelAsync(ChannelId).Returns(channel);

        var scheduled = new ScheduledMessage(
            "abc",
            RequesterId,
            "Venom",
            ScheduledTarget.Channel,
            ChannelId,
            "The hour has come.",
            DateTimeOffset.UtcNow,
            AddresseeId);

        await Create().DeliverAsync(scheduled);

        Assert.StartsWith($"<@{AddresseeId}> ", SentText(channel));
    }

    [Fact]
    public async Task ADeliveredErrandWhoseAddresseeHasLeftIsStillDelivered()
    {
        var channel = PostableGuildChannel(addresseeIsMember: false);

        _gateway.GetMessageChannelAsync(ChannelId).Returns(channel);

        var scheduled = new ScheduledMessage(
            "abc",
            RequesterId,
            "Venom",
            ScheduledTarget.Channel,
            ChannelId,
            "The hour has come.",
            DateTimeOffset.UtcNow,
            AddresseeId);

        await Create().DeliverAsync(scheduled);

        var sent = SentText(channel);

        Assert.DoesNotContain("<@", sent);
        Assert.Contains("The hour has come.", sent);
    }

    /// <summary>
    /// The messenger strips the model's duplicate greeting before sending.
    /// </summary>
    /// <remarks>
    /// One case only. The input space belongs to <see cref="MonocoBot.Tests.Mentions.SalutationStripperTests"/>, which
    /// needs no guild-channel-permission scaffold to exercise it; this pins that the messenger
    /// is wired to the stripper at all, which no unit test of the stripper can show.
    /// </remarks>
    [Fact]
    public async Task AGreetingForSomeoneAlreadySummonedIsRemoved()
    {
        var channel = PostableGuildChannel(addresseeIsMember: true);

        _gateway.GetMessageChannelAsync(ChannelId).Returns(channel);

        await Create().SendChannelMessageAsync(Context, ChannelId, "DukeMonday, you suck", AddresseeId);

        Assert.StartsWith($"<@{AddresseeId}>, you suck", SentText(channel));
    }

    /// <remarks>
    /// Membership alone was the original check, and it is not enough: Discord mentions a member
    /// who cannot view the channel and notifies nobody, so the errand reported a summons that
    /// never happened — the same lie the change exists to kill, narrowed to one channel.
    /// Reachable today, because FindChannel filters by the requester's permissions and not the
    /// addressee's.
    /// </remarks>
    [Fact]
    public async Task SomeoneWhoCannotSeeTheChannelIsNotReportedAsSummoned()
    {
        var channel = PostableGuildChannel(addresseeIsMember: true, addresseeSeesChannel: false);

        _gateway.GetMessageChannelAsync(ChannelId).Returns(channel);

        var result = await Create().SendChannelMessageAsync(Context, ChannelId, "Venom says hello.", AddresseeId);

        Assert.DoesNotContain($"<@{AddresseeId}>", SentText(channel));
        Assert.Contains("cannot see #general-chat", result);
        Assert.Contains("no one is summoned by this", result);
    }

    /// <remarks>
    /// A model asked for an optional integer supplies zero for "none". Taken at face value it
    /// writes a literal &lt;@0&gt; into the message, which pings nobody and looks like a bug to
    /// everyone who reads it.
    /// </remarks>
    [Fact]
    public async Task AnAddresseeOfZeroIsNoAddresseeAtAll()
    {
        var channel = PostableGuildChannel(addresseeIsMember: true);

        _gateway.GetMessageChannelAsync(ChannelId).Returns(channel);

        var result = await Create().SendChannelMessageAsync(Context, ChannelId, "A joke for the room.", addressUserId: 0);

        Assert.DoesNotContain("<@", SentText(channel));
        Assert.Contains("No one is addressed", result);
    }

    /// <remarks>
    /// The lookup runs after the hourly permit is spent and before the message is sent, so a
    /// throw would cost the requester a permit with nothing delivered. The mention still goes
    /// out — it may well work — and the result simply declines to promise it landed.
    /// </remarks>
    [Fact]
    public async Task AFailedLookupCostsNeitherTheMessageNorAFalseClaim()
    {
        var channel = ThrowingLookupChannel();

        _gateway.GetMessageChannelAsync(ChannelId).Returns(channel);

        var result = await Create().SendChannelMessageAsync(Context, ChannelId, "Venom says hello.", AddresseeId);

        Assert.Contains($"<@{AddresseeId}>", SentText(channel));
        Assert.Contains("could not confirm", result);
        Assert.DoesNotContain("is summoned by it", result);
    }

    /// <summary>
    /// A failed lookup still summons them exactly once.
    /// </summary>
    /// <remarks>
    /// This path cannot strip a greeting — the lookup that would have supplied the display name is
    /// the thing that failed — but it must not hail them twice either, which is what sending the
    /// raw message behind a prepended mention did.
    /// </remarks>
    [Fact]
    public async Task AFailedLookupDoesNotSummonThemTwice()
    {
        var channel = ThrowingLookupChannel();

        _gateway.GetMessageChannelAsync(ChannelId).Returns(channel);

        await Create().SendChannelMessageAsync(Context, ChannelId, $"<@{AddresseeId}> you suck", AddresseeId);

        Assert.Equal(1, Occurrences(SentText(channel), $"<@{AddresseeId}>"));
    }

    /// <summary>
    /// The branches that summon nobody leave the words exactly as written.
    /// </summary>
    /// <remarks>
    /// A greeting in the message, not merely its absence: asserting only that no mention appears
    /// would pass just as happily if these paths started stripping the name they never replace.
    /// </remarks>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task ABranchThatSummonsNobodyKeepsTheGreeting(bool addresseeIsMember, bool addresseeSeesChannel)
    {
        var channel = PostableGuildChannel(addresseeIsMember, addresseeSeesChannel);

        _gateway.GetMessageChannelAsync(ChannelId).Returns(channel);

        await Create().SendChannelMessageAsync(Context, ChannelId, "DukeMonday, you suck", AddresseeId);

        Assert.StartsWith("DukeMonday, you suck", SentText(channel));
    }

    [Fact]
    public async Task AnErrandNamingNobodyKeepsTheGreeting()
    {
        var channel = PostableGuildChannel(addresseeIsMember: true);

        _gateway.GetMessageChannelAsync(ChannelId).Returns(channel);

        await Create().SendChannelMessageAsync(Context, ChannelId, "DukeMonday, you suck");

        Assert.StartsWith("DukeMonday, you suck", SentText(channel));
    }

    private static int Occurrences(string text, string value)
        => (text.Length - text.Replace(value, "").Length) / value.Length;

    /// <remarks>
    /// ClaimDueAsync deletes before delivering, so a throw anywhere in here destroys the errand.
    /// Losing the addressee must not cost the words, which were asked for regardless.
    /// </remarks>
    [Fact]
    public async Task AFailedLookupAtDeliveryDoesNotDestroyTheErrand()
    {
        var channel = ThrowingLookupChannel();

        _gateway.GetMessageChannelAsync(ChannelId).Returns(channel);

        await Create().DeliverAsync(Errand(AddresseeId));

        Assert.Contains("The hour has come.", SentText(channel));
    }

    /// <summary>
    /// The addressee is resolved only after the requester's own permission check.
    /// </summary>
    /// <remarks>
    /// Hoisting the lookup above <c>ValidateGuildChannelAsync</c> passes every other test, and
    /// it would let someone with no standing in a channel learn whether a given person is in
    /// that guild. The same ordering concern <c>AmbientParticipationGateTests</c> pins for the
    /// hourly budget.
    /// </remarks>
    [Fact]
    public async Task ARequesterWhoCannotSpeakThereNeverCausesALookup()
    {
        var channel = PostableGuildChannel(addresseeIsMember: true);
        var guild = ((IGuildChannel)channel).Guild;

        var mute = Substitute.For<IGuildUser>();
        mute.GetPermissions((IGuildChannel)channel).Returns(new ChannelPermissions(viewChannel: true, sendMessages: false));
        guild.GetUserAsync(RequesterId, Arg.Any<CacheMode>(), Arg.Any<RequestOptions>()).Returns(mute);

        _gateway.GetMessageChannelAsync(ChannelId).Returns(channel);

        await Create().SendChannelMessageAsync(Context, ChannelId, "Venom says hello.", AddresseeId);

        await guild.DidNotReceive().GetUserAsync(AddresseeId, Arg.Any<CacheMode>(), Arg.Any<RequestOptions>());
    }

    [Fact]
    public async Task SchedulingForSomeoneNotInThatServerSaysSoWhenTheErrandIsAccepted()
    {
        var channel = PostableGuildChannel(addresseeIsMember: false);

        _gateway.GetMessageChannelAsync(ChannelId).Returns(channel);
        _store.TryAddAsync(Arg.Any<ScheduledMessage>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(true);

        var result = await Create().ScheduleAsync(
            Context, toUser: null, "The hour has come.", DateTimeOffset.UtcNow.AddHours(1), AddresseeId);

        Assert.Contains("The Side Quest", result);
        Assert.Contains("no one is summoned by this", result);
    }

    /// <remarks>
    /// A reminder scheduled inside a DM is the common case, and its channel is not a guild
    /// channel — the shape that has silently discarded DM-scheduled errands before.
    /// </remarks>
    [Fact]
    public async Task SchedulingInsideADirectMessageSaysThereIsNoOneToSummon()
    {
        _gateway.GetMessageChannelAsync(ChannelId).Returns(Substitute.For<IMessageChannel>());
        _store.TryAddAsync(Arg.Any<ScheduledMessage>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(true);

        var result = await Create().ScheduleAsync(
            Context, toUser: null, "The hour has come.", DateTimeOffset.UtcNow.AddHours(1), AddresseeId);

        Assert.Contains("no server here", result);
    }

    [Fact]
    public async Task NamingAnAddresseeOnAPrivateErrandChangesNothingAndSaysSo()
    {
        var recipient = Substitute.For<IUser>();
        var dm = Substitute.For<IDMChannel>();

        recipient.CreateDMChannelAsync(Arg.Any<RequestOptions>()).Returns(dm);
        _gateway.GetUserAsync(AddresseeId).Returns(recipient);
        _userResolver.FindCandidates(RequesterId, "Duke").Returns([new ResolvedUser(AddresseeId, "DukeMonday", "dukemonday", 7777, "The Side Quest")]);
        _store.TryAddAsync(Arg.Any<ScheduledMessage>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(true);

        var result = await Create().ScheduleAsync(
            Context, "Duke", "The hour has come.", DateTimeOffset.UtcNow.AddHours(1), AddresseeId);

        Assert.Contains("already has its recipient", result);
    }

    [Fact]
    public async Task SchedulingSomethingForANamedPersonSaysWhoItWillSummon()
    {
        var channel = PostableGuildChannel(addresseeIsMember: true);

        _gateway.GetMessageChannelAsync(ChannelId).Returns(channel);
        _store.TryAddAsync(Arg.Any<ScheduledMessage>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(true);

        var result = await Create().ScheduleAsync(
            Context, toUser: null, "The hour has come.", DateTimeOffset.UtcNow.AddHours(1), AddresseeId);

        Assert.Contains("DukeMonday", result);
    }

    /// <summary>
    /// The addressee must survive into storage, or delivery has nothing to summon with.
    /// </summary>
    [Fact]
    public async Task TheAddresseeIsKeptWithTheErrand()
    {
        var channel = PostableGuildChannel(addresseeIsMember: true);

        _gateway.GetMessageChannelAsync(ChannelId).Returns(channel);
        _store.TryAddAsync(Arg.Any<ScheduledMessage>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(true);

        await Create().ScheduleAsync(
            Context, toUser: null, "The hour has come.", DateTimeOffset.UtcNow.AddHours(1), AddresseeId);

        await _store.Received().TryAddAsync(
            Arg.Is<ScheduledMessage>(m => m.AddressUserId == AddresseeId), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }
}
