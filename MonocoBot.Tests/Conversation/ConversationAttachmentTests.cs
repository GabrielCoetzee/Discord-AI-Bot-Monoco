using Discord;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MonocoBot.Configuration;
using MonocoBot.Conversation;
using MonocoBot.Guilds;
using MonocoBot.Memory;
using MonocoBot.Replies;
using MonocoBot.Tests.Support;
using NSubstitute;

namespace MonocoBot.Tests.Conversation;

/// <summary>
/// What the model is told about a file has to match what it was actually handed. Being given a
/// filename and nothing else is what made the bot describe a meme it could not see as beyond its
/// senses — the right answer to the wrong input.
/// </summary>
public class ConversationAttachmentTests
{
    private const ulong RequesterId = 1001;
    private const ulong SeenImageId = 10;
    private const ulong UnseenFileId = 20;

    private readonly IChannelHistoryProvider _history = Substitute.For<IChannelHistoryProvider>();
    private readonly IGuildDirectory _guilds = Substitute.For<IGuildDirectory>();
    private readonly IMemoryStore _store = Substitute.For<IMemoryStore>();

    private static ChannelAttachment Attachment(ulong id, string filename)
        => new(id, filename, "image/png", $"https://cdn.discordapp.com/{id}", 1000);

    private ConversationBuilder Create(IReadOnlyList<ChannelMessage> turns, params ulong[] loadedIds)
    {
        var prompt = Substitute.For<ISystemPromptProvider>();
        prompt.GetSystemPrompt().Returns("STABLE PROMPT");

        _history.GetRecentAsync(Arg.Any<IMessageChannel>(), Arg.Any<int>(), Arg.Any<ulong?>(), Arg.Any<CancellationToken>())
            .Returns(turns);
        _history.Describe(Arg.Any<IMessage>())
            .Returns(turns[^1]);

        _store.GetAsync(Arg.Any<MemoryScope>(), Arg.Any<ulong>(), Arg.Any<CancellationToken>())
            .Returns(new List<MemoryEntry>());

        return new ConversationBuilder(
            prompt,
            _history,
            _store,
            new StubImageLoader(loadedIds),
            _guilds,
            new FixedTimeZone(),
            NullLogger<ConversationBuilder>.Instance,
            Options.Create(new BotOptions { ChannelHistoryWindow = 15 }));
    }

    private static ChannelMessage Turn(ulong id, string content, bool isSelf = false, params ChannelAttachment[] attachments)
        => new(id, RequesterId, "Venom", isSelf, content, DateTimeOffset.UtcNow, [], attachments);

    private async Task<List<ChatMessage>> BuildAsync(IReadOnlyList<ChannelMessage> turns, params ulong[] loadedIds)
        => await Create(turns, loadedIds).BuildAddressedAsync(
            new MessageContext(RequesterId, "Venom", ChannelId: 500, GuildId: 7777),
            Substitute.For<IMessageChannel>(),
            Substitute.For<IMessage>());

    private static ChatMessage Transcript(List<ChatMessage> messages)
        => messages.First(m => m.Role != ChatRole.System);

    [Fact]
    public async Task AnImageThatLoaded_IsCarriedAsContentTheModelCanSee()
    {
        var messages = await BuildAsync([Turn(1, "look at this", attachments: Attachment(SeenImageId, "meme.png"))], SeenImageId);
        var turn = Transcript(messages);

        Assert.Contains(turn.Contents, c => c is DataContent data && data.MediaType == "image/png");
    }

    [Fact]
    public async Task AnImageThatLoaded_IsNotAlsoDescribedAsOneHeCannotSee()
    {
        var messages = await BuildAsync([Turn(1, "look at this", attachments: Attachment(SeenImageId, "meme.png"))], SeenImageId);

        Assert.DoesNotContain("cannot see", Transcript(messages).Text);
    }

    /// <summary>
    /// The failure this whole change exists to prevent: a file named in the transcript and never
    /// handed over reads as one the model is expected to describe.
    /// </summary>
    [Fact]
    public async Task AFileThatDidNotLoad_IsNamedAsOneHeCannotSee()
    {
        var messages = await BuildAsync([Turn(1, "read this", attachments: Attachment(UnseenFileId, "report.pdf"))]);
        var turn = Transcript(messages);

        Assert.Contains("[attached, which you cannot see: report.pdf]", turn.Text);
        Assert.DoesNotContain(turn.Contents, c => c is DataContent);
    }

    [Fact]
    public async Task OneMessageCanHoldBothAnImageHeSeesAndAFileHeDoesNot()
    {
        var messages = await BuildAsync(
            [Turn(1, "two things", attachments: [Attachment(SeenImageId, "meme.png"), Attachment(UnseenFileId, "notes.pdf")])],
            SeenImageId);

        var turn = Transcript(messages);

        Assert.Contains(turn.Contents, c => c is DataContent);
        Assert.Contains("[attached, which you cannot see: notes.pdf]", turn.Text);
        Assert.DoesNotContain("meme.png", turn.Text);
    }

    /// <summary>
    /// An image posted with no words of its own still has to arrive attributed, or the model
    /// cannot tell whose it is.
    /// </summary>
    [Fact]
    public async Task AnImageWithNoText_StillCarriesItsAuthorAndTime()
    {
        var messages = await BuildAsync([Turn(1, "", attachments: Attachment(SeenImageId, "meme.png"))], SeenImageId);
        var turn = Transcript(messages);

        Assert.StartsWith("[Venom at ", turn.Text);
        Assert.EndsWith("]:", turn.Text);
        Assert.Contains(turn.Contents, c => c is DataContent);
    }

    /// <summary>
    /// The assistant role carries text only. Attaching image parts to the bot's own replayed
    /// turns is rejected by the provider outright.
    /// </summary>
    [Fact]
    public async Task TheBotsOwnTurns_NeverCarryImageContent()
    {
        var messages = await BuildAsync(
        [
            Turn(1, "my own words", isSelf: true, attachments: Attachment(SeenImageId, "meme.png")),
            Turn(2, "and yours")
        ], SeenImageId);

        var own = messages.First(m => m.Role == ChatRole.Assistant);

        Assert.DoesNotContain(own.Contents, c => c is DataContent);
        Assert.Equal("my own words", own.Text);
    }

    [Fact]
    public async Task AMessageWithNoAttachments_IsUnchanged()
    {
        var messages = await BuildAsync([Turn(1, "just talking")]);
        var turn = Transcript(messages);

        Assert.DoesNotContain("attached", turn.Text);
        Assert.DoesNotContain(turn.Contents, c => c is DataContent);
    }
}
