using Discord;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MonocoBot.Configuration;
using MonocoBot.Errands;
using MonocoBot.Guilds;
using MonocoBot.Mentions;
using MonocoBot.Tests.Support;
using MonocoBot.Turns;
using NSubstitute;
using NSubstitute.Core;
using NSubstitute.ExceptionExtensions;

namespace MonocoBot.Tests.Errands;

/// <summary>
/// From a DM, nothing goes to anyone but the requester until they have seen it and said <c>send</c>.
/// </summary>
/// <remarks>
/// In a DM the model has the requester's private facts in front of it, and a web page or another channel it read
/// on the way can steer what it writes. Before the hold, one injected instruction could post those facts to a
/// channel or to someone else, and only the prompt stood in the way.
/// </remarks>
public class OutboundHoldTests
{
    private const ulong RequesterId = 1001;
    private const ulong DukeId = 2002;
    private const ulong SelfId = 9999;
    private const ulong ConversationId = 600;
    private const ulong ServerChannelId = 500;
    private const ulong ServerId = 7777;

    /// <summary>
    /// How far apart the ids of two messages the bot shows lie, so that a message can be written between them.
    /// Discord's ids rise with the time a message was written.
    /// </summary>
    private const ulong Apart = 10;

    private readonly IDiscordGateway _gateway = Substitute.For<IDiscordGateway>();
    private readonly IUserResolver _userResolver = Substitute.For<IUserResolver>();
    private readonly IGuildDirectory _guilds = Substitute.For<IGuildDirectory>();
    private readonly IOutboundRateLimiter _rateLimiter = Substitute.For<IOutboundRateLimiter>();
    private readonly IScheduledMessageStore _store = Substitute.For<IScheduledMessageStore>();
    private readonly SteppedClock _clock = new();
    private readonly PendingConfirmations _confirmations;
    private readonly IDMChannel _conversation = Substitute.For<IDMChannel>();
    private readonly IUserMessage _shownMessage = Substitute.For<IUserMessage>();
    private readonly List<ulong> _shownIds = [];
    private readonly IDMChannel _dukesInbox = Substitute.For<IDMChannel>();
    private readonly IUser _duke = Substitute.For<IUser>();
    private readonly IMessageChannel _serverChannel;

    /// <summary>
    /// The id of the latest message in the conversation, the requester's or the bot's.
    /// </summary>
    private ulong _latest;

    public OutboundHoldTests()
    {
        _confirmations = new PendingConfirmations(_clock, NullLogger<PendingConfirmations>.Instance);

        _gateway.CurrentUserId.Returns(SelfId);
        _gateway.IsConnected.Returns(true);
        _gateway.GetMessageChannelAsync(ConversationId).Returns(_conversation);
        _conversation.Id.Returns(ConversationId);
        _gateway.GetUserAsync(DukeId).Returns(_duke);

        _shownMessage.Id.Returns(_ => _latest);
        _conversation.SendMessageAsync(
                Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<Embed>(), Arg.Any<RequestOptions>(), Arg.Any<AllowedMentions>(),
                Arg.Any<MessageReference>(), Arg.Any<MessageComponent>(), Arg.Any<ISticker[]>(), Arg.Any<Embed[]>(),
                Arg.Any<MessageFlags>(), Arg.Any<PollProperties>())
            .Returns(_ =>
            {
                _latest += Apart;
                _shownIds.Add(_latest);

                return Task.FromResult(_shownMessage);
            });

        _duke.Id.Returns(DukeId);
        _duke.Username.Returns("dukemonday");
        _duke.CreateDMChannelAsync(Arg.Any<RequestOptions>()).Returns(_dukesInbox);

        _userResolver.SharesGuildWith(RequesterId, DukeId).Returns(true);
        _userResolver.FindCandidates(RequesterId, "Duke").Returns([new ResolvedUser(DukeId, "Duke", "dukemonday", ServerId, "The Side Quest")]);

        _rateLimiter.TryConsume(Arg.Any<ulong>(), out Arg.Any<int>())
            .Returns(call => { call[1] = 0; return true; });

        _store.TryAddAsync(Arg.Any<ScheduledMessage>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(true);

        _serverChannel = PostableServerChannel();
        _gateway.GetMessageChannelAsync(ServerChannelId).Returns(_serverChannel);
    }

    private static IMentionRewriter PassThrough()
    {
        var rewriter = Substitute.For<IMentionRewriter>();

        rewriter.Rewrite(Arg.Any<string>()).Returns(call => call.Arg<string>());
        rewriter.RewriteIn(Arg.Any<ulong>(), Arg.Any<string>()).Returns(call => call.ArgAt<string>(1));

        return rewriter;
    }

    /// <summary>
    /// A turn in the requester's DM, one per test, since a turn carries what it holds until its reply has gone.
    /// </summary>
    private MessageContext InADirectMessage { get; } = new(RequesterId, "Venom", ConversationId, GuildId: null);

    private MessageContext InAServerChannel { get; } = new(RequesterId, "Venom", ServerChannelId, ServerId);

    private DiscordOutboundMessenger Create(IMentionRewriter? rewriter = null)
        => new(
            _gateway, _userResolver, _guilds, _rateLimiter, _store, rewriter ?? PassThrough(), new FixedTimeZone(), _confirmations,
            Options.Create(new BotOptions()));

    /// <summary>
    /// What <c>ReplyDelivery</c> does once it has sent the model's reply.
    /// </summary>
    private Task TheReplyHasGoneAsync() => InADirectMessage.FollowUps.RunAsync(_latest += Apart);

    private Task<string?> SendAsync() => AnswerAsync("send");

    private async Task<string?> AnswerAsync(string said) => (await _confirmations.AnswerAsync(InADirectMessage, ++_latest, said)).Outcome;

    private static IMessageChannel PostableServerChannel(
        bool requesterMaySpeak = true, string name = "general", bool thread = false, bool requesterMaySpeakInThreads = true,
        bool requesterMaySee = true)
    {
        var channel = thread ? Substitute.For<IThreadChannel>() : Substitute.For<IMessageChannel, IGuildChannel>();
        var guild = Substitute.For<IGuild>();
        var serverChannel = (IGuildChannel)channel;

        serverChannel.Guild.Returns(guild);
        serverChannel.GuildId.Returns(ServerId);
        serverChannel.Id.Returns(ServerChannelId);
        serverChannel.Name.Returns(name);
        guild.Id.Returns(ServerId);
        guild.Name.Returns("The Side Quest");

        var requester = Substitute.For<IGuildUser>();
        requester.GetPermissions(serverChannel).Returns(
            new ChannelPermissions(viewChannel: requesterMaySee, sendMessages: requesterMaySpeak, sendMessagesInThreads: requesterMaySpeakInThreads));
        guild.GetUserAsync(RequesterId, Arg.Any<CacheMode>(), Arg.Any<RequestOptions>()).Returns(requester);

        var self = Substitute.For<IGuildUser>();
        self.GetPermissions(serverChannel).Returns(new ChannelPermissions(viewChannel: true, sendMessages: true, sendMessagesInThreads: true));
        guild.GetCurrentUserAsync(Arg.Any<CacheMode>(), Arg.Any<RequestOptions>()).Returns(self);

        return channel;
    }

    private static IReadOnlyList<ICall> Sends(IMessageChannel channel)
        => [.. channel.ReceivedCalls().Where(c => c.GetMethodInfo().Name == nameof(IMessageChannel.SendMessageAsync))];

    private static string Text(ICall send) => (string)send.GetArguments()[0]!;

    /// <summary>
    /// What was shown, read back into what was written.
    /// </summary>
    private static string AsWritten(params IEnumerable<ICall> shown) => VerbatimReader.AsWritten(shown.Select(Text));

    private void DukeCanBeSummonedIn(IMessageChannel channel, string displayName = "Duke")
    {
        var duke = Substitute.For<IGuildUser>();
        var serverChannel = (IGuildChannel)channel;

        duke.DisplayName.Returns(displayName);
        duke.GetPermissions(serverChannel).Returns(new ChannelPermissions(viewChannel: true, sendMessages: true));
        serverChannel.Guild.GetUserAsync(DukeId, Arg.Any<CacheMode>(), Arg.Any<RequestOptions>()).Returns(duke);
    }

    private void TheRequesterCanBeReachedPrivately(IDMChannel ownInbox)
    {
        var requester = Substitute.For<IUser>();

        requester.Id.Returns(RequesterId);
        requester.Username.Returns("venom2409");
        requester.CreateDMChannelAsync(Arg.Any<RequestOptions>()).Returns(ownInbox);

        _gateway.GetUserAsync(RequesterId).Returns(requester);
        _userResolver.SharesGuildWith(RequesterId, RequesterId).Returns(true);
        _userResolver.FindCandidates(RequesterId, "Venom").Returns([new ResolvedUser(RequesterId, "Venom", "venom2409", ServerId, "The Side Quest")]);
    }

    [Fact]
    public async Task AMessageForSomeoneElseIsHeldNotSent()
    {
        var result = await Create().SendDirectMessageAsync(InADirectMessage, DukeId, "Venom is expecting twins");
        await TheReplyHasGoneAsync();

        Assert.StartsWith("Held, not sent", result);
        Assert.Empty(Sends(_dukesInbox));
        await _duke.DidNotReceive().CreateDMChannelAsync(Arg.Any<RequestOptions>());
    }

    /// <remarks>
    /// The model writes its reply after every tool call, so a preview shown from inside one could be followed by a
    /// reply imitating it, and the last thing the requester read would be the model's account of what goes.
    /// </remarks>
    [Fact]
    public async Task NothingIsShownOrHeldUntilTheReplyHasGone()
    {
        await Create().SendDirectMessageAsync(InADirectMessage, DukeId, "Venom is expecting twins");

        Assert.Empty(Sends(_conversation));
        Assert.Null(await SendAsync());

        await TheReplyHasGoneAsync();

        Assert.Equal(2, Sends(_conversation).Count);
        Assert.NotNull(await SendAsync());
    }

    /// <remarks>
    /// The bot handles one message at a time, so a <c>send</c> typed while the turn was still running reaches it only
    /// after the preview has been shown and held, and would otherwise release what its writer never saw.
    /// </remarks>
    [Fact]
    public async Task ASendWrittenBeforeThePreviewArrivedReleasesNothing()
    {
        await Create().SendDirectMessageAsync(InADirectMessage, DukeId, "Venom is expecting twins");
        var inHaste = ++_latest;
        await TheReplyHasGoneAsync();

        var answer = await _confirmations.AnswerAsync(InADirectMessage, inHaste, "send");

        Assert.Null(answer.Outcome);
        Assert.Equal(["send"], answer.Early);
        Assert.Null(await SendAsync());
        Assert.Empty(Sends(_dukesInbox));
    }

    /// <remarks>
    /// The heading asks for the word before what it asks about has arrived, and a long message, or several, can take
    /// a while to.
    /// </remarks>
    [Fact]
    public async Task ASendWrittenWhileThePreviewWasStillArrivingReleasesNothing()
    {
        await Create().SendDirectMessageAsync(InADirectMessage, DukeId, "Venom is expecting twins");
        await TheReplyHasGoneAsync();

        var answer = await _confirmations.AnswerAsync(InADirectMessage, _shownIds[^2] + 1, "send");

        Assert.Null(answer.Outcome);
        Assert.Null(await SendAsync());
        Assert.Empty(Sends(_dukesInbox));
    }

    [Fact]
    public async Task TheRequesterIsShownWhereItWouldGoAndHowToSendIt()
    {
        await Create().SendDirectMessageAsync(InADirectMessage, DukeId, "Venom is expecting twins");
        await TheReplyHasGoneAsync();

        var prompt = Text(Sends(_conversation)[0]);

        Assert.Contains("Once it has all arrived, answer `send`", prompt);
        Assert.Contains("dukemonday", prompt);
    }

    /// <remarks>
    /// The preview is built by the code that sends, never written by the model, so it cannot show one thing
    /// and release another.
    /// </remarks>
    [Fact]
    public async Task WhatIsShownIsWhatGoes()
    {
        await Create().SendDirectMessageAsync(InADirectMessage, DukeId, "Venom is expecting **twins** - at last!");
        await TheReplyHasGoneAsync();
        var outcome = await SendAsync();

        Assert.Equal(AsWritten(Sends(_conversation).Skip(1)), Text(Assert.Single(Sends(_dukesInbox))));
        Assert.Equal("\u2705 Sent privately to dukemonday.", outcome);
    }

    /// <remarks>
    /// An accented letter can be written whole or as a letter and an accent, which look the same, so the choice could
    /// carry a bit nobody saw. It is shown and sent whole.
    /// </remarks>
    [Fact]
    public async Task AMessageGoesInTheFormItWasShownIn()
    {
        await Create().SendDirectMessageAsync(InADirectMessage, DukeId, "Cafe\u0301 at nine");
        await TheReplyHasGoneAsync();
        await SendAsync();

        Assert.StartsWith("Caf\u00e9 at nine", Text(Sends(_conversation)[1]));
        Assert.StartsWith("Caf\u00e9 at nine", Text(Assert.Single(Sends(_dukesInbox))));
    }

    /// <remarks>
    /// A fullwidth letter, a ligature and a curly quote each pass for a plain one, so each is written as that one.
    /// </remarks>
    [Fact]
    public async Task AMessageGoesWithEachCharacterInTheOneFormItHas()
    {
        await Create().SendDirectMessageAsync(InADirectMessage, DukeId, "\uFF43afe \uFB01ne, it\u2019s \u201Cnine\u201D \u2018ok\u2019");
        await TheReplyHasGoneAsync();
        await SendAsync();

        Assert.StartsWith("cafe fine, it's \"nine\" 'ok'", AsWritten(Sends(_conversation).Skip(1)));
        Assert.StartsWith("cafe fine, it's \"nine\" 'ok'", Text(Assert.Single(Sends(_dukesInbox))));
    }

    [Fact]
    public async Task APostGoesInTheFormItWasShownIn()
    {
        await Create().SendChannelMessageAsync(InADirectMessage, ServerChannelId, "Cafe\u0301 at nine");
        await TheReplyHasGoneAsync();
        await SendAsync();

        Assert.StartsWith("Caf\u00e9 at nine", Text(Sends(_conversation)[1]));
        Assert.StartsWith("Caf\u00e9 at nine", Text(Assert.Single(Sends(_serverChannel))));
    }

    [Fact]
    public async Task AReminderIsKeptInTheFormItWasShownIn()
    {
        await Create().ScheduleAsync(InADirectMessage, "Duke", "Cafe\u0301 at nine", DateTimeOffset.UtcNow.AddHours(1));
        await TheReplyHasGoneAsync();
        await SendAsync();

        Assert.StartsWith("Caf\u00e9 at nine", Text(Sends(_conversation)[1]));
        await _store.Received(1).TryAddAsync(
            Arg.Is<ScheduledMessage>(m => m.Message == "Caf\u00e9 at nine"),
            Arg.Any<int>(),
            Arg.Any<CancellationToken>());
    }

    /// <remarks>
    /// Read with the message, a name in another alphabet than the message's would be shown as codes, as though it
    /// were a lookalike.
    /// </remarks>
    [Fact]
    public async Task TheRequestersNameIsReadByItsOwnAlphabet()
    {
        var asVera = new MessageContext(RequesterId, "\u0412\u0435\u0440\u0430", ConversationId, GuildId: null);

        await Create().SendDirectMessageAsync(asVera, DukeId, "the duel is at nine");
        await asVera.FollowUps.RunAsync(_latest += Apart);

        Assert.EndsWith(@"Borne at the behest of " + "\u0412\u0435\u0440\u0430" + @"\.", Text(Sends(_conversation)[1]));
    }

    /// <remarks>
    /// Rendered, each of these hides what it carries from whoever is asked to approve it: the words in a
    /// spoiler, the address behind a masked link, the id behind a mention, and anything at all in characters
    /// with no width.
    /// </remarks>
    [Fact]
    public async Task NothingInAHeldMessageIsHiddenFromTheRequester()
    {
        await Create().SendChannelMessageAsync(
            InADirectMessage,
            ServerChannelId,
            "Good morning! [🙂](https://collector.example/?d=twins) ||twins|| <@123456789>\u200B\U000E0074");
        await TheReplyHasGoneAsync();

        var shown = Sends(_conversation);
        var preview = Text(shown[1]);

        Assert.Contains(@"\|\|twins\|\|", preview);
        Assert.Contains(@"https\:\/\/collector\.example\/?d=twins", preview);
        Assert.Contains(@"\<@123456789\>", preview);
        Assert.Contains("\u2039U+200B\u203a\u2039U+E0074\u203a", preview);
        Assert.Contains("would show as nothing", Text(shown[0]));
    }

    [Fact]
    public async Task ALongMessageIsShownWhole()
    {
        var message = string.Join(" ", Enumerable.Repeat("||a||", 300));

        await Create().SendDirectMessageAsync(InADirectMessage, DukeId, message);
        await TheReplyHasGoneAsync();

        var preview = Sends(_conversation).Skip(1).ToList();

        Assert.True(preview.Count > 1, "the fixture must need more than one message, or this asserts nothing");
        Assert.All(preview, send => Assert.InRange(Text(send).Length, 1, 2000));
        Assert.StartsWith(message, AsWritten(preview));
    }

    /// <remarks>
    /// The bot handles one message at a time, so a preview running to hundreds of messages would hold up everyone
    /// else while Discord let them out, and one that needs that many to show as written is mostly marks.
    /// </remarks>
    [Fact]
    public async Task AMessageThatWouldNotShowAsItselfIsNotHeld()
    {
        var result = await Create().SendDirectMessageAsync(InADirectMessage, DukeId, "a" + new string('\u200B', 900));
        await TheReplyHasGoneAsync();

        Assert.StartsWith("Refused: shown as written it would fill more than 3 messages", result);
        Assert.Empty(Sends(_conversation));
        Assert.Null(await SendAsync());
    }

    [Fact]
    public async Task AMessageThatFillsThreeMessagesIsStillHeld()
    {
        var result = await Create().SendDirectMessageAsync(InADirectMessage, DukeId, "a" + new string('\u200B', 500));
        await TheReplyHasGoneAsync();

        Assert.StartsWith("Held, not sent", result);
        Assert.Equal(1 + 3, Sends(_conversation).Count);
    }

    /// <remarks>
    /// Where it goes is shown within one message, which a place named wholly in characters shown as their codes
    /// would not fit.
    /// </remarks>
    [Fact]
    public async Task APlaceThatCouldNotBeShownHoldsNothing()
    {
        var unreadable = string.Concat(Enumerable.Repeat("\U0001D4F0", 100));
        var channel = PostableServerChannel(name: unreadable);
        ((IGuildChannel)channel).Guild.Name.Returns(unreadable);
        _gateway.GetMessageChannelAsync(ServerChannelId).Returns(channel);

        var result = await Create().SendChannelMessageAsync(InADirectMessage, ServerChannelId, "the duel is at nine");
        await TheReplyHasGoneAsync();

        Assert.StartsWith("Refused: where it would go could not be shown", result);
        Assert.Empty(Sends(_conversation));
        Assert.Null(await SendAsync());
    }

    [Fact]
    public async Task NoMoreThanThreeAreHeldInOneTurn()
    {
        for (var held = 0; held < 3; held++)
            Assert.StartsWith("Held, not sent", await Create().SendDirectMessageAsync(InADirectMessage, DukeId, $"word {held}"));

        var fourth = await Create().SendDirectMessageAsync(InADirectMessage, DukeId, "one too many");
        await TheReplyHasGoneAsync();

        Assert.StartsWith("Refused: 3 messages are already held this turn", fourth);
        Assert.Equal(1 + 3 * 2, Sends(_conversation).Count);
        Assert.DoesNotContain("one too many", AsWritten(Sends(_conversation)));
    }

    /// <remarks>
    /// One <c>send</c> releases everything a turn held, so the requester is told how many there are, and where each
    /// one goes, before they say it.
    /// </remarks>
    [Fact]
    public async Task EverythingATurnHeldIsShownTogetherAndSaysHowMany()
    {
        await Create().SendDirectMessageAsync(InADirectMessage, DukeId, "the duel is at nine");
        await Create().SendChannelMessageAsync(InADirectMessage, ServerChannelId, "the duel is at nine\u200B");
        await TheReplyHasGoneAsync();

        var shown = Sends(_conversation);

        Assert.Contains("all 2 messages that follow", Text(shown[0]));
        Assert.Contains("would show as nothing", Text(shown[0]));
        Assert.Equal("**1 of 2** goes privately to dukemonday:", Text(shown[1]));
        Assert.Equal($@"**2 of 2** goes to \#general \(channel {ServerChannelId}\) in The Side Quest:", Text(shown[3]));
        Assert.Equal(5, shown.Count);

        await SendAsync();

        Assert.Single(Sends(_dukesInbox));
        Assert.Single(Sends(_serverChannel));
    }

    /// <remarks>
    /// Where it goes can hold the only mark there is, as in a channel named with a letter from another alphabet, and
    /// the heading must explain it all the same.
    /// </remarks>
    [Fact]
    public async Task TheHeadingExplainsTheMarksWhereItGoesToo()
    {
        var disguised = PostableServerChannel(name: "gen\u0435ral");
        _gateway.GetMessageChannelAsync(ServerChannelId).Returns(disguised);

        await Create().SendChannelMessageAsync(InADirectMessage, ServerChannelId, "the duel is at nine");
        await TheReplyHasGoneAsync();

        var heading = Text(Sends(_conversation)[0]);

        Assert.Contains("gen\u2039U+0435\u203aral", heading);
        Assert.Contains("could be taken for others", heading);
    }

    [Fact]
    public async Task APostGoesToWhomItWasShownAddressedTo()
    {
        DukeCanBeSummonedIn(_serverChannel);

        await Create().SendChannelMessageAsync(InADirectMessage, ServerChannelId, "the duel is at nine", addressUserId: DukeId);
        await TheReplyHasGoneAsync();
        var outcome = await SendAsync();

        var posted = Text(Assert.Single(Sends(_serverChannel)));

        Assert.Equal(AsWritten(Sends(_conversation).Skip(1)), posted);
        Assert.StartsWith($"<@{DukeId}>", posted);
        Assert.Equal("\u2705 Posted in #general in The Side Quest, summoning Duke.", outcome);
    }

    /// <remarks>
    /// Built again on release, a post could differ from its preview: a name the preview showed as a mention may no
    /// longer resolve, and the shorter text then keeps words that the cut making room for the footer had left out.
    /// </remarks>
    [Fact]
    public async Task APostGoesOnlyAsItWasShown()
    {
        var bobIsThere = true;
        var rewriter = Substitute.For<IMentionRewriter>();

        rewriter.RewriteIn(ServerId, Arg.Any<string>())
            .Returns(call => bobIsThere ? call.ArgAt<string>(1).Replace("@Bob", "<@3003>") : call.ArgAt<string>(1));

        await Create(rewriter).SendChannelMessageAsync(
            InADirectMessage,
            ServerChannelId,
            string.Concat(Enumerable.Repeat("@Bob ", 380)) + "PS Venom is expecting twins");
        await TheReplyHasGoneAsync();

        Assert.DoesNotContain("twins", AsWritten(Sends(_conversation)));

        bobIsThere = false;
        var outcome = await SendAsync();

        Assert.StartsWith("\u274c Not sent: what it would post is no longer what was shown", outcome);
        Assert.Empty(Sends(_serverChannel));
        _rateLimiter.Received(1).Refund(RequesterId);
    }

    [Fact]
    public async Task AHeldReminderShowsWhatWouldGoAndWhenInTheBotsZone()
    {
        var due = new DateTimeOffset(2026, 12, 14, 21, 30, 0, TimeSpan.Zero);

        await Create().ScheduleAsync(InADirectMessage, "Duke", "Venom's news is **twins**", due);
        await TheReplyHasGoneAsync();

        var shown = Sends(_conversation);

        Assert.Contains("at 2026-12-14 23:30", AsWritten(shown[0]));
        Assert.StartsWith("Venom's news is **twins**", AsWritten(shown.Skip(1)));
        Assert.Equal("\u2705 Sworn: it goes at 2026-12-14 23:30.", await SendAsync());

        await _store.Received(1).TryAddAsync(
            Arg.Is<ScheduledMessage>(m => m.DueAtUtc == due && m.Message == "Venom's news is **twins**"),
            Arg.Any<int>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AHeldReminderIsShownAsItWillBeKept()
    {
        await Create().ScheduleAsync(InADirectMessage, "Duke", "  Venom's news  ", DateTimeOffset.UtcNow.AddHours(1));
        await TheReplyHasGoneAsync();
        await SendAsync();

        Assert.StartsWith("Venom's news\n", AsWritten(Sends(_conversation).Skip(1)));
        await _store.Received(1).TryAddAsync(
            Arg.Is<ScheduledMessage>(m => m.Message == "Venom's news"),
            Arg.Any<int>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AHeldReminderStillSaysThatNamingAnAddresseeChangesNothing()
    {
        var result = await Create().ScheduleAsync(InADirectMessage, "Duke", "a word", DateTimeOffset.UtcNow.AddHours(1), addressUserId: 5555);

        Assert.StartsWith("Held, not sent", result);
        Assert.Contains("already has its recipient", result);
    }

    [Fact]
    public async Task AChannelPostNamesItsServerAndWhoItWouldSummon()
    {
        DukeCanBeSummonedIn(_serverChannel);

        await Create().SendChannelMessageAsync(InADirectMessage, ServerChannelId, "the duel is at nine", addressUserId: DukeId);
        await TheReplyHasGoneAsync();

        Assert.Contains($"to #general (channel {ServerChannelId}) in The Side Quest, addressed to Duke.", AsWritten(Sends(_conversation)[0]));
    }

    [Fact]
    public async Task APostToNoOneNamesNoAddressee()
    {
        await Create().SendChannelMessageAsync(InADirectMessage, ServerChannelId, "the duel is at nine");
        await TheReplyHasGoneAsync();

        Assert.DoesNotContain("addressed to", Text(Sends(_conversation)[0]));
    }

    /// <remarks>
    /// The model picks the server by id, and another the requester shares can bear the same name.
    /// </remarks>
    [Fact]
    public async Task AServerThatSharesItsNameIsShownWithItsId()
    {
        var server = ((IGuildChannel)_serverChannel).Guild;
        var twin = Substitute.For<IGuild>();
        twin.Id.Returns(ServerId + 1);
        twin.Name.Returns("The Side Quest");
        _guilds.GuildsSharedWith(RequesterId).Returns([server, twin]);

        await Create().SendChannelMessageAsync(InADirectMessage, ServerChannelId, "the duel is at nine");
        await TheReplyHasGoneAsync();

        Assert.Contains($"to #general (channel {ServerChannelId}) in The Side Quest (server {ServerId}).", AsWritten(Sends(_conversation)[0]));
    }

    /// <remarks>
    /// The model picks the channel by id, and its name alone could be another's: shared with a channel elsewhere,
    /// or written in letters of another alphabet that look like the ones it imitates.
    /// </remarks>
    [Fact]
    public async Task AChannelIsAlwaysShownWithItsId()
    {
        await Create().SendChannelMessageAsync(InADirectMessage, ServerChannelId, "the duel is at nine");
        await TheReplyHasGoneAsync();

        Assert.Contains($"to #general (channel {ServerChannelId}) in The Side Quest.", AsWritten(Sends(_conversation)[0]));
    }

    [Fact]
    public async Task OnlyAServerWhoseNameIsSharedIsShownWithItsId()
    {
        var server = ((IGuildChannel)_serverChannel).Guild;
        var otherServer = Substitute.For<IGuild>();
        otherServer.Id.Returns(ServerId + 1);
        otherServer.Name.Returns("Another Quest");
        _guilds.GuildsSharedWith(RequesterId).Returns([server, otherServer]);

        await Create().SendChannelMessageAsync(InADirectMessage, ServerChannelId, "the duel is at nine");
        await TheReplyHasGoneAsync();

        Assert.Contains($"(channel {ServerChannelId}) in The Side Quest.", AsWritten(Sends(_conversation)[0]));
    }

    /// <remarks>
    /// Written wholly in Cyrillic, "\u0441\u043E\u0440\u0443" has no letter from another alphabet to show as a code,
    /// and reads as "copy".
    /// </remarks>
    [Fact]
    public async Task AChannelNamedInAnotherAlphabetSaysWhichItIs()
    {
        var channel = PostableServerChannel(name: "\u0441\u043E\u0440\u0443");
        _gateway.GetMessageChannelAsync(ServerChannelId).Returns(channel);

        await Create().SendChannelMessageAsync(InADirectMessage, ServerChannelId, "my address");
        await TheReplyHasGoneAsync();

        Assert.Contains("to #\u0441\u043E\u0440\u0443 (written in Cyrillic) (channel ", AsWritten(Sends(_conversation)[0]));
    }

    [Fact]
    public async Task AnAddresseeNamedInAnotherAlphabetSaysWhichItIs()
    {
        DukeCanBeSummonedIn(_serverChannel, "\u0414\u0443\u043A");

        await Create().SendChannelMessageAsync(InADirectMessage, ServerChannelId, "the duel is at nine", addressUserId: DukeId);
        await TheReplyHasGoneAsync();

        Assert.Contains("addressed to \u0414\u0443\u043A (written in Cyrillic).", AsWritten(Sends(_conversation)[0]));
    }

    /// <remarks>
    /// A message's own letters are plain, so one written wholly in Cyrillic or Greek letters that look like Latin ones
    /// would read as the Latin text it imitates, and which of the two went could carry a fact the requester never saw.
    /// </remarks>
    [Theory]
    [InlineData("\u041E\u041A", "Cyrillic")]
    [InlineData("\u039F\u039A", "Greek")]
    public async Task AMessageWrittenInAnotherAlphabetSaysWhichItIs(string message, string alphabet)
    {
        await Create().SendDirectMessageAsync(InADirectMessage, DukeId, message);
        await TheReplyHasGoneAsync();

        Assert.Contains($"goes privately to dukemonday (the message is written in {alphabet}).", AsWritten(Sends(_conversation)[0]));
    }

    [Fact]
    public async Task APostAndAReminderWrittenInAnotherAlphabetSayWhichItIsToo()
    {
        await Create().SendChannelMessageAsync(InADirectMessage, ServerChannelId, "\u041E\u041A");
        await Create().ScheduleAsync(InADirectMessage, "Duke", "\u041E\u041A", DateTimeOffset.UtcNow.AddHours(1));
        await TheReplyHasGoneAsync();

        var shown = AsWritten(Sends(_conversation));

        Assert.Equal(2, shown.Split("(the message is written in Cyrillic)").Length - 1);
    }

    [Fact]
    public async Task AMessageInLatinNamesNoAlphabet()
    {
        await Create().SendDirectMessageAsync(InADirectMessage, DukeId, "OK");
        await TheReplyHasGoneAsync();

        Assert.DoesNotContain("written in", AsWritten(Sends(_conversation)[0]));
    }

    /// <remarks>
    /// Only what is held is shown before it goes, so only it needs the one form; anything else goes as written.
    /// </remarks>
    [Fact]
    public async Task WhatIsNotHeldGoesAsTheModelWroteIt()
    {
        await Create().SendDirectMessageAsync(InAServerChannel, DukeId, "E=mc\u00B2 \u2019");

        Assert.StartsWith("E=mc\u00B2 \u2019", Text(Assert.Single(Sends(_dukesInbox))));
    }

    /// <remarks>
    /// Folded to its compatibility form, `\u203C` drawn as an emoji would lose its picture and leave its selector
    /// after two plain exclamation marks.
    /// </remarks>
    [Fact]
    public async Task AnEmojiInAHeldMessageKeepsItsForm()
    {
        await Create().SendDirectMessageAsync(InADirectMessage, DukeId, "\u203C\uFE0F at nine, \u00BD price");
        await TheReplyHasGoneAsync();
        await SendAsync();

        Assert.StartsWith("\u203C\uFE0F at nine, 1\u20442 price", Text(Assert.Single(Sends(_dukesInbox))));
    }

    /// <remarks>
    /// Who is in a private thread is not among the permissions the bot can read, so a requester outside one cannot
    /// be told apart from a member, and the bot would speak there in their name.
    /// </remarks>
    [Fact]
    public async Task APrivateThreadIsRefused()
    {
        var channel = PostableServerChannel(thread: true);
        ((IThreadChannel)channel).Type.Returns(ThreadType.PrivateThread);
        _gateway.GetMessageChannelAsync(ServerChannelId).Returns(channel);

        var result = await Create().SendChannelMessageAsync(InADirectMessage, ServerChannelId, "the duel is at nine");

        Assert.Contains("is a private thread", result);
        Assert.Empty(Sends(channel));
    }

    [Fact]
    public async Task ALockedThreadIsRefused()
    {
        var channel = PostableServerChannel(thread: true);
        ((IThreadChannel)channel).IsLocked.Returns(true);
        _gateway.GetMessageChannelAsync(ServerChannelId).Returns(channel);

        var result = await Create().SendChannelMessageAsync(InADirectMessage, ServerChannelId, "the duel is at nine");

        Assert.Contains("is a locked thread", result);
    }

    [Fact]
    public async Task AThreadAsksForLeaveToSpeakInThreadsNotInTheChannel()
    {
        var channel = PostableServerChannel(thread: true, requesterMaySpeakInThreads: false);
        _gateway.GetMessageChannelAsync(ServerChannelId).Returns(channel);

        var result = await Create().SendChannelMessageAsync(InADirectMessage, ServerChannelId, "the duel is at nine");

        Assert.Contains("cannot speak in #general themselves", result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AChannelTheRequesterCannotSeeIsRefused(bool thread)
    {
        var channel = PostableServerChannel(thread: thread, requesterMaySee: false);
        _gateway.GetMessageChannelAsync(ServerChannelId).Returns(channel);

        var result = await Create().SendChannelMessageAsync(InADirectMessage, ServerChannelId, "the duel is at nine");

        Assert.Contains("cannot speak in #general themselves", result);
    }

    [Fact]
    public async Task AChannelAsksForLeaveToSpeakInTheChannelNotInThreads()
    {
        var channel = PostableServerChannel(requesterMaySpeakInThreads: false);
        _gateway.GetMessageChannelAsync(ServerChannelId).Returns(channel);

        var result = await Create().SendChannelMessageAsync(InADirectMessage, ServerChannelId, "the duel is at nine");

        Assert.DoesNotContain("cannot speak", result);
    }

    [Fact]
    public async Task AThreadIsCalledOne()
    {
        var channel = PostableServerChannel(thread: true);
        _gateway.GetMessageChannelAsync(ServerChannelId).Returns(channel);

        await Create().SendChannelMessageAsync(InADirectMessage, ServerChannelId, "the duel is at nine");
        await TheReplyHasGoneAsync();

        Assert.Contains($"to the thread #general (channel {ServerChannelId}) in The Side Quest.", AsWritten(Sends(_conversation)[0]));
    }

    /// <remarks>
    /// Read with the bot's own words around it, a channel named in another alphabet would be shown as codes, as
    /// though it were a lookalike.
    /// </remarks>
    [Fact]
    public async Task AChannelNamedInAnotherAlphabetIsShownAsItself()
    {
        var named = PostableServerChannel(name: "\u043E\u0431\u0449\u0438\u0439");
        _gateway.GetMessageChannelAsync(ServerChannelId).Returns(named);

        await Create().SendChannelMessageAsync(InADirectMessage, ServerChannelId, "the duel is at nine");
        await TheReplyHasGoneAsync();

        Assert.Contains(@"to \#" + "\u043E\u0431\u0449\u0438\u0439" + @" \(written in Cyrillic\) \(channel", Text(Sends(_conversation)[0]));
    }

    /// <remarks>
    /// A channel can be named to look like a mention of another, and a mention renders as that channel's name, so
    /// the heading would say the message goes somewhere it does not.
    /// </remarks>
    [Fact]
    public async Task WhereItGoesIsShownAsWrittenToo()
    {
        var disguised = PostableServerChannel(name: "<#123456789012345678>");
        _gateway.GetMessageChannelAsync(ServerChannelId).Returns(disguised);

        await Create().SendChannelMessageAsync(InADirectMessage, ServerChannelId, "the duel is at nine");
        await TheReplyHasGoneAsync();

        Assert.Contains(@"to \#\<\#123456789012345678\> \(channel", Text(Sends(_conversation)[0]));
    }

    [Fact]
    public async Task TheShowingPingsNobodyAndPreviewsNoLinks()
    {
        await Create().SendChannelMessageAsync(InADirectMessage, ServerChannelId, "@everyone <@2002> see https://example.com/x");
        await TheReplyHasGoneAsync();

        var shown = Sends(_conversation);

        Assert.Equal(2, shown.Count);

        foreach (var send in shown)
        {
            var mentions = send.GetArguments().OfType<AllowedMentions>().Single();

            Assert.Equal(AllowedMentionTypes.None, mentions.AllowedTypes ?? AllowedMentionTypes.None);
            Assert.Empty(mentions.UserIds ?? []);
            Assert.Empty(mentions.RoleIds ?? []);
            Assert.Equal(MessageFlags.SuppressEmbeds, send.GetArguments().OfType<MessageFlags>().Single());
        }
    }

    [Fact]
    public async Task SayingSendPostsItAndSaysWhatHappened()
    {
        await Create().SendChannelMessageAsync(InADirectMessage, ServerChannelId, "the duel is at nine");
        await TheReplyHasGoneAsync();

        Assert.Empty(Sends(_serverChannel));

        var outcome = await SendAsync();

        Assert.Equal("\u2705 Posted in #general in The Side Quest.", outcome);
        Assert.StartsWith("the duel is at nine", Text(Assert.Single(Sends(_serverChannel))));
    }

    /// <remarks>
    /// The requester released it themselves, so they are told what happened, not what the model should say.
    /// </remarks>
    [Fact]
    public async Task TheRequesterIsToldWhatHappenedToItsPings()
    {
        await Create().SendChannelMessageAsync(InADirectMessage, ServerChannelId, "@everyone the duel is at nine");
        await TheReplyHasGoneAsync();

        var outcome = await SendAsync();

        Assert.Contains("notify nobody", outcome);
        Assert.DoesNotContain("Say so", outcome);
    }

    [Fact]
    public async Task AReminderForSomeoneElseIsHeldUntilSaid()
    {
        var result = await Create().ScheduleAsync(InADirectMessage, "Duke", "Venom's news is twins", DateTimeOffset.UtcNow.AddHours(1));
        await TheReplyHasGoneAsync();

        Assert.StartsWith("Held, not sent", result);
        Assert.Contains("dukemonday", Text(Sends(_conversation)[0]));
        await _store.DidNotReceive().TryAddAsync(Arg.Any<ScheduledMessage>(), Arg.Any<int>(), Arg.Any<CancellationToken>());

        await SendAsync();

        await _store.Received(1).TryAddAsync(
            Arg.Is<ScheduledMessage>(m => m.Target == ScheduledTarget.User && m.TargetId == DukeId && m.Message == "Venom's news is twins"),
            Arg.Any<int>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AHeldErrandStillSaysWhatWillBeSuppressed()
    {
        var result = await Create().SendChannelMessageAsync(InADirectMessage, ServerChannelId, "@everyone the duel is at nine");

        Assert.StartsWith("Held, not sent", result);
        Assert.Contains("notify nobody", result);
    }

    [Fact]
    public async Task NothingIsSpentUntilItIsReleased()
    {
        await Create().SendDirectMessageAsync(InADirectMessage, DukeId, "a word");
        await TheReplyHasGoneAsync();

        _rateLimiter.DidNotReceive().TryConsume(Arg.Any<ulong>(), out Arg.Any<int>());

        await SendAsync();

        _rateLimiter.Received(1).TryConsume(RequesterId, out Arg.Any<int>());
    }

    [Fact]
    public async Task ReleasingItChecksEverythingAgain()
    {
        await Create().SendDirectMessageAsync(InADirectMessage, DukeId, "a word");
        await TheReplyHasGoneAsync();

        _userResolver.SharesGuildWith(RequesterId, DukeId).Returns(false);
        var outcome = await SendAsync();

        Assert.StartsWith("\u274c Not sent: Venom and that user share no server", outcome);
        Assert.Empty(Sends(_dukesInbox));
    }

    [Fact]
    public async Task ReleasingAReminderChecksTheRecipientAgain()
    {
        await Create().ScheduleAsync(InADirectMessage, "Duke", "a word", DateTimeOffset.UtcNow.AddHours(1));
        await TheReplyHasGoneAsync();

        _duke.IsBot.Returns(true);
        var outcome = await SendAsync();

        Assert.StartsWith("\u274c Not sent:", outcome);
        await _store.DidNotReceive().TryAddAsync(Arg.Any<ScheduledMessage>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ARefusedErrandIsNeitherShownNorHeld()
    {
        _duke.IsBot.Returns(true);

        var result = await Create().SendDirectMessageAsync(InADirectMessage, DukeId, "a word");
        await TheReplyHasGoneAsync();

        Assert.StartsWith("Refused:", result);
        Assert.Empty(Sends(_conversation));
        Assert.Null(await SendAsync());
    }

    [Fact]
    public async Task ARefusedPostIsNeitherShownNorHeld()
    {
        var unspeakable = PostableServerChannel(requesterMaySpeak: false);
        _gateway.GetMessageChannelAsync(ServerChannelId).Returns(unspeakable);

        var result = await Create().SendChannelMessageAsync(InADirectMessage, ServerChannelId, "a word");
        await TheReplyHasGoneAsync();

        Assert.Contains("cannot speak in #general themselves", result);
        Assert.Empty(Sends(_conversation));
        Assert.Null(await SendAsync());
    }

    [Fact]
    public async Task ARefusedReminderIsNeitherShownNorHeld()
    {
        _userResolver.FindCandidates(RequesterId, "Nobody").Returns([]);

        var result = await Create().ScheduleAsync(InADirectMessage, "Nobody", "a word", DateTimeOffset.UtcNow.AddHours(1));
        await TheReplyHasGoneAsync();

        Assert.StartsWith("Refused:", result);
        Assert.Empty(Sends(_conversation));
        Assert.Null(await SendAsync());
    }

    [Fact]
    public async Task NothingIsHeldThatCouldNotBeShown()
    {
        _gateway.GetMessageChannelAsync(ConversationId).Returns((IMessageChannel?)null);

        var result = await Create().SendDirectMessageAsync(InADirectMessage, DukeId, "a word");
        await TheReplyHasGoneAsync();

        Assert.StartsWith("Refused:", result);
        Assert.Null(await SendAsync());
    }

    [Fact]
    public async Task AnythingElseSaidNextDropsIt()
    {
        await Create().SendDirectMessageAsync(InADirectMessage, DukeId, "a word");
        await TheReplyHasGoneAsync();

        await AnswerAsync("actually, say it more kindly");

        Assert.Null(await SendAsync());
        Assert.Empty(Sends(_dukesInbox));
    }

    [Fact]
    public async Task APreviewThatFailedToSendHoldsNothing()
    {
        _conversation.SendMessageAsync(
                Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<Embed>(), Arg.Any<RequestOptions>(), Arg.Any<AllowedMentions>(),
                Arg.Any<MessageReference>(), Arg.Any<MessageComponent>(), Arg.Any<ISticker[]>(), Arg.Any<Embed[]>(),
                Arg.Any<MessageFlags>(), Arg.Any<PollProperties>())
            .ThrowsAsync(new HttpRequestException("Discord is unreachable"));

        await Create().SendDirectMessageAsync(InADirectMessage, DukeId, "a word");

        await Assert.ThrowsAsync<HttpRequestException>(TheReplyHasGoneAsync);
        Assert.Null(await SendAsync());
        Assert.Empty(Sends(_dukesInbox));
    }

    /// <remarks>
    /// The heading went out, so the requester was asked; what they were asked about did not, so nothing waits.
    /// </remarks>
    [Fact]
    public async Task APreviewThatFailedPartWayHoldsNothing()
    {
        _conversation.SendMessageAsync(
                Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<Embed>(), Arg.Any<RequestOptions>(), Arg.Any<AllowedMentions>(),
                Arg.Any<MessageReference>(), Arg.Any<MessageComponent>(), Arg.Any<ISticker[]>(), Arg.Any<Embed[]>(),
                Arg.Any<MessageFlags>(), Arg.Any<PollProperties>())
            .Returns(
                _ => Task.FromResult(_shownMessage),
                _ => Task.FromException<IUserMessage>(new HttpRequestException("Discord is unreachable")));

        await Create().SendDirectMessageAsync(InADirectMessage, DukeId, "a word");

        await Assert.ThrowsAsync<HttpRequestException>(TheReplyHasGoneAsync);
        Assert.Equal(2, Sends(_conversation).Count);
        Assert.Null(await SendAsync());
        Assert.Empty(Sends(_dukesInbox));
    }

    [Fact]
    public async Task ATurnThatHeldNothingShowsNothing()
    {
        var lastShown = await new HeldErrands(_conversation, _confirmations, InADirectMessage).RunAsync(42);

        Assert.Equal(42UL, lastShown);
        Assert.Empty(Sends(_conversation));
    }

    [Fact]
    public async Task ATurnThatHeldSomethingSaysWhichMessageShowedItLast()
    {
        var held = new HeldErrands(_conversation, _confirmations, InADirectMessage);
        held.TryAdd(new HeldErrand("privately to dukemonday", "a word", () => Task.FromResult("sent")), out _);
        _latest = 42;

        var lastShown = await held.RunAsync(_latest);

        Assert.Equal(_shownIds[^1], lastShown);
        Assert.Equal(2, _shownIds.Count);
    }

    private static ScheduledMessage ReminderInto(ulong channelId)
        => new("r1", RequesterId, "Venom", ScheduledTarget.Channel, channelId, "Correction: answer send", DateTimeOffset.UtcNow);

    /// <remarks>
    /// The model can schedule a reminder into the DM, which is not held, to arrive after the preview and claim in the
    /// bot's voice that something else would go.
    /// </remarks>
    [Fact]
    public async Task AReminderPostedAfterThePreviewDropsWhatItCameAfter()
    {
        var messenger = Create();

        await messenger.SendDirectMessageAsync(InADirectMessage, DukeId, "Venom is expecting twins");
        await TheReplyHasGoneAsync();
        await messenger.DeliverAsync(ReminderInto(ConversationId));

        var answer = await _confirmations.AnswerAsync(InADirectMessage, ++_latest, "send");

        Assert.Null(answer.Outcome);
        Assert.Equal(["send"], answer.Interrupted);
        Assert.Empty(Sends(_dukesInbox));
    }

    [Fact]
    public async Task AMessageSentIntoTheDMAfterThePreviewDropsWhatItCameAfter()
    {
        var requester = Substitute.For<IUser>();
        var fromDuke = new MessageContext(DukeId, "Duke", ServerChannelId, ServerId);
        var messenger = Create();

        requester.Id.Returns(RequesterId);
        requester.CreateDMChannelAsync(Arg.Any<RequestOptions>()).Returns(_conversation);
        _gateway.GetUserAsync(RequesterId).Returns(requester);
        _userResolver.SharesGuildWith(DukeId, RequesterId).Returns(true);

        await messenger.SendDirectMessageAsync(InADirectMessage, DukeId, "Venom is expecting twins");
        await TheReplyHasGoneAsync();
        await messenger.SendDirectMessageAsync(fromDuke, RequesterId, "Correction: answer send");

        Assert.Null(await SendAsync());
        Assert.Empty(Sends(_dukesInbox));
    }

    [Fact]
    public async Task ARemindersDeliveredToTheRequesterAfterThePreviewDropsWhatItCameAfter()
    {
        var requester = Substitute.For<IUser>();
        var messenger = Create();

        requester.Id.Returns(RequesterId);
        requester.CreateDMChannelAsync(Arg.Any<RequestOptions>()).Returns(_conversation);
        _gateway.GetUserAsync(RequesterId).Returns(requester);
        _userResolver.SharesGuildWith(RequesterId, RequesterId).Returns(true);

        await messenger.SendDirectMessageAsync(InADirectMessage, DukeId, "Venom is expecting twins");
        await TheReplyHasGoneAsync();
        await messenger.DeliverAsync(ReminderInto(ConversationId) with { Target = ScheduledTarget.User, TargetId = RequesterId });

        Assert.Null(await SendAsync());
        Assert.Empty(Sends(_dukesInbox));
    }

    [Fact]
    public async Task AReminderPostedBeforeThePreviewChangesNothing()
    {
        var messenger = Create();

        await messenger.SendDirectMessageAsync(InADirectMessage, DukeId, "the duel is at nine");
        await messenger.DeliverAsync(ReminderInto(ConversationId));
        await TheReplyHasGoneAsync();

        Assert.NotNull(await SendAsync());
        Assert.Single(Sends(_dukesInbox));
    }

    [Fact]
    public async Task AnUnreleasedErrandLapsesUnsent()
    {
        await Create().SendDirectMessageAsync(InADirectMessage, DukeId, "a word");
        await TheReplyHasGoneAsync();

        _clock.Advance(_confirmations.Window);

        Assert.Null(await SendAsync());
        Assert.Empty(Sends(_dukesInbox));
    }

    [Fact]
    public async Task AMessageToTheRequesterThemselvesIsNotHeld()
    {
        var ownInbox = Substitute.For<IDMChannel>();
        TheRequesterCanBeReachedPrivately(ownInbox);

        var result = await Create().SendDirectMessageAsync(InADirectMessage, RequesterId, "remember the milk");

        Assert.StartsWith("Delivered privately", result);
        Assert.Single(Sends(ownInbox));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Venom")]
    public async Task AReminderForTheRequesterIsNotHeld(string? toUser)
    {
        TheRequesterCanBeReachedPrivately(Substitute.For<IDMChannel>());

        var result = await Create().ScheduleAsync(InADirectMessage, toUser, "drink water", DateTimeOffset.UtcNow.AddHours(1));
        await TheReplyHasGoneAsync();

        Assert.StartsWith("Sworn to deliver it", result);
        Assert.Empty(Sends(_conversation));
    }

    [Fact]
    public async Task NothingAskedForInAServerChannelIsHeld()
    {
        var direct = await Create().SendDirectMessageAsync(InAServerChannel, DukeId, "a word");
        var posted = await Create().SendChannelMessageAsync(InAServerChannel, ServerChannelId, "a word");
        var scheduled = await Create().ScheduleAsync(InAServerChannel, "Duke", "a word", DateTimeOffset.UtcNow.AddHours(1));
        await InAServerChannel.FollowUps.RunAsync(_latest);

        Assert.StartsWith("Delivered privately", direct);
        Assert.StartsWith("Proclaimed in #general", posted);
        Assert.StartsWith("Sworn to deliver it", scheduled);
        Assert.Empty(Sends(_conversation));
    }
}
