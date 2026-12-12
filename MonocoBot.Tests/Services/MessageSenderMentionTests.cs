using Discord;
using Discord.WebSocket;
using MonocoBot.Services;
using NSubstitute;

namespace MonocoBot.Tests.Services;

/// <summary>
/// The reply path carries model-authored text, so it is the easiest route to the @everyone
/// escalation the outbound guardrails exist to refuse.
/// </summary>
/// <remarks>
/// Suppressing those pings must not cost the reply its own notification: supplying allowed
/// mentions at all changes the default for <c>MentionRepliedUser</c>, so answering someone would
/// silently stop notifying them.
/// </remarks>
public class MessageSenderMentionTests
{
    private readonly ISocketMessageChannel _channel = Substitute.For<ISocketMessageChannel>();

    /// <summary>
    /// Arguments are found by type, not position: Discord.Net's parameter list is long and keeps
    /// growing, and an index would quietly start inspecting the wrong one.
    /// </summary>
    private IReadOnlyList<AllowedMentions> SentMentions()
        => [.. _channel.ReceivedCalls()
            .Where(c => c.GetMethodInfo().Name == nameof(ISocketMessageChannel.SendMessageAsync))
            .Select(c => c.GetArguments().OfType<AllowedMentions>().Single())];

    private IReadOnlyList<MessageReference?> SentReferences()
        => [.. _channel.ReceivedCalls()
            .Where(c => c.GetMethodInfo().Name == nameof(ISocketMessageChannel.SendMessageAsync))
            .Select(c => c.GetArguments().OfType<MessageReference>().SingleOrDefault())];

    private static void AssertUsersOnly(AllowedMentions mentions)
    {
        Assert.NotNull(mentions.AllowedTypes);

        Assert.True(mentions.AllowedTypes!.Value.HasFlag(AllowedMentionTypes.Users));
        Assert.False(mentions.AllowedTypes!.Value.HasFlag(AllowedMentionTypes.Everyone));
        Assert.False(mentions.AllowedTypes!.Value.HasFlag(AllowedMentionTypes.Roles));
    }

    [Fact]
    public async Task AReplySuppressesEveryoneAndRolePings()
    {
        await new DiscordMessageSender().SendResponseAsync(_channel, "@everyone assemble", replyToId: 42);

        AssertUsersOnly(Assert.Single(SentMentions()));
    }

    [Fact]
    public async Task AnUnpromptedRemarkSuppressesEveryoneAndRolePings()
    {
        await new DiscordMessageSender().SendResponseAsync(_channel, "@everyone assemble");

        AssertUsersOnly(Assert.Single(SentMentions()));
    }

    [Fact]
    public async Task TheRepliedUserIsStillNotified()
    {
        await new DiscordMessageSender().SendResponseAsync(_channel, "a fine question", replyToId: 42);

        Assert.True(Assert.Single(SentMentions()).MentionRepliedUser);
    }

    [Fact]
    public async Task EveryChunkOfASplitReplyCarriesTheRestriction()
    {
        var longText = string.Join("\n", Enumerable.Repeat(new string('x', 200), 30));

        await new DiscordMessageSender().SendResponseAsync(_channel, longText, replyToId: 42);

        var mentions = SentMentions();

        Assert.True(mentions.Count > 1, "the fixture must actually split, or this asserts nothing");

        foreach (var sent in mentions)
            AssertUsersOnly(sent);
    }

    [Fact]
    public async Task OnlyTheFirstChunkRepliesToTheTriggeringMessage()
    {
        var longText = string.Join("\n", Enumerable.Repeat(new string('x', 200), 30));

        await new DiscordMessageSender().SendResponseAsync(_channel, longText, replyToId: 42);

        var references = SentReferences();

        Assert.True(references.Count > 1, "the fixture must actually split, or this asserts nothing");

        Assert.Equal(42ul, references[0]!.MessageId.Value);
        Assert.All(references.Skip(1), Assert.Null);
    }
}
